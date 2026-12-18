using System.Drawing.Drawing2D;

namespace FishingAutomation;

public sealed partial class MainForm
{
    private ProductionPage _gatheringPage = null!, _alteringPage = null!;
    private string? _productionPageMode;
    private bool _productionPolling;
    private DateTime _productionNextPoll;
    private long? _productionBaseline;
    private string _productionProgressSummary = "";

    // Independent of the altering queue. Added standalone gathering entries are total-stock targets.
    private sealed record GatheringQueueChoice(string DisplayName, int TargetTotal)
    {
        public override string ToString() => $"{DisplayName} · 목표 보유 {TargetTotal:N0}개";
    }

    private GatheringPlan SelectedGatheringPlan()
    {
        if (_gatheringPage.Items.SelectedItem is not GatheringChoice choice)
            throw new InvalidOperationException("채집 품목 목록을 불러온 뒤 품목을 선택하세요.");
        if (!choice.Item.ToolOk) throw new InvalidOperationException("채집 도구 상태를 확인하세요.");
        return new(choice.Item.DisplayName, (int)_gatheringPage.Quantity.Value);
    }

    private AlteringPlan SelectedAlteringPlan()
        => CreateSelectedAlteringPlan(requireReady: true);

    // Queue editing does not perform game actions. A CLI readiness flag may
    // depend on live facility/location state; never confuse it with recipe
    // identity. Execution is checked independently in StartMultiAlteringAsync.
    private AlteringPlan SelectedAlteringQueuePlan()
        => CreateSelectedAlteringPlan(requireReady: false);

    private AlteringPlan CreateSelectedAlteringPlan(bool requireReady)
    {
        if (_alteringPage.Items.SelectedItem is not RecipeChoice choice)
            throw new InvalidOperationException("가공 제법 목록을 불러온 뒤 제법을 선택하세요.");

        if (choice.Ambiguous)
            throw new InvalidOperationException(
                "같은 이름과 1회 생산 수량의 제법이 여러 개라 안전하게 구분할 수 없습니다. CLI 제법 식별 정보를 확인하세요.");

        if (!choice.Recipe.Alterable)
        {
            string reason = choice.Recipe.Reason ?? "unknown";
            string missing = choice.Recipe.MissingIngredients.Count == 0
                ? "없음"
                : string.Join(", ", choice.Recipe.MissingIngredients.Select(x => $"{x.DisplayName} {x.Owned}/{x.Required}"));
            _log.Write($"[자동 가공] 선택 제법 상태 · {choice.Recipe.DisplayName} · Alterable=false · Reason={reason} · Missing={missing}");

            // MissingIngredients is stronger evidence than a localized/changed Reason string.
            // If concrete deficits are present, let the recursive resolver handle them.
            if (requireReady && choice.Recipe.MissingIngredients.Count == 0)
                throw new InvalidOperationException($"선택한 제법의 가공 조건을 확인하세요. Reason={reason} · Missing={missing}");
        }

        // Missing ingredients are resolved recursively. Spirit Wings are never authorized.
        return new(_alteringPage.Facility.SelectedItem!.ToString()!, choice.Recipe.DisplayName,
            (int)_alteringPage.Quantity.Value, choice.Recipe.ProducedPerWork, false, choice.Ordinal);
    }

    private async Task RefreshProductionStateAsync(ProductionPage page)
    {
        if (_productionPolling || _gatheringDiagnosticRunning) return;
        _productionPolling = true;
        string? selected = page.SelectedName;
        string? facility = page.Facility.SelectedItem?.ToString();
        try
        {
            if (selected is null) return;
            long count = page.IsAltering
                ? await new AlteringCliData(_cli).ItemCountAsync(page.OutputName!, CancellationToken.None)
                : await new GatheringCliData(_cli).ItemCountAsync(selected, CancellationToken.None);
            var identity = CliAutomationGuards.ParseIdentity(await _cli.GetMyInfoAsync());
            int? completed = null;
            if (page.IsAltering)
                completed = (await new AlteringCliData(_cli).WorksAsync(CancellationToken.None))
                    .Count(x => x.IsCompleted && x.FacilityName == facility);
            if (IsDisposed || page.SelectedName != selected || page.Facility.SelectedItem?.ToString() != facility) return;
            page.Owned.Text = $"현재 보유량  {count:N0}개";
            page.CliStatus = "정상";
            page.CharacterStatus = identity.ComparableFields > 0 ? "확인됨" : "확인 필요";
            if (_activeMode == (page.IsAltering ? "가공" : "채집"))
            {
                if (page.IsAltering && _productionBaseline.HasValue)
                    _productionCurrentQuantity = Math.Max(0, count - _productionBaseline.Value);
            }
            page.CompletedWorks = completed;
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                page.Owned.Text = "조회 실패";
                page.CliStatus = "연결 확인 필요"; page.CharacterStatus = "확인 필요";
                page.CompletedWorks = null;
            }
        }
        finally
        {
            _productionPolling = false;
            _productionNextPoll = DateTime.UtcNow.AddSeconds(5);
            if (!IsDisposed) page.UpdateExecution();
        }
    }

    private sealed record GatheringChoice(GatherableItem Item)
    { public override string ToString() => Item.DisplayName; }
    // Keep every CLI recipe entry: collapsing by name can silently select the
    // wrong level/variant after the game's recipe list is reordered.
    private sealed record RecipeChoice(AlteringRecipe Recipe, int Ordinal, bool Duplicate, bool Ambiguous)
    {
        public override string ToString() => Recipe.DisplayName +
            (Duplicate ? $" (제법 {Ordinal} · 1회 {Recipe.ProducedPerWork}개)" : "");
    }
    private sealed record AlteringQueueChoice(AlteringPlan Plan, AlteringRecipe Recipe)
    {
        public override string ToString()
            => $"{Plan.DisplayName}  ·  {Plan.TargetQuantity:N0}개";
    }

    // Native controls in the existing central content region, sharing its palette.
    // Independent pages retain their own selections and never appear together.
    private sealed class ProductionPage : Panel, ITaskThemePage
    {
        private TaskPalette _taskPalette = TaskPalette.Light;
        TaskPalette ITaskThemePage.Palette => _taskPalette;
        private Color WindowBg => _taskPalette.WindowBg;
        private Color PanelBg => _taskPalette.PanelBg;
        private Color Border => _taskPalette.Border;
        private Color TitleText => _taskPalette.TitleText;
        private Color Blue => _taskPalette.Blue;
        private Color Green => _taskPalette.Green;
        private Color CardBg => _taskPalette.CardBg;
        private Color CardBg2 => _taskPalette.CardBg2;
        private Color Accent => _taskPalette.Accent;
        private Color AccentSoft => _taskPalette.AccentSoft;
        private Color Muted => _taskPalette.Muted;
        private Color Line => _taskPalette.Line;
        internal void SetTaskTheme(bool dark)
        {
            var next = dark ? TaskPalette.Dark : TaskPalette.Light;
            if (ReferenceEquals(_taskPalette, next)) return;
            var previous = _taskPalette;
            _taskPalette = next;
            ApplyTaskPalette(this, previous, next);
        }
        private readonly MainForm _owner;
        internal bool IsAltering { get; }
        internal bool PreferExactBulk { get; private set; } = true;
        private readonly Button? _inspect;
        internal readonly ListBox Items = new();
        internal readonly ComboBox Facility = new LauncherCombo();
        internal readonly QuantityTextBox Quantity;
        internal readonly Label Owned = new();
        private readonly TextBox _search = new();
        private readonly Dictionary<string, Button> _facilityTabButtons = new(StringComparer.Ordinal);
        private static readonly string[] FacilityUiOrder =
        {
            "목재 가공 시설", "금속 가공 시설", "가죽 가공 시설",
            "옷감 가공 시설", "약품 가공 시설", "식재료 가공 시설"
        };
        private readonly Label _condition = new(), _materials = new(), _progressText = new(), _elapsed = new(),
            _state = new(), _cli = new(), _character = new(), _collection = new();
        private readonly Label _selectedName = new(), _percentage = new();
        private readonly Panel _itemIcon = new(), _toolIcon = new();
        private readonly Panel _progress = new();
        private int _percent;
        private float _layoutScale = 1;
        private readonly Button _start, _stop, _reload;
        private readonly Button? _resume;
        private readonly ListBox _alteringQueue = new();
        private Button? _addQueue, _removeQueue, _clearQueue;
        private readonly Label _queueFeedback = new();
        private object[] _choices = Array.Empty<object>();
        private bool _loading, _loaded;
        internal string CliStatus = "확인 전", CharacterStatus = "확인 전";
        internal int? CompletedWorks;
        internal IReadOnlyList<AlteringPlan> QueuedAlteringPlans
            => IsAltering ? _alteringQueue.Items.Cast<AlteringQueueChoice>().Select(x => x.Plan).ToArray()
                : Array.Empty<AlteringPlan>();
        internal IReadOnlyList<GatheringQueueChoice> QueuedGatheringPlans
            => !IsAltering ? _alteringQueue.Items.Cast<GatheringQueueChoice>().ToArray()
                : Array.Empty<GatheringQueueChoice>();
        // F9 reads the exact user-selected CLI shortage snapshot on the UI thread.
        // This is a planning hint only; the F9 CLI identity and live inventory
        // remain authoritative before any free gathering action.
        internal IReadOnlyList<MultiAlteringSupplyPreflight> QueuedAlteringMaterialEvidence
            => _alteringQueue.Items.Cast<AlteringQueueChoice>()
                .Select(x => new MultiAlteringSupplyPreflight(
                    x.Plan, x.Recipe, x.Plan.RequiredWorks))
                .ToArray();
        internal string? SelectedName => Items.SelectedItem switch
        { GatheringChoice g => g.Item.DisplayName, RecipeChoice r => r.Recipe.DisplayName, _ => null };
        internal string? OutputName => Items.SelectedItem is RecipeChoice r
            ? new AlteringPlan(AlteringPlan.Facilities[0], r.Recipe.DisplayName, 1, r.Recipe.ProducedPerWork, false).OutputName : SelectedName;

        internal ProductionPage(MainForm owner, bool altering)
        {
            _owner = owner; IsAltering = altering;
            Quantity = new QuantityTextBox
            {
                Minimum = 1,
                Maximum = 1000000,
                Value = 100
            };
            Name = altering ? "AlteringPage" : "GatheringPage";
            AccessibleName = altering ? "자동 가공" : "자동 채집";
            BackColor = WindowBg; ForeColor = TitleText; Visible = false;
            Font = new Font("맑은 고딕", 12f);
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                Padding = new Padding(18, 10, 18, 14), Margin = Padding.Empty, BackColor = WindowBg
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = Padding.Empty, BackColor = Color.Transparent };
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 58)); header.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
            var title = owner.SectionTitle(AccessibleName, 26);
            title.ForeColor = TitleText;
            header.Controls.Add(title, 0, 0);
            header.Controls.Add(new Label
            {
                Text = altering ? "품목과 추가 생산량을 설정하세요. 시설별 작업을 관리하고, 같은 시설 품목은 순서대로 가공합니다." : "분류 탭 없이 검색으로 원하는 채집 재료를 빠르게 찾습니다.",
                Dock = DockStyle.Fill, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft
            }, 0, 1);
            root.Controls.Add(header, 0, 0);

            Items.AccessibleName = altering ? "가공 제법" : "채집 품목";
            StyleListBox(Items);
            // Each page owns a separate queue instance; gathering entries never enter the altering page.
            _alteringQueue.AccessibleName = altering ? "다중가공 작업 목록" : "순차채집 목표 보유량 목록";
            StyleListBox(_alteringQueue);
            Quantity.AccessibleName = AccessibleName + " 목표 수량"; StyleField(Quantity);
            Facility.DropDownStyle = ComboBoxStyle.DropDownList;
            Facility.Items.AddRange(FacilityUiOrder); Facility.SelectedIndex = 0;
            _search.PlaceholderText = "품목을 검색하세요"; StyleField(_search);

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                Margin = new Padding(0, 0, 0, 10), BackColor = Color.Transparent, AccessibleName = "생산 2열 본문"
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));

            var leftCard = new LauncherCard
            {
                Padding = new Padding(16, 10, 16, 10), Margin = new Padding(0, 0, 9, 0),
                AccessibleName = altering ? "가공 품목 영역" : "채집 품목 영역"
            };
            int leftRows = altering ? 4 : 3;
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = leftRows, Margin = Padding.Empty, BackColor = Color.Transparent };
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            var settingsHeading = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = Padding.Empty };
            settingsHeading.Controls.Add(new Label { Text = altering ? "가공 설정" : "채집 설정", Dock = DockStyle.Fill, ForeColor = TitleText, TextAlign = ContentAlignment.MiddleLeft });
            _reload = PageButton("목록 새로고침", () => _ = LoadCatalogAsync(true));
            _reload.AccessibleName = AccessibleName + " 목록 새로고침"; _reload.Dock = DockStyle.Right; _reload.Width = 110; _reload.Margin = new Padding(2);
            settingsHeading.Controls.Add(_reload);
            if (!altering)
            {
                _inspect = PageButton("CLI 검사", () => _ = owner.InspectGatheringCliAsync());
                _inspect.AccessibleName = "CLI 검사"; _inspect.Dock = DockStyle.Right; _inspect.Width = 90; _inspect.Margin = new Padding(2);
                settingsHeading.Controls.Add(_inspect);
            }
            left.Controls.Add(settingsHeading, 0, 0);
            int row = 1;
            if (altering)
            {
                left.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
                left.Controls.Add(BuildFacilityTabs(), 0, row++);
            }
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
            left.Controls.Add(BuildLabeledField("품목 검색", _search, "production-field"), 0, row++);
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.Controls.Add(BuildListArea(altering ? "가공 품목" : "채집 품목"), 0, row++);
            leftCard.Controls.Add(left);

            var right = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty,
                BackColor = Color.Transparent, AccessibleName = "가공·채집 진행"
            };
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 294));
            var goalCard = new LauncherCard { Padding = new Padding(14, 8, 14, 8), Margin = new Padding(0, 0, 0, 10) };
            goalCard.Controls.Add(BuildLabeledField(altering ? "추가 생산량" : "목표 보유량", Quantity, "production-field"));

            var statusCard = new LauncherCard { Padding = new Padding(14, 10, 14, 10), Margin = new Padding(0, 0, 0, 10) };
            var status = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9, Margin = Padding.Empty, BackColor = Color.Transparent };
            status.RowStyles.Add(new RowStyle(SizeType.Absolute, 34)); status.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            status.RowStyles.Add(new RowStyle(SizeType.Absolute, 32)); status.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            status.RowStyles.Add(new RowStyle(SizeType.Absolute, 14)); status.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            status.RowStyles.Add(new RowStyle(SizeType.Absolute, 32)); status.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            status.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var statusTitle = owner.SectionTitle("실행 상태", 15);
            statusTitle.ForeColor = TitleText;
            status.Controls.Add(statusTitle, 0, 0);
            var progressLine = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, BackColor = Color.Transparent };
            progressLine.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70)); progressLine.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
            progressLine.Controls.Add(_progressText, 0, 0); progressLine.Controls.Add(_percentage, 1, 0);
            foreach (var label in new[] { _state, _condition, _progressText, _percentage, _elapsed, _collection, _character, _cli })
            {
                label.Dock = DockStyle.Fill; label.ForeColor = TitleText; label.TextAlign = ContentAlignment.MiddleLeft;
                label.AutoEllipsis = true; label.BackColor = Color.Transparent; label.Margin = Padding.Empty;
            }
            _percentage.TextAlign = ContentAlignment.MiddleRight;
            _progressText.ForeColor = _percentage.ForeColor = Blue;
            _progress.Dock = DockStyle.Fill; _progress.Margin = new Padding(0, 3, 0, 3); _progress.Paint += (_, e) => DrawProgress(e.Graphics);
            status.Controls.Add(_state, 0, 1); status.Controls.Add(_condition, 0, 2); status.Controls.Add(progressLine, 0, 3);
            status.Controls.Add(_progress, 0, 4); status.Controls.Add(_elapsed, 0, 5); status.Controls.Add(_collection, 0, 6);
            status.Controls.Add(_character, 0, 7); status.Controls.Add(_cli, 0, 8);
            statusCard.Controls.Add(status); right.Controls.Add(statusCard, 0, 1);
            {
                var queueCard = new LauncherCard { Padding = new Padding(12, 8, 12, 8), Margin = Padding.Empty };
                queueCard.Controls.Add(BuildAlteringQueueArea());
                right.Controls.Add(queueCard, 0, 0);
            }
            body.Controls.Add(right, 0, 0);
            var form = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                Margin = new Padding(10, 0, 0, 0), BackColor = Color.Transparent };
            form.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
            leftCard.Margin = Padding.Empty;
            form.Controls.Add(leftCard, 0, 0);
            form.Controls.Add(goalCard, 0, 1);
            body.Controls.Add(form, 1, 0);
            root.Controls.Add(body, 0, 1);

            // Both pages preserve their existing start/stop shortcuts; queue editing is read-only.
            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = altering ? 4 : 2, RowCount = 1, Margin = new Padding(0, 4, 0, 0), BackColor = Color.Transparent, AccessibleName = "하단 시작 이어하기 정지" };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, altering ? 32 : 70));
            if (altering)
            {
                actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23));
                actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23));
            }
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, altering ? 22 : 30));
            _start = PageButton("▶   " + AccessibleName + " 시작 (F9)", owner.StartSelected); _start.BackColor = Accent; _start.ForeColor = _taskPalette.PrimaryText; _start.AccessibleName = AccessibleName + " 시작";
            _stop = PageButton("■   정지 (F10)", owner.StopSelected); _stop.AccessibleName = "정지";
            actions.Controls.Add(_start, 0, 0);
            if (altering)
            {
                _resume = PageButton("↻   이어하기", () => _ = owner.ShowRecentMultiAlteringAsync());
                _resume.AccessibleName = "최근 대량가공 이어하기";
                actions.Controls.Add(_resume, 1, 0);
            }
            if (altering) actions.Controls.Add(PageButton("품목 종료 후 정지", owner.RequestAlteringItemStop), 2, 0);
            actions.Controls.Add(_stop, altering ? 3 : 1, 0); root.Controls.Add(actions, 0, 2);
            Controls.Add(root);

            foreach (var control in Descendants(root).Prepend(root)) control.Font = new Font("맑은 고딕", 18f, control.Font.Style, GraphicsUnit.Pixel);
            void Typography(Control control, float pixels) => control.Font = new Font("맑은 고딕", pixels, control.Font.Style, GraphicsUnit.Pixel);
            Typography(header.Controls[0], 36); Typography(header.Controls[1], 18); Typography(settingsHeading.Controls[0], 21);
            Typography(status.Controls[0], 21); Typography(_reload, 14);
            if (_inspect is not null) Typography(_inspect, 14);
            if (_addQueue is not null) Typography(_addQueue, 13);
            if (_removeQueue is not null) Typography(_removeQueue, 13);
            if (_clearQueue is not null) Typography(_clearQueue, 13);
            foreach (var tab in _facilityTabButtons.Values) Typography(tab, 17);
            foreach (var label in new[] { _state, _condition, _elapsed, _collection, _character, _cli }) Typography(label, 17);
            Typography(_progressText, 18); Typography(_percentage, 18); Typography(_start, altering ? 19 : 22); Typography(_stop, altering ? 19 : 22);
            if (_resume is not null) Typography(_resume, 19);

            var metrics = Descendants(root).Prepend(root).Select(c => new PageMetric(c, c.Font.FontFamily.Name, c.Font.Size, c.Font.Style, c.Padding, c.Margin)).ToArray();
            var rows = metrics.SelectMany(m => m.Control is TableLayoutPanel t ? t.RowStyles.Cast<RowStyle>().Where(x => x.SizeType == SizeType.Absolute).Select(x => (Style: x, Size: x.Height)) : Enumerable.Empty<(RowStyle Style, float Size)>()).ToArray();
            var columns = metrics.SelectMany(m => m.Control is TableLayoutPanel t ? t.ColumnStyles.Cast<ColumnStyle>().Where(x => x.SizeType == SizeType.Absolute).Select(x => (Style: x, Size: x.Width)) : Enumerable.Empty<(ColumnStyle Style, float Size)>()).ToArray();
            var scaledFonts = new List<Font>(); var fontCache = new Dictionary<(string Family, float Size, FontStyle Style), Font>();
            float lastScale = -1, lastFontScale = -1; int lastDpi = -1; bool fitting = false;
            Disposed += (_, _) => { foreach (var font in scaledFonts) font.Dispose(); };
            void FitPage()
            {
                if (fitting || ClientSize.Width < 1 || ClientSize.Height < 1) return;
                float scale = Math.Min(ClientSize.Width / 1004f, ClientSize.Height / 711f);
                float fontScale = Math.Min(ClientSize.Width / 1212f, ClientSize.Height / 858f);
                if (Math.Abs(scale - lastScale) < .00001f && Math.Abs(fontScale - lastFontScale) < .00001f && DeviceDpi == lastDpi) return;
                lastScale = scale; lastFontScale = fontScale; lastDpi = DeviceDpi; fitting = true; _layoutScale = scale; root.SuspendLayout();
                foreach (var metric in metrics)
                {
                    float size = Math.Max(metric.Size >= 18 ? 13f : 12f, MathF.Round(metric.Size * fontScale));
                    var key = (metric.Family, size, metric.Style);
                    if (!fontCache.TryGetValue(key, out var font))
                    { font = new Font(metric.Family, size, metric.Style, GraphicsUnit.Pixel); fontCache.Add(key, font); scaledFonts.Add(font); }
                    metric.Control.Font = font; metric.Control.Padding = ScalePadding(metric.Padding, scale); metric.Control.Margin = ScalePadding(metric.Margin, scale);
                }
                foreach (var x in rows) x.Style.Height = x.Size * scale; foreach (var x in columns) x.Style.Width = x.Size * scale;
                _reload.Width = Math.Max(70, (int)(110 * scale)); if (_inspect is not null) _inspect.Width = Math.Max(64, (int)(90 * scale));
                Items.ItemHeight = Math.Max(26, Items.Font.Height + Math.Max(7, (int)(8 * scale)));
                _alteringQueue.ItemHeight = Math.Max(26, _alteringQueue.Font.Height + Math.Max(7, (int)(8 * scale)));
                foreach (var field in Descendants(root).Where(c => c.Tag is string tag && tag == "production-field")) LayoutField(field);
                root.ResumeLayout(true); fitting = false;
            }
            Resize += (_, _) => FitPage(); VisibleChanged += (_, _) => FitPage(); DpiChangedAfterParent += (_, _) => FitPage(); FitPage();
            if (altering)
            {
                var menu = new ContextMenuStrip();
                var autoBulk = new ToolStripMenuItem("대량·일반 제법 조합 최적화 (F9)") { Checked = true, CheckOnClick = true };
                autoBulk.CheckedChanged += (_, _) => { PreferExactBulk = autoBulk.Checked; SelectionChanged(); };
                menu.Items.Add(autoBulk);
                menu.Items.Add("선택 제법 재료 계산 · 부족분 등록", null, async (_, _) =>
                {
                    if (Items.SelectedItem is RecipeChoice r && !r.Ambiguous)
                        await _owner.ShowNeedsAsync(r.Recipe.DisplayName, (int)Quantity.Value, r.Recipe.ProducedPerWork, r.Ordinal);
                });
                Items.ContextMenuStrip = menu;
                Items.Disposed += (_, _) => menu.Dispose();
                menu.Items.Add("선택 품목 · 최소 작업 횟수 제법 선택", null, (_, _) =>
                {
                    if (_owner.AnyRunning || _owner._starting || _loading || Items.SelectedItem is not RecipeChoice) return;
                    string? output = OutputName;
                    long target = (long)Quantity.Value;
                    if (string.IsNullOrWhiteSpace(output) || target < 1) return;
                    var best = Items.Items.OfType<RecipeChoice>()
                        .Where(x => !x.Ambiguous && x.Recipe.Alterable && x.Recipe.ProducedPerWork > 0 &&
                            new AlteringPlan(AlteringPlan.Facilities[0], x.Recipe.DisplayName, 1, x.Recipe.ProducedPerWork, false).OutputName == output)
                        .Select(x => new { Choice = x, Runs = (target + x.Recipe.ProducedPerWork - 1) / x.Recipe.ProducedPerWork })
                        .OrderBy(x => x.Runs).ThenBy(x => x.Runs * x.Choice.Recipe.ProducedPerWork).FirstOrDefault();
                    if (best == null) MessageBox.Show(this, "현재 목록에 선택 가능한 제법이 없습니다.");
                    else
                    {
                        Items.SelectedItem = best.Choice;
                        long amount = best.Runs * best.Choice.Recipe.ProducedPerWork;
                        MessageBox.Show(this, $"{best.Choice}\n목표 {target:N0}개 · {best.Runs:N0}회 · 기본 생산량 {amount:N0}개" +
                            $"\n초과 {amount-target:N0}개 · 전체 재료 충족 여부는 시작 전에 확인하세요.", "제법 선택");
                    }
                });
            }
            _search.TextChanged += (_, _) => Filter(); Items.SelectedIndexChanged += (_, _) => SelectionChanged(); Quantity.ValueChanged += (_, _) => SelectionChanged();
            Facility.SelectedIndexChanged += (_, _) => { UpdateFacilityTabs(); Filter(); };
            Owned.Text = "—"; UpdateExecution();
        }

        private TableLayoutPanel BuildFacilityTabs()
        {
            var tabs = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = FacilityUiOrder.Length,
                RowCount = 1,
                Margin = new Padding(0, 4, 0, 4),
                BackColor = Color.Transparent,
                AccessibleName = "가공 시설 탭"
            };
            tabs.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            foreach (string facility in FacilityUiOrder)
            {
                tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / FacilityUiOrder.Length));
                string title = facility switch
                {
                    "목재 가공 시설" => "목재",
                    "금속 가공 시설" => "금속",
                    "가죽 가공 시설" => "가죽",
                    "옷감 가공 시설" => "옷감",
                    "약품 가공 시설" => "약품",
                    "식재료 가공 시설" => "식재료",
                    _ => facility.Replace(" 시설", "")
                };
                var button = PageButton(title, () =>
                {
                    if (Facility.Items.Contains(facility))
                        Facility.SelectedItem = facility;
                });
                button.AccessibleName = "가공 시설 " + title;
                button.Margin = new Padding(2);
                button.Font = new Font("맑은 고딕", 10.5f, FontStyle.Bold);
                _facilityTabButtons[facility] = button;
                tabs.Controls.Add(button);
            }

            UpdateFacilityTabs();
            return tabs;
        }

        private void UpdateFacilityTabs()
        {
            string? selected = Facility.SelectedItem?.ToString();
            foreach (var pair in _facilityTabButtons)
            {
                pair.Value.BackColor = pair.Key == selected ? Accent : CardBg2;
                pair.Value.ForeColor = pair.Key == selected ? _taskPalette.PrimaryText : TitleText;
                pair.Value.Invalidate();
            }
        }

        private static string? RecipeFacility(AlteringRecipe recipe)
            => AlteringFacilityResolver.Resolve(recipe);

        private void StyleField(Control control)
        {
            control.Dock = DockStyle.Fill; control.BackColor = CardBg2; control.ForeColor = TitleText;
            control.Margin = new Padding(3, 5, 3, 5);
            control.Font = new Font("맑은 고딕", 13f);
            if (control is TextBox text) text.BorderStyle = BorderStyle.None;
        }

        private void StyleListBox(ListBox list)
        {
            list.Dock = DockStyle.Fill; list.BorderStyle = BorderStyle.None; list.BackColor = CardBg2; list.ForeColor = TitleText;
            list.IntegralHeight = false; list.DrawMode = DrawMode.OwnerDrawFixed; list.ItemHeight = 32; list.Margin = Padding.Empty;
            list.DrawItem += (_, e) =>
            {
                if (e.Index < 0) return;
                bool selected = (e.State & DrawItemState.Selected) != 0;
                using var background = new SolidBrush(selected ? AccentSoft : CardBg2);
                e.Graphics.FillRectangle(background, e.Bounds);
                var bounds = Rectangle.Inflate(e.Bounds, -9, 0);
                Color foreground = selected ? Blue : TitleText;
                const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                var item = list.Items[e.Index];
                (string name, string quantity) = item switch
                {
                    AlteringQueueChoice altering => (altering.Plan.DisplayName, $"{altering.Plan.TargetQuantity:N0}개"),
                    GatheringQueueChoice gathering => (gathering.DisplayName, $"목표 {gathering.TargetTotal:N0}개"),
                    _ => (item?.ToString() ?? "", "")
                };
                if (quantity.Length == 0)
                    TextRenderer.DrawText(e.Graphics, name, list.Font, bounds, foreground, flags);
                else
                {
                    string number = $"{e.Index + 1}.";
                    int numberWidth = TextRenderer.MeasureText(number, list.Font).Width + 4;
                    int quantityWidth = TextRenderer.MeasureText(quantity, list.Font).Width + 4;
                    TextRenderer.DrawText(e.Graphics, number, list.Font,
                        new Rectangle(bounds.X, bounds.Y, numberWidth, bounds.Height), foreground, flags);
                    TextRenderer.DrawText(e.Graphics, name, list.Font,
                        new Rectangle(bounds.X + numberWidth, bounds.Y, Math.Max(0, bounds.Width - numberWidth - quantityWidth), bounds.Height),
                        foreground, flags);
                    TextRenderer.DrawText(e.Graphics, quantity, list.Font,
                        new Rectangle(bounds.Right - quantityWidth, bounds.Y, quantityWidth, bounds.Height),
                        foreground, flags | TextFormatFlags.Right);
                }
                if ((e.State & DrawItemState.Focus) != 0) ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds);
            };
        }

        private Control BuildLabeledField(string caption, Control control, string tag)
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, BackColor = Color.Transparent };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(new Label { Text = caption, Dock = DockStyle.Fill, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty }, 0, 0);
            var field = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0, 3, 0, 2), Tag = tag };
            var surface = new LauncherCard { Dock = DockStyle.None, BackColor = CardBg2, Margin = Padding.Empty };
            control.Dock = DockStyle.None; surface.Controls.Add(control); field.Controls.Add(surface);
            field.Resize += (_, _) => LayoutField(field); layout.Controls.Add(field, 0, 1); LayoutField(field); return layout;
        }

        private Control BuildListArea(string caption)
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, BackColor = Color.Transparent };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(new Label { Text = caption, Dock = DockStyle.Fill, ForeColor = TitleText, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("맑은 고딕", 17f, FontStyle.Bold, GraphicsUnit.Pixel) }, 0, 0);
            var surface = new LauncherCard { Dock = DockStyle.Fill, BackColor = CardBg2, Padding = new Padding(5), Margin = new Padding(0, 2, 0, 2) };
            surface.Controls.Add(Items); layout.Controls.Add(surface, 0, 1); return layout;
        }

        private Control BuildAlteringQueueArea()
        {
            // Title, actions, and actionable feedback each need their own row.
            // Disabled queue buttons used to look clickable without any reason.
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
                Margin = Padding.Empty, BackColor = Color.Transparent,
                AccessibleName = IsAltering ? "다중가공 작업 목록 영역" : "순차채집 목표 보유량 목록 영역"
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(new Label
            {
                Text = IsAltering ? "다중가공 작업 목록" : "순차채집 목록 (최대 5종)", Dock = DockStyle.Fill,
                ForeColor = TitleText, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = false,
                Font = new Font("맑은 고딕", 17f, FontStyle.Bold, GraphicsUnit.Pixel)
            }, 0, 0);

            var buttons = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                Margin = Padding.Empty, Padding = Padding.Empty,
                BackColor = Color.Transparent, AccessibleName = IsAltering ? "다중가공 작업 관리" : "순차채집 목표 관리"
            };
            for (int i = 0; i < 3; i++)
                buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3f));
            _addQueue = PageButton("+ 추가", () => { if (IsAltering) AddCurrentAlteringQueue(); else AddCurrentGatheringQueue(); });
            _removeQueue = PageButton("삭제", () => { if (IsAltering) RemoveSelectedAlteringQueue(); else RemoveSelectedGatheringQueue(); });
            _clearQueue = PageButton("비우기", () => { if (IsAltering) ClearQueuedAlteringPlans(); else ClearQueuedGatheringPlans(); });
            _addQueue.AccessibleName = IsAltering ? "다중가공 작업 추가" : "순차채집 목표 추가";
            _removeQueue.AccessibleName = IsAltering ? "다중가공 작업 삭제" : "순차채집 목표 삭제";
            _clearQueue.AccessibleName = IsAltering ? "다중가공 작업 비우기" : "순차채집 목표 비우기";
            buttons.Controls.Add(_addQueue, 0, 0);
            buttons.Controls.Add(_removeQueue, 1, 0);
            buttons.Controls.Add(_clearQueue, 2, 0);
            layout.Controls.Add(buttons, 0, 1);
            _queueFeedback.AccessibleName = IsAltering ? "다중가공 작업 추가 안내" : "순차채집 목표 보유량 안내";
            _queueFeedback.Text = IsAltering
                ? "품목과 목표 수량을 선택한 다음 + 추가를 누르세요."
                : "목록은 총보유 목표(가방+보관함) · 목록 없이 F9는 추가 채집";
            _queueFeedback.Dock = DockStyle.Fill;
            _queueFeedback.TextAlign = ContentAlignment.MiddleLeft;
            _queueFeedback.AutoEllipsis = true;
            _queueFeedback.ForeColor = Muted;
            _queueFeedback.BackColor = Color.Transparent;
            _queueFeedback.Margin = new Padding(4, 0, 4, 0);
            layout.Controls.Add(_queueFeedback, 0, 2);

            var surface = new LauncherCard
            {
                Dock = DockStyle.Fill, BackColor = CardBg2,
                Padding = new Padding(5), Margin = new Padding(0, 2, 0, 2)
            };
            surface.Controls.Add(_alteringQueue);
            layout.Controls.Add(surface, 0, 3);
            return layout;
        }

        private void ShowQueueFeedback(string message, bool success = false)
        {
            // Always visible on the configuration page; not a game action.
            _queueFeedback.Text = message;
            _queueFeedback.ForeColor = success ? Green : _taskPalette.Warning;
            _owner._log.Write((IsAltering ? "[다중가공 설정] " : "[순차채집 설정] ") + message);
        }

        internal string QueueNeed(ProductionNeed need, IReadOnlyList<AlteringRecipe> recipes, bool toolOk)
        {
            if (_loading || _owner.AnyRunning || _owner._starting || need.Missing <= 0)
                return "작업 중이거나 부족량 없음";
            if (!IsAltering)
            {
                if (!toolOk || need.Required > 1000000 || LivingSkillGatheringCatalog.IsQuestOnlyMaterial(need.Name) ||
                    !LivingSkillGatheringCatalog.TryResolveBulk(need.Name, out _)) return "채집 경로 또는 도구 미확인";
                var entries = _alteringQueue.Items.Cast<GatheringQueueChoice>().ToArray();
                if (entries.Length >= 5 || entries.Any(x => x.DisplayName == need.Name)) return "채집 목록 가득 참 또는 중복";
                _alteringQueue.Items.Add(new GatheringQueueChoice(need.Name, (int)need.Required));
            }
            else
            {
                var candidates = recipes.Where(x => x.DisplayName == need.Name).ToArray();
                if (need.Missing > 1000000 || candidates.Length != 1 ||
                    RecipeFacility(candidates[0]) is not string facility ||
                    _alteringQueue.Items.Cast<AlteringQueueChoice>().Any(x => x.Plan.OutputName == need.Name))
                    return "가공 제법 미확인·복수 또는 중복";
                var plan = new AlteringPlan(facility, need.Name, (int)need.Missing, candidates[0].ProducedPerWork, false);
                plan.Validate();
                _alteringQueue.Items.Add(new AlteringQueueChoice(plan, candidates[0]));
            }
            UpdateExecution();
            return IsAltering ? "가공 등록" : "채집 등록";
        }

        private void AddCurrentAlteringQueue()
        {
            if (!IsAltering) return;
            if (_owner.AnyRunning || _owner._starting)
            {
                ShowQueueFeedback("다른 작업 실행 중에는 품목을 추가할 수 없습니다. F10 정지 후 다시 확인하세요.");
                return;
            }
            if (_loading)
            {
                ShowQueueFeedback("가공 제법 목록 조회 중입니다. 조회가 끝난 뒤 다시 추가하세요.");
                return;
            }
            if (Items.SelectedItem is not RecipeChoice)
            {
                ShowQueueFeedback("추가할 가공 품목을 먼저 선택하세요. 목록이 비어 있다면 새로고침하세요.");
                return;
            }

            try
            {
                var plan = _owner.SelectedAlteringQueuePlan();
                var recipe = ((RecipeChoice)Items.SelectedItem!).Recipe;
                bool checkAtStart = !recipe.Alterable && recipe.MissingIngredients.Count == 0;
                var queued = _alteringQueue.Items.Cast<AlteringQueueChoice>().ToArray();
                int existing = Array.FindIndex(queued, x =>
                    x.Plan.FacilityName == plan.FacilityName &&
                    x.Plan.DisplayName == plan.DisplayName &&
                    x.Plan.RecipeOrdinal == plan.RecipeOrdinal);

                var item = new AlteringQueueChoice(plan, recipe);
                if (existing >= 0)
                {
                    _alteringQueue.Items[existing] = item;
                    _alteringQueue.SelectedIndex = existing;
                    _owner._log.Write(
                        $"[다중가공] 작업 목표 갱신 · {plan.DisplayName} {plan.TargetQuantity:N0}개");
                }
                else
                {
                    _alteringQueue.Items.Add(item);
                    _alteringQueue.SelectedIndex = _alteringQueue.Items.Count - 1;
                    _owner._log.Write(
                        $"[다중가공] 작업 추가 · {plan.ScreenTitle} · {plan.DisplayName} {plan.TargetQuantity:N0}개");
                }

                if (checkAtStart)
                    ShowQueueFeedback(
                        $"목록 등록 완료 · {plan.DisplayName} {plan.TargetQuantity:N0}개 · 현재 CLI 가공 조건 미확인 · F9 시작 전 재검증",
                        success: false);
                else
                    ShowQueueFeedback($"추가 완료 · {plan.DisplayName} {plan.TargetQuantity:N0}개", success: true);
                UpdateExecution();
            }
            catch (Exception ex)
            {
                // Identity/quantity validation still rejects ambiguous recipes.
                // A temporarily unready but identified recipe may be queued for
                // later verification; never mistake queue editing for approval to run.
                ShowQueueFeedback("추가 실패 · " + ex.Message);
            }
        }

        // The five-entry standalone list is intentionally separate from F9 altering.
        // Queue edits cannot authorize game input, and quantities are TOTAL owned stock.
        private void AddCurrentGatheringQueue()
        {
            if (IsAltering) return;
            if (_owner.AnyRunning || _owner._starting || _loading)
            {
                ShowQueueFeedback("작업 중에는 순차채집 목록을 수정할 수 없습니다.");
                return;
            }
            if (Items.SelectedItem is not GatheringChoice choice || !choice.Item.ToolOk)
            {
                ShowQueueFeedback("채집 품목과 도구 상태를 확인하세요.");
                return;
            }
            string name = choice.Item.DisplayName;
            if (LivingSkillGatheringCatalog.IsQuestOnlyMaterial(name) ||
                !LivingSkillGatheringCatalog.TryResolveBulk(name, out _))
            {
                ShowQueueFeedback("직접 생활 스킬 채집이 확인된 재료만 등록할 수 있습니다.");
                return;
            }
            var entry = new GatheringQueueChoice(name, (int)Quantity.Value);
            var items = _alteringQueue.Items.Cast<GatheringQueueChoice>().ToArray();
            int existing = Array.FindIndex(items, x => x.DisplayName == name);
            if (existing >= 0)
                _alteringQueue.Items[existing] = entry;
            else if (items.Length >= 5)
            {
                ShowQueueFeedback("순차채집은 최대 5종까지 등록할 수 있습니다.");
                return;
            }
            else
                _alteringQueue.Items.Add(entry);
            _alteringQueue.SelectedIndex = existing >= 0 ? existing : _alteringQueue.Items.Count - 1;
            ShowQueueFeedback($"목표 보유량 등록 · {name} {entry.TargetTotal:N0}개 (가방+보관함 합산)", true);
            UpdateExecution();
        }

        private void RemoveSelectedGatheringQueue()
        {
            if (IsAltering) return;
            if (_owner.AnyRunning || _owner._starting) { ShowQueueFeedback("F10 정지 후 목록을 수정하세요."); return; }
            if (_alteringQueue.SelectedIndex < 0) { ShowQueueFeedback("삭제할 품목을 선택하세요."); return; }
            string name = _alteringQueue.SelectedItem?.ToString() ?? "채집 품목";
            _alteringQueue.Items.RemoveAt(_alteringQueue.SelectedIndex);
            ShowQueueFeedback("삭제 완료 · " + name, true);
            UpdateExecution();
        }

        private void ClearQueuedGatheringPlans()
        {
            if (IsAltering) return;
            if (_owner.AnyRunning || _owner._starting) { ShowQueueFeedback("F10 정지 후 목록을 수정하세요."); return; }
            _alteringQueue.Items.Clear();
            ShowQueueFeedback("순차채집 목록 비움 · 목록 없이 F9는 기존 추가 채집 방식", true);
            UpdateExecution();
        }

        private void RemoveSelectedAlteringQueue()
        {
            if (!IsAltering) return;
            if (_owner.AnyRunning || _owner._starting)
            {
                ShowQueueFeedback("다른 작업 실행 중에는 목록을 변경할 수 없습니다. F10 정지 후 다시 확인하세요.");
                return;
            }
            if (_alteringQueue.SelectedIndex < 0)
            {
                ShowQueueFeedback("삭제할 작업을 먼저 목록에서 선택하세요.");
                return;
            }
            string removed = _alteringQueue.SelectedItem?.ToString() ?? "작업";
            _alteringQueue.Items.RemoveAt(_alteringQueue.SelectedIndex);
            _owner._log.Write("[다중가공] 작업 삭제 · " + removed);
            ShowQueueFeedback("삭제 완료 · " + removed, success: true);
            UpdateExecution();
        }

        internal void ClearQueuedAlteringPlans()
        {
            if (!IsAltering) return;
            if (_owner.AnyRunning || _owner._starting)
            {
                ShowQueueFeedback("다른 작업 실행 중에는 목록을 비울 수 없습니다. F10 정지 후 다시 확인하세요.");
                return;
            }
            int count = _alteringQueue.Items.Count;
            if (count == 0)
            {
                ShowQueueFeedback("비울 작업이 없습니다. 먼저 품목을 추가하세요.");
                return;
            }
            _alteringQueue.Items.Clear();
            _owner._log.Write("[다중가공] 작업 목록 비움 · " + count + "종");
            ShowQueueFeedback("비우기 완료 · " + count + "종", success: true);
            UpdateExecution();
        }

        private Control BuildSummaryCard(string caption, bool condition)
        {
            var card = new LauncherCard { Padding = new Padding(12, 6, 12, 7), Margin = new Padding(0, condition ? 4 : 0, 0, condition ? 0 : 4) };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, BackColor = Color.Transparent };
            layout.ColumnStyles.Add(new(SizeType.Absolute, 0)); layout.ColumnStyles.Add(new(SizeType.Percent, 100));
            layout.RowStyles.Add(new(SizeType.Absolute, 24)); layout.RowStyles.Add(new(SizeType.Percent, 50)); layout.RowStyles.Add(new(SizeType.Percent, 50));
            var heading = new Label { Text = caption, Dock = DockStyle.Fill, ForeColor = TitleText, Font = new Font("맑은 고딕", 13f, FontStyle.Bold), BackColor = Color.Transparent };
            layout.Controls.Add(heading, 0, 0); layout.SetColumnSpan(heading, 2);
            var icon = condition ? _toolIcon : _itemIcon;
            icon.Dock = DockStyle.Fill; icon.BackColor = Color.Transparent; icon.Margin = new Padding(0, 1, 6, 0);
            icon.Paint += (_, e) => DrawResourceIcon(e.Graphics, icon.ClientRectangle, condition);
            // Keep the summary text-only; no material or tool artwork.
            layout.Controls.Add(condition ? _condition : _selectedName, 1, 1);
            layout.Controls.Add(condition ? _materials : Owned, 1, 2);
            card.Controls.Add(layout); return card;
        }

        private static GraphicsPath Rounded(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath(); float d = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90); path.AddArc(bounds.Right-d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right-d, bounds.Bottom-d, d, d, 0, 90); path.AddArc(bounds.X, bounds.Bottom-d, d, d, 90, 90);
            path.CloseFigure(); return path;
        }

        private sealed class LauncherCard : Panel
        {
            private Color WindowBg => TaskPalette.For(this).WindowBg;
            private Color PanelBg => TaskPalette.For(this).PanelBg;
            private Color Border => TaskPalette.For(this).Border;
            private Color TitleText => TaskPalette.For(this).TitleText;
            private Color Blue => TaskPalette.For(this).Blue;
            private Color Green => TaskPalette.For(this).Green;
            private Color CardBg => TaskPalette.For(this).CardBg;
            private Color CardBg2 => TaskPalette.For(this).CardBg2;
            private Color Accent => TaskPalette.For(this).Accent;
            private Color AccentSoft => TaskPalette.For(this).AccentSoft;
            private Color Muted => TaskPalette.For(this).Muted;
            private Color Line => TaskPalette.For(this).Line;
            internal LauncherCard()
            {
                Dock = DockStyle.Fill; BackColor = CardBg;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width < 3 || Height < 3) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(SurfaceColor(Parent));
                var bounds = new RectangleF(1, 1, Width-2, Height-2);
                using var shape = Rounded(bounds, 12);
                using var fill = new SolidBrush(BackColor);
                using var border = new Pen(Line);
                e.Graphics.FillPath(fill, shape); e.Graphics.DrawPath(border, shape);
            }
        }

        private void DrawProgress(Graphics graphics)
        {
            if (_progress.Width < 2 || _progress.Height < 2) return;
            graphics.Clear(CardBg); graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new RectangleF(0, 0, _progress.Width-1, _progress.Height-1);
            using var path = Rounded(bounds, 7); using var track = new SolidBrush(Line);
            graphics.FillPath(track, path);
            if (_percent > 0)
            {
                using var filled = Rounded(new RectangleF(0, 0, Math.Max(8, bounds.Width*_percent/100f), bounds.Height), 7);
                using var fill = new SolidBrush(Accent);
                graphics.FillPath(fill, filled);
            }
        }

        private void DrawResourceIcon(Graphics graphics, Rectangle bounds, bool tool)
        {
            if (bounds.Width < 2 || bounds.Height < 2) return;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var saved = graphics.Save();
            float size = Math.Min(bounds.Width, bounds.Height);
            graphics.TranslateTransform((bounds.Width-size)/2, (bounds.Height-size)/2); graphics.ScaleTransform(size/64, size/64);
            if (tool)
            {
                // Decorative tool symbol, not a claim about the exact equipped tool.
                using var handle = new Pen(Color.FromArgb(153, 102, 60), 7) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                graphics.DrawLine(handle, 14, 54, 45, 16);
                using var steel = new Pen(Color.FromArgb(190, 216, 242), 7) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                graphics.DrawLine(steel, 21, 14, 49, 29);
            }
            else
            {
                // Neutral material artwork: CLI selection text remains authoritative.
                PointF[] top = IsAltering ? new[] {new PointF(8,28),new PointF(39,10),new PointF(58,22),new PointF(27,40)}
                    : new[] {new PointF(12,24),new PointF(27,10),new PointF(47,18),new PointF(54,40),new PointF(29,50),new PointF(8,40)};
                using var ore = new LinearGradientBrush(new Rectangle(5,5,55,50), Color.FromArgb(226, 233, 245), Color.FromArgb(110, 133, 165), 50f);
                graphics.FillPolygon(ore, top);
                using var facet = new SolidBrush(Color.FromArgb(91, 116, 148));
                graphics.FillPolygon(facet, IsAltering ? new[] {new PointF(27,40),new PointF(58,22),new PointF(55,38),new PointF(25,56)}
                    : new[] {new PointF(27,28),new PointF(47,18),new PointF(54,40),new PointF(29,50)});
                using var edge = new Pen(Color.FromArgb(220, 234, 250), 1);
                graphics.DrawPolygon(edge, top);
            }
            graphics.Restore(saved);
        }
        private sealed class LauncherCombo : ComboBox
        {
            private Color WindowBg => TaskPalette.For(this).WindowBg;
            private Color PanelBg => TaskPalette.For(this).PanelBg;
            private Color Border => TaskPalette.For(this).Border;
            private Color TitleText => TaskPalette.For(this).TitleText;
            private Color Blue => TaskPalette.For(this).Blue;
            private Color Green => TaskPalette.For(this).Green;
            private Color CardBg => TaskPalette.For(this).CardBg;
            private Color CardBg2 => TaskPalette.For(this).CardBg2;
            private Color Accent => TaskPalette.For(this).Accent;
            private Color AccentSoft => TaskPalette.For(this).AccentSoft;
            private Color Muted => TaskPalette.For(this).Muted;
            private Color Line => TaskPalette.For(this).Line;
            internal LauncherCombo() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(CardBg2);
                TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(4, 0, Math.Max(1, Width - 32), Height), Enabled ? TitleText : Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(e.Graphics, "⌄", Font, new Rectangle(Width - 28, 0, 24, Height), Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
                if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -2, -2));
            }
            protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
        }
        private void StyleCombo(ComboBox combo)
        {
            combo.FlatStyle = FlatStyle.Flat;
            combo.DrawMode = DrawMode.OwnerDrawFixed;
            combo.DrawItem += (_, e) =>
            {
                using var background = new SolidBrush((e.State & DrawItemState.Selected) != 0 ? AccentSoft : CardBg2);
                e.Graphics.FillRectangle(background, e.Bounds);
                string text = e.Index >= 0 ? combo.Items[e.Index]?.ToString() ?? "" : "품목을 선택하세요";
                TextRenderer.DrawText(e.Graphics, text, combo.Font, Rectangle.Inflate(e.Bounds, -5, 0),
                    combo.Enabled ? TitleText : Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
        }
        private Button PageButton(string caption, Action action)
        {
            var button = new ProductionButton { Text = caption, Dock = DockStyle.Fill, BackColor = CardBg2, ForeColor = TitleText,
                Font = new Font("맑은 고딕", 15f, FontStyle.Bold), Margin = new Padding(3), Cursor = Cursors.Hand };
            button.Click += (_, _) => action(); return button;
        }
        private sealed class ProductionButton : Button
        {
            private Color WindowBg => TaskPalette.For(this).WindowBg;
            private Color PanelBg => TaskPalette.For(this).PanelBg;
            private Color Border => TaskPalette.For(this).Border;
            private Color TitleText => TaskPalette.For(this).TitleText;
            private Color Blue => TaskPalette.For(this).Blue;
            private Color Green => TaskPalette.For(this).Green;
            private Color CardBg => TaskPalette.For(this).CardBg;
            private Color CardBg2 => TaskPalette.For(this).CardBg2;
            private Color Accent => TaskPalette.For(this).Accent;
            private Color AccentSoft => TaskPalette.For(this).AccentSoft;
            private Color Muted => TaskPalette.For(this).Muted;
            private Color Line => TaskPalette.For(this).Line;
            internal ProductionButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true); }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width < 3 || Height < 3) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(SurfaceColor(Parent));
                var bounds = new RectangleF(1, 1, Width-2, Height-2);
                using var shape = Rounded(bounds, 10);
                bool primary = Enabled && BackColor == Accent;
                using var fill = new SolidBrush(primary ? Accent : CardBg2);
                using var border = new Pen(primary ? Accent : Line, 1f);
                e.Graphics.FillPath(fill, shape); e.Graphics.DrawPath(border, shape);
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4));
            }
        }
        private void AddRow(TableLayoutPanel form, int row, string caption, Control control)
        {
            form.Controls.Add(new Label { Text = caption, Dock = DockStyle.Fill, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
            var field = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(3, 5, 3, 5), Tag = "production-field" };
            var surface = new LauncherCard { Dock = DockStyle.None, BackColor = CardBg2 };
            control.Dock = DockStyle.None;
            surface.Controls.Add(control); field.Controls.Add(surface);
            field.Resize += (_, _) => LayoutField(field);
            form.Controls.Add(field, 1, row); LayoutField(field);
        }

        private void LayoutField(Control field)
        {
            var surface = field.Controls[0]; var control = surface.Controls[0];
            int height = Math.Min(field.Height, Math.Max(control.Font.Height + 8, (int)(44 * _layoutScale)));
            int inset = Math.Max(4, (int)(11 * _layoutScale));
            surface.Bounds = new Rectangle(0, Math.Max(0, (field.Height - height) / 2), field.Width, height);
            control.Width = Math.Max(1, surface.Width - inset * 2);
            control.Location = new Point(inset, Math.Max(0, (surface.Height - control.Height) / 2));
        }

        private sealed record PageMetric(Control Control, string Family, float Size, FontStyle Style, Padding Padding, Padding Margin);
        private static Padding ScalePadding(Padding p, float scale) => new((int)(p.Left * scale), (int)(p.Top * scale), (int)(p.Right * scale), (int)(p.Bottom * scale));
        private static IEnumerable<Control> Descendants(Control root)
        {
            foreach (Control child in root.Controls) { yield return child; foreach (var nested in Descendants(child)) yield return nested; }
        }

        private static Color SurfaceColor(Control? control)
        {
            while (control != null)
            {
                if (control.BackColor.A == 255) return control.BackColor;
                control = control.Parent;
            }
            return TaskPalette.Light.WindowBg;
        }

        internal async Task LoadCatalogAsync(bool force = false)
        {
            if (_loading || (_loaded && !force) || _owner.AnyRunning || _owner._gatheringDiagnosticRunning) return;
            _loading = true; UpdateExecution();
            try
            {
                if (IsAltering)
                {
                    // Read-only CLI snapshot. Display order is NOT recipe identity.
                    var response = await _owner._cli.GetAlterableItemsAsync(CancellationToken.None);
                    IReadOnlyList<AlteringRecipe> recipes;
                    try
                    {
                        recipes = AlteringQueries.ParseRecipes(response);
                    }
                    catch (Exception)
                    {
                        // A changed CLI field type can break parsing before the
                        // normal catalog summary is available. Retain field names
                        // only; never persist arbitrary raw response values.
                        _owner._log.Write("[CLI][가공 제법] 파싱 실패 · " +
                            AlteringQueries.DescribeCatalogSchema(
                                response, Array.Empty<AlteringRecipe>()));
                        throw;
                    }
                    var counts = recipes.GroupBy(x => x.DisplayName, StringComparer.Ordinal)
                        .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
                    var yields = recipes.GroupBy(x => (x.DisplayName, x.ProducedPerWork))
                        .ToDictionary(g => g.Key, g => g.Count());
                    var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
                    _choices = recipes.Select(r => (object)new RecipeChoice(
                        r,
                        ordinals[r.DisplayName] = ordinals.GetValueOrDefault(r.DisplayName) + 1,
                        counts[r.DisplayName] > 1,
                        yields[(r.DisplayName, r.ProducedPerWork)] > 1)).ToArray();
                    _owner._log.Write("[CLI][가공 제법] " +
                        AlteringQueries.DescribeCatalogSchema(response, recipes));
                }
                else
                {
                    string? selectedBeforeRefresh = SelectedName;
                    var raw = await _owner._cli.GetGatherableItemsAsync(CancellationToken.None);
                    if (!raw.Success)
                        throw new InvalidDataException("채집 목록 원본 조회에 실패했습니다.");

                    _owner._log.Write("[자동 채집][CLI 구조] " +
                        GatheringQueries.DescribeCatalogSchema(raw, selectedBeforeRefresh));

                    _choices = GatheringQueries.ParseCatalog(raw)
                        .Select(x => (object)new GatheringChoice(x)).ToArray();
                }
                _loaded = true;
                if (IsDisposed) return;
                if (IsAltering) ApplySavedAlteringSessionSelection();
                else Filter();
                CliStatus = "정상";
                await _owner.RefreshProductionStateAsync(this);
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                _loaded = false; _choices = Array.Empty<object>(); Items.Items.Clear();
                _condition.Text = "목록 조회 실패 · 새로고침하세요"; Owned.Text = "조회 실패";
                CliStatus = "연결 확인 필요";
                _owner._log.Write($"[{AccessibleName}] 목록 조회 실패: {ex.Message}");
            }
            finally { _loading = false; if (!IsDisposed) UpdateExecution(); }
        }

        private void ApplySavedAlteringSessionSelection()
        {
            if (!IsAltering) return;
            // F9 does not offer implicit recovery of previous multi/single
            // batches. The user explicitly selects this run's orders and the
            // middle manager controls every facility and registration.
            // Historical N02/F05 files remain on disk for diagnostics only.
            Filter(refuseMissingRecipe: true);
        }

        private void Filter(bool refuseMissingRecipe = false)
        {
            object? previous = Items.SelectedItem;
            IEnumerable<object> visible = _choices;

            if (IsAltering && Facility.SelectedItem is string facility)
                visible = visible.Where(x => x is RecipeChoice r &&
                    RecipeFacility(r.Recipe) == facility);
            string search = _search.Text.Trim();
            if (!string.IsNullOrWhiteSpace(search))
                visible = visible.Where(x => x.ToString()!.Contains(search, StringComparison.OrdinalIgnoreCase));

            Items.BeginUpdate();
            Items.Items.Clear();
            Items.Items.AddRange(visible.ToArray());
            var displayed = Items.Items.Cast<object>().ToArray();
            int index = -1;
            if (previous is RecipeChoice oldRecipe)
            {
                // Preserve the chosen recipe by its observable variant, not by its
                // old position or duplicate name. An indistinguishable variant is
                // never silently substituted during a refresh.
                var matches = displayed.Select((x, i) => (x, i))
                    .Where(x => x.x is RecipeChoice r &&
                        r.Recipe.DisplayName == oldRecipe.Recipe.DisplayName &&
                        r.Recipe.ProducedPerWork == oldRecipe.Recipe.ProducedPerWork &&
                        RecipeFacility(r.Recipe) == RecipeFacility(oldRecipe.Recipe))
                    .ToArray();
                if (matches.Length == 1) index = matches[0].i;
            }
            else if (previous is GatheringChoice oldGathering)
                index = Array.FindIndex(displayed, x =>
                    x is GatheringChoice g && g.Item.DisplayName == oldGathering.Item.DisplayName);
            if (refuseMissingRecipe && previous is RecipeChoice && index < 0)
            {
                // A refreshed CLI response no longer proves the previously chosen
                // variant. Do not silently switch to another recipe or facility.
                _owner._log.Write("[CLI][가공 제법] 기존 선택 제법이 새 목록에서 유일하게 확인되지 않아 선택 해제");
                Items.EndUpdate();
                SelectionChanged();
                return;
            }
            if (index < 0)
                index = Array.FindIndex(displayed, x => x is RecipeChoice r &&
                    !r.Ambiguous && (r.Recipe.Alterable || r.Recipe.MissingIngredients.Count > 0));
            if (index < 0)
                index = Array.FindIndex(displayed, x => x is RecipeChoice { Ambiguous: false } ||
                    x is GatheringChoice);
            // All remaining variants are ambiguous: require an explicit choice,
            // and refuse to add any of them until identity can be verified.
            if (index >= 0) Items.SelectedIndex = index;
            Items.EndUpdate();
            SelectionChanged();
        }

        private void SelectionChanged()
        {
            Owned.Text = "확인 중"; _owner._productionNextPoll = DateTime.MinValue;
            _selectedName.Text = SelectedName ?? "품목을 선택하세요";
            _itemIcon.Invalidate();
            if (Items.SelectedItem is GatheringChoice g)
            { _condition.Text = g.Item.ToolOk ? "사용 가능" : "확인 필요"; _condition.ForeColor = g.Item.ToolOk ? Green : _taskPalette.Warning; _materials.Text = g.Item.ToolOk ? "선택 품목의 도구 사용 가능" : "채집 도구를 확인하세요"; }
            else if (Items.SelectedItem is RecipeChoice r)
            {
                _condition.Text = r.Ambiguous ? "제법 구분 필요" :
                    r.Recipe.Alterable ? "가능" : r.Recipe.MissingIngredients.Count > 0 ? "재료 부족" : "확인 필요";
                _condition.ForeColor = r.Recipe.Alterable ? Green : _taskPalette.Warning;
                string facility = Facility.SelectedItem?.ToString() ?? FacilityUiOrder[0];
                var previewPlan = new AlteringPlan(
                    facility, r.Recipe.DisplayName, (int)Quantity.Value, r.Recipe.ProducedPerWork, false, r.Ordinal);
                _materials.Text = AlteringMaterialEstimate.Describe(previewPlan, r.Recipe) +
                    $" · 1회 {r.Recipe.ProducedPerWork}개" +
                    (r.Recipe.ProducedPerWork is 34 or 50
                        ? $" × {previewPlan.RequiredWorks:N0}회 = {previewPlan.ExpectedQuantity:N0}개" +
                          (previewPlan.ExpectedQuantity > previewPlan.TargetQuantity
                              ? $" (목표보다 {previewPlan.ExpectedQuantity - previewPlan.TargetQuantity:N0}개 초과)" : "")
                        : "");
                if (PreferExactBulk)
                {
                    var (recommendation, tail) = ExactBulkRecipe.Split(previewPlan,
                        _choices.OfType<RecipeChoice>().Select(x => x.Recipe).ToArray());
                    if (tail is not null)
                        _materials.Text = $"F9 혼합 예상 · {recommendation.ProducedPerWork}개 × {recommendation.RequiredWorks}회 + {tail.ProducedPerWork}개 × {tail.RequiredWorks}회 (우클릭 해제)";
                    else if (recommendation != previewPlan)
                        _materials.Text = $"F9 대량 우선 · {recommendation.ProducedPerWork}개 × {recommendation.RequiredWorks}회 · 시작 시 재확인 (우클릭 해제)";
                }
            }
            else { _condition.Text = "품목을 선택하세요"; _materials.Text = "—"; Owned.Text = "—"; }
            UpdateExecution();
        }

        internal void UpdateExecution()
        {
            bool running = _owner.AnyRunning && !_owner._gatheringDiagnosticRunning;
            bool busy = running || _owner._starting || _owner._gatheringDiagnosticRunning;
            bool available = Items.SelectedItem switch
            {
                GatheringChoice { Item.ToolOk: true } => true,
                RecipeChoice r => !r.Ambiguous &&
                    (r.Recipe.Alterable || r.Recipe.MissingIngredients.Count > 0),
                _ => false
            };
            foreach (var field in new Control[] { Items, Quantity, _reload }) field.Enabled = !busy && !_loading;
            _search.Enabled = !busy && !_loading;
            Facility.Enabled = !busy && !_loading;
            foreach (var tab in _facilityTabButtons.Values) tab.Enabled = !busy && !_loading;
            if (_inspect is not null) _inspect.Enabled = !busy && !_loading && SelectedName is not null;
            // Configuration is a safe read-only UI operation. Allow click
            // when idle even if recipe readiness is unknown; the guarded
            // handler explains missing selection/invalid plan instead of a
            // grey, silently non-responsive button. F9 safety is unchanged.
            if (_addQueue is not null) _addQueue.Enabled = !busy;
            // Let all three idle queue-management buttons explain invalid
            // preconditions on click. The handlers still forbid any edits while
            // the scheduler or another worker holds execution ownership.
            if (_removeQueue is not null) _removeQueue.Enabled = !busy;
            if (_clearQueue is not null) _clearQueue.Enabled = !busy;
            _alteringQueue.Enabled = !busy;
            bool hasBatch = IsAltering && _alteringQueue.Items.Count > 0;
            bool hasGatherBatch = !IsAltering && _alteringQueue.Items.Count > 0;
            _start.Text = hasBatch
                ? $"▶   다중가공 {_alteringQueue.Items.Count}종 시작 (F9)"
                : hasGatherBatch
                    ? $"▶   순차채집 {_alteringQueue.Items.Count}종 시작 (F9)"
                    : "▶   " + AccessibleName + " 시작 (F9)";
            _start.Enabled = !busy && !_loading && (available || hasBatch || hasGatherBatch);
            if (_resume is not null) _resume.Enabled = !busy && !_loading;
            _stop.Enabled = running;
            bool ownRun = _owner._activeMode == (IsAltering ? "가공" : "채집");
            bool ownResult = _owner._productionLastMode == (IsAltering ? "가공" : "채집") && _owner._productionDisplayName == SelectedName;
            long current = ownRun || ownResult ? _owner._productionCurrentQuantity : 0;
            int target = ownRun ? _owner._productionTargetQuantity : (int)Quantity.Value;
            int percent = target > 0 ? (int)Math.Clamp(current * 100 / target, 0, 100) : 0;
            _progressText.Text = $"진행 수량  {current:N0} / {target:N0}";
            _percentage.Text = $"진행률  {percent}%"; _percent = percent; _progress.Invalidate();
            _progressText.AccessibleName = $"진행 수량 {current} / {target}, 진행률 {percent}%";
            var startedAt = _owner._dungeonStartedAt; var stoppedAt = _owner._dungeonStoppedAt;
            var elapsed = ownRun && startedAt.HasValue ? DateTime.Now - startedAt.Value
                : ownResult && stoppedAt.HasValue && startedAt.HasValue ? stoppedAt.Value - startedAt.Value : TimeSpan.Zero;
            string state = ownRun ? "실행 중" : _loading ? "목록 조회 중" : ownResult && _owner._runError is not null ? "오류" : "대기 중";
            _state.Text = $"현재 상태  {state}";
            _condition.Text = $"현재 단계  {(ownRun ? _owner.ActiveAlteringWait ?? _owner._statusValue.Text : "—")}"; _condition.ForeColor = TitleText;
            _elapsed.Text = $"경과 시간  {elapsed:hh\\:mm\\:ss}";
            _collection.Text = IsAltering ? $"완료 작업  {CompletedWorks?.ToString() ?? "0"}회   ·   획득 수량  {current:N0}개" : $"획득 수량  {current:N0}개";
            _character.Text = $"오류 횟수  {(_owner._runError is null ? 0 : 1)}회";
            _cli.Text = $"CLI 상태  {CliStatus}"; _cli.ForeColor = CliStatus == "정상" ? Green : Muted;
            _character.ForeColor = _owner._runError is null ? Muted : _taskPalette.Error;
        }
    }
    private string? _productionLastMode;

    // Observe the core's post-existing-work baseline without changing its workflow.
    private sealed class ProductionAlteringData(IAlteringData inner, Action<long> baseline) : IAlteringData
    {
        private bool _captured;
        private long _baseline;
        internal long Gained { get; private set; }
        public Task<IReadOnlyList<AlteringRecipe>> RecipesAsync(CancellationToken ct) => inner.RecipesAsync(ct);
        public Task<IReadOnlyList<AlteringWork>> WorksAsync(CancellationToken ct) => inner.WorksAsync(ct);
        public async Task<long> ItemCountAsync(string name, CancellationToken ct)
        {
            long value = await inner.ItemCountAsync(name, ct);
            if (!_captured) { _captured = true; _baseline = value; baseline(value); }
            Gained = Math.Max(0, value - _baseline);
            return value;
        }
    }
}
