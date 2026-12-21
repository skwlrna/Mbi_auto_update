using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace FishingAutomation;

public sealed partial class MainForm
{
    private ReferenceDashboard? _referenceDashboard;

    private void BuildLayout()
    {
        _mode.Items.AddRange(new object[] { "낚시", "던전", "어비스", "페카 심층", "가공", "채집", "제작", "스케줄러" });
        _mode.SelectedIndex = 0;
        _dungeonDestination.Items.AddRange(new object[] { "현재 위치", "서리 계곡 1층", "서리 계곡 2층", "페론 고분 심층 1층", "페론 고분 심층 2층" });
        _dungeonDestination.SelectedIndex = 0;
        _abyssDungeon.Items.AddRange(new object[] { "허상의 정박지", "광기의 동굴", "흩어진 물길", "해저에 버려진 신전", "환영의 닻", "진홍의 요람" });
        _abyssDungeon.SelectedIndex = 0;
        _fullView = new Panel { Dock = DockStyle.Fill, BackColor = WindowBg };
        _referenceDashboard = new ReferenceDashboard(this) { Dock = DockStyle.Fill };
        _fullView.Controls.Add(_referenceDashboard);
        Controls.Add(_fullView);

        _miniView = new Panel { Dock = DockStyle.Fill, BackColor = NavBg, Padding = new Padding(12), Visible = false };
        var mini = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        mini.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        mini.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        mini.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        mini.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        var title = new Label { Text = "Mabi_Auto  ·  미니 모드", Dock = DockStyle.Fill, ForeColor = TitleText, TextAlign = ContentAlignment.MiddleLeft };
        title.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) DragReferenceWindow(); };
        mini.Controls.Add(title, 0, 0);
        foreach (var label in new[] { _miniStatus, _miniInfo })
        {
            label.Dock = DockStyle.Fill;
            label.ForeColor = TitleText;
            label.Font = new Font("맑은 고딕", 9f, FontStyle.Bold);
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.AutoEllipsis = true;
        }
        mini.Controls.Add(_miniStatus, 0, 1);
        mini.Controls.Add(_miniInfo, 0, 2);
        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
        for (int i = 0; i < 3; i++) actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
        actions.Controls.Add(SmallButton("정지 (F10)", StopSelected), 0, 0);
        actions.Controls.Add(SmallButton("전체 화면", () => ToggleMini(false)), 1, 0);
        actions.Controls.Add(SmallButton("종료", Close), 2, 0);
        mini.Controls.Add(actions, 0, 3);
        _miniView.Controls.Add(mini);
        Controls.Add(_miniView);
        _fullView.BringToFront();
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int message, IntPtr wParam, IntPtr lParam);

    private void DragReferenceWindow()
    {
        if (WindowState != FormWindowState.Normal) return;
        ReleaseCapture();
        SendMessage(Handle, 0x00A1, (IntPtr)2, IntPtr.Zero);
    }

    private bool HandleReferenceResize(ref Message m)
    {
        if (m.Msg != 0x0084 || WindowState != FormWindowState.Normal) return false;
        long point = m.LParam.ToInt64();
        var p = PointToClient(new Point(unchecked((short)point), unchecked((short)(point >> 16))));
        int edge = Math.Max(5, DeviceDpi / 20);
        bool left = p.X < edge, right = p.X >= ClientSize.Width - edge;
        bool top = p.Y < edge, bottom = p.Y >= ClientSize.Height - edge;
        int hit = top ? left ? 13 : right ? 14 : 12 : bottom ? left ? 16 : right ? 17 : 15 : left ? 10 : right ? 11 : 0;
        if (hit == 0) return false;
        m.Result = (IntPtr)hit;
        return true;
    }

    // Every caption and value is drawn from live controls/state. Only the supplied
    // banner and dungeon artwork are sampled from the reference; no status text is baked in.
    private sealed partial class ReferenceDashboard : Panel
    {
        private readonly MainForm _owner;
        private readonly Image _art;
        private readonly Image?[] _dungeonPreviews;
        private readonly List<(Control Control, RectangleF Bounds)> _positions = new();
        private readonly List<ReferenceButton> _gallery = new();
        private readonly ReferenceButton _abyssRoundStop;
        private readonly ReferenceButton _abyssHistory;
        private readonly List<ReferenceButton> _modeTabs = new();
        private readonly List<ReferenceButton> _navigationButtons = new();
        private readonly List<Control> _settingsControls = new();
        private bool _showSettings;
        private string _selectedNavigation = "홈";
        // Presentation-only, per-window theme. Task pages retain their existing palette.
        private bool _darkTheme;
        
        private Color WindowBg => _darkTheme ? Color.FromArgb(23, 23, 29) : Color.FromArgb(250, 251, 252);
        private Color NavBg => _darkTheme ? Color.FromArgb(29, 30, 38) : Color.White;
        private Color CardBg => _darkTheme ? Color.FromArgb(35, 37, 46) : Color.White;
        private Color CardBg2 => _darkTheme ? Color.FromArgb(48, 51, 64) : Color.FromArgb(235, 238, 245);
        private Color TitleText => _darkTheme ? Color.FromArgb(239, 241, 250) : Color.FromArgb(35, 39, 56);
        private Color Blue => _darkTheme ? Color.FromArgb(173, 186, 255) : Color.FromArgb(7, 81, 213);
        private Color Green => _darkTheme ? Color.FromArgb(107, 222, 164) : Color.FromArgb(22, 128, 81);
        private Color Accent => _darkTheme ? Color.FromArgb(59, 70, 113) : Color.FromArgb(224, 231, 255);
        private Color AccentSoft => _darkTheme ? Color.FromArgb(48, 57, 87) : Color.FromArgb(233, 237, 255);
        private Color Muted => _darkTheme ? Color.FromArgb(170, 179, 200) : Color.FromArgb(93, 101, 117);
        private Color Line => _darkTheme ? Color.FromArgb(62, 66, 82) : Color.FromArgb(218, 222, 230);
        private bool _showHome = true;
        private readonly ToolTip _tips = new();
        private ContextMenuStrip? _openMenu;
        private readonly Font _baseFont = new("맑은 고딕", 16f, FontStyle.Regular, GraphicsUnit.Pixel);
        // The dashboard paints many captions every refresh. Reuse GDI fonts by
        // integer pixel size instead of creating one for every text draw.
        private readonly Dictionary<(int Pixels, bool Bold), Font> _textFonts = new();
        private Color _text => TitleText;
        private Color _cyan => Blue;
        private Color _green => Green;
        private Color _line => Line;
        private float ScaleX => Math.Max(1, Width) / 1448f;
        private float ScaleY => Math.Max(1, Height) / 1086f;
        private float ContentScaleX => Math.Max(1, Width) / 1216f;
        private float ContentOffset => -232f * ContentScaleX;
        private float MapX(float x) => ContentOffset + x * ContentScaleX;
        private float UnmapX(float x) => (x - ContentOffset) / ContentScaleX;

        private Rectangle MapBounds(RectangleF r)
        {
            bool header = r.Y < 65f;
            float scale = header ? ScaleX : ContentScaleX;
            return Rectangle.Round(new RectangleF(header ? r.X * scale : MapX(r.X),
                r.Y * ScaleY, r.Width * scale, r.Height * ScaleY));
        }

        private void ToggleTheme()
        {
            _openMenu?.Close();
            _darkTheme = !_darkTheme;
            BackColor = WindowBg;
            foreach (var (control, _) in _positions)
            {
                if (control is ReferenceButton || control is CheckBox || control is MaskedTextBox)
                {
                    control.BackColor = control is MaskedTextBox ? CardBg2 : CardBg;
                    control.ForeColor = TitleText;
                }
            }
            _owner._alteringPage.SetTaskTheme(_darkTheme);
            _owner._gatheringPage.SetTaskTheme(_darkTheme);
            _owner._craftingPage.SetTaskTheme(_darkTheme);
            _owner._schedulerPage.SetTaskTheme(_darkTheme);
            StyleWorkspaceLog(_owner._logView);
            Invalidate(true);
        }
        private string EffectiveMode => _owner._activeMode ?? _owner._mode.SelectedItem?.ToString() ?? "낚시";
        private bool ShouldShowAbyssDungeonPicker =>
            string.Equals(EffectiveMode, "어비스", StringComparison.Ordinal);
        private bool ShouldShowProductionPage => _owner._productionPageMode is "가공" or "채집" or "제작" or "스케줄러";

        public ReferenceDashboard(MainForm owner)
        {
            _owner = owner;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("FishingAutomation.ReferenceArtwork.png");
            if (stream is null)
            {
                _art = new Bitmap(1448, 1086);
                using var artGraphics = Graphics.FromImage(_art);
                artGraphics.Clear(WindowBg);
            }
            else
            {
                using var original = Image.FromStream(stream);
                _art = new Bitmap(original);
            }
            BackColor = WindowBg;

            _dungeonPreviews = new Image?[]
            {
                LoadDungeonPreview("hallucination_anchorage.jpg"),
                LoadDungeonPreview("madness_cave.jpg"),
                LoadDungeonPreview("scattered_waterway.jpg")
            };

            // v70: HOME-only scheduled stop control. Keep it in the unused top-banner area,
            // use one full caption and a dark masked time field so it visually matches the
            // custom-painted dashboard instead of looking like a separate Windows widget.
            var autoStopCheck = new CheckBox
            {
                Text = "자동 정지",
                AccessibleName = "자동 정지",
                Checked = owner._autoStopEnabled,
                AutoSize = false,
                FlatStyle = FlatStyle.Flat,
                BackColor = CardBg,
                ForeColor = _text,
                Font = new Font(_baseFont.FontFamily, 9.5f, FontStyle.Regular, GraphicsUnit.Point),
                CheckAlign = ContentAlignment.MiddleLeft,
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.Hand,
                Padding = new Padding(3, 0, 0, 1)
            };
            autoStopCheck.FlatAppearance.BorderSize = 0;

            var autoStopTime = new MaskedTextBox("00:00")
            {
                AccessibleName = "자동 정지 시간",
                Text = $"{owner._autoStopTime.Hours:00}:{owner._autoStopTime.Minutes:00}",
                TextAlign = HorizontalAlignment.Center,
                BackColor = CardBg2,
                ForeColor = TitleText,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font(_baseFont.FontFamily, 9.5f, FontStyle.Bold, GraphicsUnit.Point),
                PromptChar = ' ',
                HidePromptOnLeave = false,
                InsertKeyMode = InsertKeyMode.Overwrite,
                RejectInputOnFirstFailure = true,
                ShortcutsEnabled = true,
                AutoSize = false
            };

            void CommitAutoStopTime()
            {
                string[] parts = autoStopTime.Text.Trim().Split(':');
                if (parts.Length == 2 && int.TryParse(parts[0], out int hour) &&
                    int.TryParse(parts[1], out int minute) &&
                    hour is >= 0 and <= 23 && minute is >= 0 and <= 59)
                {
                    owner.SetAutoStopTime(DateTime.Today.AddHours(hour).AddMinutes(minute));
                    autoStopTime.Text = $"{hour:00}:{minute:00}";
                }
                else
                {
                    autoStopTime.Text = $"{owner._autoStopTime.Hours:00}:{owner._autoStopTime.Minutes:00}";
                }
            }

            autoStopCheck.CheckedChanged += (_, _) => owner.SetAutoStopEnabled(autoStopCheck.Checked);
            autoStopTime.Leave += (_, _) => CommitAutoStopTime();
            autoStopTime.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                CommitAutoStopTime();
                e.SuppressKeyPress = true;
            };
            autoStopTime.GotFocus += (_, _) =>
                autoStopTime.BeginInvoke(new Action(autoStopTime.SelectAll));

            Controls.Add(autoStopCheck);
            Controls.Add(autoStopTime);

            // At the normal 0.65 HOME scale these become roughly 104px + 86px wide,
            // enough for the complete caption and HH:mm without touching nearby cards.
            var autoStopCheckBounds = new RectangleF(1010, 195, 170, 38);
            var autoStopTimeBounds = new RectangleF(1190, 197, 110, 34);
            _positions.Add((autoStopCheck, autoStopCheckBounds));
            _positions.Add((autoStopTime, autoStopTimeBounds));
            autoStopCheck.Bounds = Rectangle.Round(new RectangleF(autoStopCheckBounds.X * ScaleX, autoStopCheckBounds.Y * ScaleY, autoStopCheckBounds.Width * ScaleX, autoStopCheckBounds.Height * ScaleY));
            autoStopTime.Bounds = Rectangle.Round(new RectangleF(autoStopTimeBounds.X * ScaleX, autoStopTimeBounds.Y * ScaleY, autoStopTimeBounds.Width * ScaleX, autoStopTimeBounds.Height * ScaleY));

            AddButton("최소화", new(1247, 8, 64, 48), () => owner.WindowState = FormWindowState.Minimized, "min", "chrome");
            AddButton("최대화 / 복원", new(1312, 8, 64, 48), () =>
            {
                owner.MaximizedBounds = Screen.FromControl(owner).WorkingArea;
                owner.WindowState = owner.WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            }, "max", "chrome");
            AddButton("닫기", new(1377, 8, 64, 48), owner.Close, "close", "chrome");
            BuildWorkspaceNavigation(owner);
            _modeTabs.Add(AddButton("던전", new(412, 175, 148, 54), () => SelectMode(1), "swords", "mode-tab"));
            _modeTabs.Add(AddButton("어비스", new(256, 175, 148, 54), () => SelectMode(2), "abyss", "mode-tab"));

            // The mode cards have no chevron. Their caption area still opens the
            // existing destination selector when a dungeon/abyss mode is active.
            owner._updateButton = AddButton("업데이트 확인", new(270, 485, 310, 56), () => _ = owner.CheckForUpdatesAsync(true), "", "quiet");
            _settingsControls.Add(owner._updateButton);
            _settingsControls.Add(AddButton("아이템 현황", new(930, 485, 240, 56), () =>
            {
                using var status = new ItemStatusForm(owner._cli, () => !owner.AnyRunning && owner._activeMode is null);
                status.ShowDialog(owner);
            }, "", "quiet"));
            for (int i = 0; i < owner._abyssDungeon.Items.Count; i++)
            {
                int index = i;
                var card = AbyssCardBounds(i);
                var choose = AddButton("선택하기", new(card.X + 8, card.Bottom - 48, card.Width - 16, 38),
                    () => SelectDungeon(index), "radio", "choose");
                choose.Tag = i;
                _gallery.Add(choose);
                owner._dungeonButtons.Add(choose);
            }
            _abyssRoundStop = AddButton("이번 판까지만", new(776, 962, 238, 75), owner.RequestAbyssRoundStop, "", "quiet");
            _abyssHistory = AddButton("어비스 판별 기록", new(280, 548, 240, 54), owner.ShowAbyssRoundHistory, "", "quiet");
            owner._logToggle = new Button { Visible = false };
            owner._mainActionButton = AddButton("자동 실행 시작", new(1040, 962, 380, 75), () =>
            {
                if (owner.AnyRunning) owner.StopSelected(); else owner.StartSelected();
            }, "play", "action");
            owner._logView = owner.BuildLogPanel();
            owner._logView.Dock = DockStyle.None;
            owner._logView.Visible = false;
            StyleWorkspaceLog(owner._logView);
            Controls.Add(owner._logView);
            _positions.Add((owner._logView, new(256, 175, 1166, 770)));
            owner._alteringPage = new ProductionPage(owner, true);
            owner._gatheringPage = new ProductionPage(owner, false);
            owner._craftingPage = new CraftingPage(owner);
            owner._schedulerPage = new SchedulerPage(owner);
            foreach (Control page in new Control[] { owner._alteringPage, owner._gatheringPage, owner._craftingPage, owner._schedulerPage })
            {
                Controls.Add(page);
                var bounds = new RectangleF(256, 81, 1166, 858);
                _positions.Add((page, bounds));
                page.Bounds = Rectangle.Round(new RectangleF(bounds.X * ScaleX, bounds.Y * ScaleY, bounds.Width * ScaleX, bounds.Height * ScaleY));
            }
            UpdateAbyssDungeonPickerVisibility();
            AccessibleName = "Mabi Auto 대시보드";
        }

        private void StyleWorkspaceLog(Control view)
        {
            view.BackColor = CardBg;
            foreach (Control control in view.Controls)
            {
                control.BackColor = CardBg;
                control.ForeColor = TitleText;
                foreach (Control child in control.Controls)
                {
                    if (child is TextBoxBase) child.BackColor = CardBg;
                    child.ForeColor = TitleText;
                }
            }
        }

        public void NavigateToMode(int mode) => SelectMode(mode);

        private void SelectMode(int mode)
        {
            _owner.SafeUiAction("현재 모드 선택", () =>
            {
                if (_owner.AnyRunning || _owner._activeMode is not null) return;
                if (mode < 0 || mode >= _owner._mode.Items.Count) return;
                _showHome = false;
                _showSettings = false;
                // Log diagnostics is a separate destination, not an overlay
                // that should remain above automation, production or scheduling.
                if (_owner._logExpanded)
                {
                    _owner._logExpanded = false;
                    _owner.ApplyLogVisibility();
                }
                _selectedNavigation = mode switch { 0 => "낚시", 1 or 2 or 3 => "전투", 4 => "가공", 5 => "채집", 6 => "제작", 7 => "스케줄러", _ => "홈" };
                _owner._productionPageMode = mode == 4 ? "가공" : mode == 5 ? "채집" : mode == 6 ? "제작" : mode == 7 ? "스케줄러" : null;
                _owner._mode.SelectedIndex = mode;
                UpdateAbyssDungeonPickerVisibility();
                if (_owner._productionPageMode == "가공")
                    _ = _owner._alteringPage.LoadCatalogAsync();
                else if (_owner._productionPageMode == "채집")
                    _ = _owner._gatheringPage.LoadCatalogAsync();
                else if (_owner._productionPageMode == "제작")
                    _ = _owner._craftingPage.LoadCatalogAsync();
                else if (_owner._productionPageMode == "스케줄러")
                    _owner._schedulerPage.RefreshSnapshot();
                _owner.UpdateDashboard();
            });
        }

        private void SelectRegularDungeon(int index)
        {
            _owner.SafeUiAction("던전 선택", () =>
            {
                if (_owner.AnyRunning || _owner._activeMode is not null) return;
                if (index < 0 || index >= _owner._dungeonDestination.Items.Count) return;
                _owner._mode.SelectedIndex = 1;
                _owner._dungeonDestination.SelectedIndex = index;
                _owner.UpdateDashboard();
            });
        }

        private void SelectDungeon(int index)
        {
            _owner.SafeUiAction("어비스 던전 선택", () =>
            {
                if (_owner.AnyRunning || _owner._activeMode is not null) return;
                if (index < 0 || index >= _owner._abyssDungeon.Items.Count) return;
                _owner._mode.SelectedIndex = 2;
                _owner._abyssDungeon.SelectedIndex = index;
                _owner.UpdateDashboard();
            });
        }

        private void ShowModeMenu()
        {
            if (_owner.AnyRunning || _owner._activeMode is not null) return;
            ShowMenu(new[] { "낚시", "던전", "어비스" },
                index => SelectMode(index), 935, 252);
        }

        private void ShowDungeonMenu()
        {
            if (_owner.AnyRunning || _owner._activeMode is not null) return;

            string mode = _owner._mode.SelectedItem?.ToString() ?? "";
            if (string.Equals(mode, "던전", StringComparison.Ordinal))
            {
                ShowMenu(_owner._dungeonDestination.Items.Cast<string>().ToArray(), SelectRegularDungeon, 933, 245);
                return;
            }

            if (string.Equals(mode, "페카 심층", StringComparison.Ordinal))
            {
                ShowMenu(new[] { "페카 심층 1-1", "페카 심층 2-1" }, index =>
                {
                    if (_owner.AnyRunning || _owner._activeMode is not null) return;
                    _owner._selectedPeacaRoute = index == 1 ? "peaca_d2_1" : "peaca_d1_1";
                    _owner.UpdateDashboard();
                }, 933, 245);
                return;
            }

            if (string.Equals(mode, "어비스", StringComparison.Ordinal))
            {
                ShowMenu(new[] { "허상의 정박지", "광기의 동굴", "흩어진 물길", "해저에 버려진 신전", "환영의 닻", "진홍의 요람" }, SelectDungeon, 933, 245);
            }
        }

        private void ShowMenu(string[] captions, Action<int> action, int x, int y)
        {
            _owner.SafeUiAction("선택 메뉴 열기", () =>
            {
                // Disposing a ContextMenuStrip synchronously from its Closed event can
                // race the final ToolStrip click/paint messages. Keep only one menu open
                // and let the closed menu be collected after WinForms has finished with it.
                if (_openMenu is { IsDisposed: false, Visible: true })
                    _openMenu.Close();

                var menu = new ContextMenuStrip
                {
                    BackColor = CardBg,
                    ForeColor = _text,
                    Font = Font,
                    ShowImageMargin = false
                };
                _openMenu = menu;

                for (int i = 0; i < captions.Length; i++)
                {
                    int index = i;
                    menu.Items.Add(captions[i], null, (_, _) => _owner.SafeUiAction("선택 메뉴 항목", () => action(index)));
                }

                menu.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_openMenu, menu)) _openMenu = null;
                };

                menu.Show(this, new Point((int)MapX(x), (int)(y * ScaleY)));
            });
        }

        private ReferenceButton AddButton(string text, RectangleF bounds, Action action, string icon, string kind)
        {
            var button = new ReferenceButton(this, icon, kind)
            {
                Text = text, AccessibleName = text, Cursor = Cursors.Hand,
                TabStop = kind != "chrome",
                BackColor = CardBg, ForeColor = TitleText,
                FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false
            };
            if (kind == "chrome") button.FlatAppearance.BorderSize = 0;
            button.Click += (_, _) => _owner.SafeUiAction(text, action);
            Controls.Add(button);
            _positions.Add((button, bounds));
            if (bounds.X < 232f) _tips.SetToolTip(button, text);
            if (kind == "nav") _navigationButtons.Add(button);
            return button;
        }

        public void UpdateAbyssDungeonPickerVisibility()
        {
            bool log = _owner._logExpanded;
            bool production = ShouldShowProductionPage && !_showHome && !_showSettings && !log;
            bool execution = !_showHome && !_showSettings && !log && !production;
            foreach (var button in _todayWorkButtons) button.Visible = _showHome && !log;
            foreach (var button in _gallery) button.Visible = execution && ShouldShowAbyssDungeonPicker;
            _abyssRoundStop.Visible = execution && ShouldShowAbyssDungeonPicker && _owner._activeAbyssEngine is not null;
            _abyssHistory.Visible = execution && ShouldShowAbyssDungeonPicker;
            foreach (var tab in _modeTabs) tab.Visible = execution && _selectedNavigation == "전투";
            if (_owner._alteringPage is not null)
            {
                _owner._alteringPage.Visible = production && _owner._productionPageMode == "가공";
                _owner._gatheringPage.Visible = production && _owner._productionPageMode == "채집";
                _owner._craftingPage.Visible = production && _owner._productionPageMode == "제작";
                _owner._schedulerPage.Visible = production && _owner._productionPageMode == "스케줄러";
                foreach (var control in _settingsControls) control.Visible = _showSettings && !log;
                foreach (var (control, _) in _positions)
                    if (control is CheckBox or MaskedTextBox)
                        control.Visible = execution && _selectedNavigation == "낚시";
                _owner._mainActionButton.Visible = execution ||
                    (_owner.AnyRunning && (_showHome || log || _showSettings)) ||
                    (production && _owner._productionPageMode == "스케줄러");
                if (production && _owner._productionPageMode == "스케줄러") _owner._mainActionButton.BringToFront();
                _owner._logToggle.Visible = false;
                if (log) _owner._logView.BringToFront();
            }
            // Each WinForms owner-drawn button keeps its own paint surface.
            // Explicitly repaint previous choices when the active page changes.
            foreach (var nav in _navigationButtons) nav.Invalidate();
            foreach (var tab in _modeTabs) tab.Invalidate();
            foreach (var option in _gallery) option.Invalidate();
            Invalidate();
        }

        public void SetLogExpanded(bool expanded)
        {
            _owner._logView.Visible = expanded;
            UpdateAbyssDungeonPickerVisibility();
            if (expanded) _owner._logView.BringToFront();
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutPositions();
        }

        private void LayoutPositions()
        {
            if (_positions is null) return;
            SuspendLayout();
            try
            {
                foreach (var (control, r) in _positions)
                {
                    var bounds = MapBounds(r);
                    // Avoid repeatedly invalidating unchanged child surfaces.
                    if (control.Bounds != bounds) control.Bounds = bounds;
                }
            }
            finally { ResumeLayout(true); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            float x = UnmapX(e.X), y = e.Y / ScaleY;
            if (y < 65) { _owner.DragReferenceWindow(); return; }
            // Clicking the painted mode-card heading replaces the old down-arrow
            // hit target, so removing its icon doesn't remove dungeon selection.
            if (!_showHome && !_showSettings && !ShouldShowProductionPage && !_owner._logExpanded &&
                x >= 256 && x <= 996 && y >= 273 && y <= 396 &&
                EffectiveMode is "던전" or "어비스" or "페카 심층")
            {
                ShowDungeonMenu();
                return;
            }
            if (!_showHome && !_showSettings && ShouldShowAbyssDungeonPicker && !_owner._logExpanded)
            {
                for (int i = 0; i < _gallery.Count; i++)
                {
                    if (!AbyssCardBounds(i).Contains(x, y)) continue;
                    SelectDungeon(i);
                    return;
                }
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Y / ScaleY < 65)
            {
                _owner.MaximizedBounds = Screen.FromControl(_owner).WorkingArea;
                _owner.WindowState = _owner.WindowState == FormWindowState.Normal ? FormWindowState.Maximized : FormWindowState.Normal;
            }
        }

        private static GraphicsPath Round(RectangleF r, float radius = 8)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private void Card(Graphics g, RectangleF r, bool selected = false)
        {
            using var path = Round(r, 13);
            using var surface = new SolidBrush(selected ? AccentSoft : CardBg);
            g.FillPath(surface, path);
            using var pen = new Pen(selected ? _cyan : _line, selected ? 2 : 1);
            g.DrawPath(pen, path);
        }

        private void TextAt(Graphics g, string? text, RectangleF r, float size = 18, bool bold = false, Color? color = null, StringAlignment align = StringAlignment.Near, bool multiline = false)
        {
            // Convert the layout rectangle to device pixels, then draw without scaling glyphs.
            var points = new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Bottom) };
            using var transform = g.Transform;
            transform.TransformPoints(points);
            var bounds = Rectangle.FromLTRB((int)Math.Round(points[0].X), (int)Math.Round(points[0].Y),
                (int)Math.Round(points[1].X), (int)Math.Round(points[1].Y));
            float scale = Math.Min(Math.Abs(transform.Elements[0]), Math.Abs(transform.Elements[3]));
            int pixels = (int)Math.Max(size >= 18 ? 13f : 12f, Math.Round(size * scale));
            var key = (pixels, bold);
            if (!_textFonts.TryGetValue(key, out var font))
            {
                font = new Font(_baseFont.FontFamily, pixels,
                    bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                _textFonts.Add(key, font);
            }
            var state = g.Save();
            try
            {
                g.ResetTransform();
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                // The paint DC already clips to the invalidated area. The text bounds
                // are in device pixels, so do not reapply the Graphics clipping region.
                var flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
                flags |= align == StringAlignment.Center ? TextFormatFlags.HorizontalCenter
                    : align == StringAlignment.Far ? TextFormatFlags.Right : TextFormatFlags.Left;
                flags |= multiline || (text ?? "").Contains('\n')
                    ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
                TextRenderer.DrawText(g, text ?? "", font, bounds, color ?? _text, flags);
            }
            finally { g.Restore(state); }
        }

        private void Artwork(Graphics g, RectangleF destination, Rectangle source)
        {
            g.DrawImage(_art, destination, source, GraphicsUnit.Pixel);
        }

        private void Dot(Graphics g, float x, float y, float radius, Color color)
        {
            using var fill = new SolidBrush(color);
            g.FillEllipse(fill, x - radius, y - radius, radius * 2, radius * 2);
        }

        private static Image? LoadDungeonPreview(string fileName)
        {
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "abyss", "previews", fileName);
                if (!File.Exists(path)) return null;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var source = Image.FromStream(stream);
                return new Bitmap(source);
            }
            catch { return null; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(WindowBg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var headerState = g.Save();
            g.ScaleTransform(ScaleX, ScaleY);
            TextAt(g, "MABI AUTO", new(23, 7, 210, 51), 29, true, Blue);
            using (var line = new Pen(Line)) g.DrawLine(line, 0, 64, 1448, 64);
            g.Restore(headerState);

            var bodyState = g.Save();
            g.TranslateTransform(ContentOffset, 0);
            g.ScaleTransform(ContentScaleX, ScaleY);
            if (_owner._logExpanded)
                TextAt(g, "기록", new(256, 82, 530, 78), 34, true);
            else if (_showSettings)
                PaintWorkspaceSettings(g);
            else if (_showHome)
                PaintHome(g);
            else if (!ShouldShowProductionPage)
                PaintAutomation(g);
            g.Restore(bodyState);
        }

        // Read-only home. Every value is taken from the existing live runtime state,
        // rather than mock statistics or an invented scheduling calendar.
        private void PaintHome(Graphics g) => PaintWorkspaceHome(g);

        private void PaintAutomation(Graphics g)
        {
            TextAt(g, _selectedNavigation, new(256, 91, 800, 60), 34, true, TitleText);

            Card(g, new(256, 273, 740, 372));
            TextAt(g, EffectiveMode + " 모드", new(280, 295, 635, 42), 24, true, TitleText);
            using (var divider = new Pen(Line)) g.DrawLine(divider, 280, 396, 963, 396);
            TextAt(g, "작업 대상", new(280, 417, 168, 36), 17, false, Muted);
            TextAt(g, _owner._currentDungeonValue.Text, new(454, 417, 450, 36), 18, true, TitleText);
            TextAt(g, "최근 인식", new(280, 483, 168, 36), 17, false, Muted);
            TextAt(g, _owner._recentDetectValue.Text, new(454, 482, 469, 40), 18, true, TitleText);

            Card(g, new(1012, 273, 410, 372));
            TextAt(g, "실행 상태", new(1037, 295, 350, 40), 23, true, TitleText);
            Dot(g, 1051, 379, 8, _owner._statusValue.ForeColor);
            TextAt(g, _owner.ActiveAbyssWait ?? _owner._statusValue.Text, new(1074, 352, 320, 76), 22, true, TitleText, multiline: true);
            TextAt(g, "경과 시간", new(1037, 438, 160, 34), 16, false, Muted);
            TextAt(g, _owner._elapsedValue.Text, new(1200, 433, 196, 42), 19, true, TitleText, StringAlignment.Far);
            TextAt(g, "인식 상태", new(1037, 498, 160, 34), 16, false, Muted);
            TextAt(g, _owner._sysOcrValue.Text, new(1200, 493, 196, 42), 18, true, _owner._sysOcrValue.ForeColor, StringAlignment.Far);
            using (var track = new SolidBrush(CardBg2))
            using (var path = Round(new(1038, 573, 356, 10), 5)) g.FillPath(track, path);
            if (_owner._progress.Value > 0)
            {
                using var fill = new SolidBrush(Blue);
                using var path = Round(new(1038, 573, Math.Max(10, 356 * _owner._progress.Value / 100f), 10), 5);
                g.FillPath(fill, path);
            }

            if (ShouldShowAbyssDungeonPicker)
            {
                Card(g, new(256, 662, AbyssCardBounds(_gallery.Count - 1).Right - 256 + 14, 260));
                TextAt(g, "어비스 목적지", new(279, 677, 400, 35), 21, true, TitleText);
                string[] names = { "허상의 정박지", "광기의 동굴", "흩어진 물길", "해저에 버려진 신전", "환영의 닻", "진홍의 요람" };
                for (int i = 0; i < names.Length; i++)
                {
                    var card = AbyssCardBounds(i);
                    Card(g, card, i == _owner._abyssDungeon.SelectedIndex);
                    var preview = new RectangleF(card.X + 8, card.Y + 8, card.Width - 16, 16);
                    TextAt(g, i < 3 ? "시즌 2" : "시즌 3", preview, 13, false, Muted, StringAlignment.Center);
                    TextAt(g, names[i], new(preview.X, preview.Bottom, preview.Width, 26),
                        18, true, TitleText, StringAlignment.Center);
                }
            }
            else
            {
                Card(g, new(256, 662, 1166, 275));
                TextAt(g, "현재 작업 안내", new(279, 686, 1065, 40), 21, true, TitleText);
                string guide = EffectiveMode == "낚시" ? "낚시 자동화 · F8로 실제 키 입력을 테스트할 수 있습니다."
                    : "던전 자동화 · 게임 화면과 대상 상태를 확인하고 실행하세요.";
                TextAt(g, guide, new(279, 741, 1065, 58), 18, false, Muted, multiline: true);
                TextAt(g, "최근 기록은 상단 기록 탭에서 확인할 수 있습니다.", new(279, 830, 1065, 60), 16, false, Muted, multiline: true);
            }
        }

        private static RectangleF AbyssCardBounds(int index) => new(270 + index % 3 * 266, 710 + (index < 3 ? 104 : 0), 250, 98);

        private void Metric(Graphics g, RectangleF bounds, string caption, string? value, string icon, Color accent)
        {
            Card(g, bounds);
            TextAt(g, caption, new(bounds.X + 20, bounds.Y + 14, bounds.Width - 66, 27), 16, false, Muted);
            Icon(g, icon, new(bounds.Right - 43, bounds.Y + 18, 22, 22), accent);
            TextAt(g, string.IsNullOrWhiteSpace(value) ? "0" : value,
                new(bounds.X + 20, bounds.Y + 49, bounds.Width - 40, 52), 34, true, TitleText);
        }

        private void Info(Graphics g, RectangleF r, string icon, string caption, string value, float iconX)
        {
            Card(g, r);

            // The abyss status strings shown in "현재 단계" are considerably longer
            // than the other info-card values. Give that card a compact header row and
            // the full card width for the value so all three abyss dungeons can show
            // their stage text without clipping.
            if (caption == "현재 단계")
            {
                Icon(g, icon, new(r.X + 11, r.Y + 9, 25, 25), _cyan);
                TextAt(g, caption, new(r.X + 45, r.Y + 7, r.Width - 55, 28), 15);
                TextAt(g, value, new(r.X + 11, r.Y + 36, r.Width - 22, 44), 13, true, TitleText, StringAlignment.Center, multiline: true);
                return;
            }

            Icon(g, icon, new(iconX, r.Y + 24, 35, 35), _cyan);
            float left = iconX + 55;
            float reserved = caption is "현재 모드" or "선택 던전" ? 42 : 10;
            TextAt(g, caption, new(left, r.Y + 12, r.Right - left - reserved, 24), 16);
            TextAt(g, value, new(left, r.Y + 32, r.Right - left - reserved, 50), 18, true, TitleText);
        }

        private void Stat(Graphics g, float y, string icon, string caption, string value, Color c)
        {
            Icon(g, icon, new(844, y + 10, 26, 26), c);
            TextAt(g, caption, new(884, y, 124, 46), 16);
            TextAt(g, string.IsNullOrWhiteSpace(value) ? "0" : value, new(1007, y, 83, 46), 20, true, TitleText, StringAlignment.Far);
            if (y < 550) { using var pen = new Pen(Line); g.DrawLine(pen, 844, y + 48, 1096, y + 48); }
        }

        // Small vector icons remain crisp at arbitrary window sizes and Windows scaling.
        private void Icon(Graphics g, string name, RectangleF r, Color color)
        {
            var state = g.Save();
            g.TranslateTransform(r.X, r.Y);
            g.ScaleTransform(r.Width / 32, r.Height / 32);
            using var pen = new Pen(color, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var fill = new SolidBrush(color);
            switch (name)
            {
                case "home":
                    g.FillPolygon(fill, new PointF[] { new(1, 15), new(16, 2), new(31, 15), new(26, 15), new(26, 29), new(19, 29), new(19, 20), new(13, 20), new(13, 29), new(6, 29), new(6, 15) }); break;
                case "fish":
                    g.FillEllipse(fill, 9, 8, 21, 16); g.FillPolygon(fill, new PointF[] { new(12, 16), new(1, 7), new(1, 26) });
                    using (var eye = new SolidBrush(NavBg)) g.FillEllipse(eye, 23, 11, 3, 3); break;
                case "swords":
                    g.DrawLine(pen, 5, 3, 27, 28); g.DrawLine(pen, 27, 3, 5, 28); g.DrawLine(pen, 1, 19, 12, 30); g.DrawLine(pen, 20, 30, 31, 19); break;
                case "abyss":
                    g.FillPolygon(fill, new PointF[] { new(16, 0), new(30, 16), new(16, 32), new(2, 16) });
                    using (var hole = new SolidBrush(NavBg)) g.FillEllipse(hole, 10, 10, 12, 12); break;
                case "leaf": g.DrawArc(pen, 4, 3, 25, 25, 90, 270); g.DrawLine(pen, 2, 30, 28, 3); g.DrawLine(pen, 7, 27, 29, 3); break;
                case "settings":
                    g.DrawEllipse(pen, 8, 8, 16, 16); g.DrawEllipse(pen, 13, 13, 6, 6);
                    for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; g.DrawLine(pen, 16 + 10 * (float)Math.Cos(a), 16 + 10 * (float)Math.Sin(a), 16 + 15 * (float)Math.Cos(a), 16 + 15 * (float)Math.Sin(a)); } break;
                case "crosshair": g.DrawEllipse(pen, 5, 5, 22, 22); g.DrawLine(pen, 16, 0, 16, 10); g.DrawLine(pen, 16, 22, 16, 32); g.DrawLine(pen, 0, 16, 10, 16); g.DrawLine(pen, 22, 16, 32, 16); break;
                case "map": g.FillPolygon(fill, new PointF[] { new(2, 4), new(10, 1), new(10, 28), new(2, 31) }); g.FillPolygon(fill, new PointF[] { new(13, 2), new(20, 5), new(20, 31), new(13, 28) }); g.FillPolygon(fill, new PointF[] { new(23, 5), new(30, 1), new(30, 27), new(23, 31) }); break;
                case "calendar-clock":
                    g.DrawRectangle(pen, 2, 4, 26, 23); g.DrawLine(pen, 2, 11, 28, 11);
                    g.DrawLine(pen, 9, 0, 9, 8); g.DrawLine(pen, 22, 0, 22, 8);
                    g.FillEllipse(fill, 7, 16, 3, 3); g.FillEllipse(fill, 14, 16, 3, 3);
                    g.DrawEllipse(pen, 19, 19, 12, 12); g.DrawLine(pen, 25, 21, 25, 25); g.DrawLine(pen, 25, 25, 28, 27); break;
                case "scan-eye":
                    g.DrawLine(pen, 1, 10, 1, 2); g.DrawLine(pen, 1, 2, 9, 2);
                    g.DrawLine(pen, 23, 2, 31, 2); g.DrawLine(pen, 31, 2, 31, 10);
                    g.DrawLine(pen, 1, 22, 1, 30); g.DrawLine(pen, 1, 30, 9, 30);
                    g.DrawLine(pen, 23, 30, 31, 30); g.DrawLine(pen, 31, 30, 31, 22);
                    g.DrawEllipse(pen, 9, 11, 14, 11); g.FillEllipse(fill, 14, 14, 4, 4); break;
                case "list": for (int i = 0; i < 3; i++) { g.FillEllipse(fill, 1, 4 + i * 10, 4, 4); g.DrawLine(pen, 11, 6 + i * 10, 29, 6 + i * 10); } break;
                case "image": g.DrawRectangle(pen, 2, 3, 28, 26); g.FillEllipse(fill, 7, 7, 6, 6); g.DrawLines(pen, new PointF[] { new(3, 24), new(12, 17), new(17, 21), new(23, 14), new(29, 21) }); break;
                case "play": g.FillPolygon(fill, new PointF[] { new(5, 2), new(28, 16), new(5, 30) }); break;
                case "stats": for (int i = 0; i < 4; i++) g.FillRectangle(fill, i * 8, 26 - (i % 3 + 1) * 7, 4, (i % 3 + 1) * 7 + 3); break;
                case "check": g.DrawLines(pen, new PointF[] { new(3, 15), new(12, 25), new(29, 7) }); break;
                case "close": g.DrawLine(pen, 6, 6, 26, 26); g.DrawLine(pen, 26, 6, 6, 26); break;
                case "refresh": g.DrawArc(pen, 4, 4, 24, 24, 35, 285); g.DrawLines(pen, new PointF[] { new(27, 2), new(28, 13), new(17, 11) }); break;
                case "clock": g.DrawEllipse(pen, 3, 3, 26, 26); g.DrawLines(pen, new PointF[] { new(16, 8), new(16, 17), new(23, 21) }); break;
                case "pulse": g.DrawLines(pen, new PointF[] { new(1, 17), new(8, 17), new(13, 2), new(18, 29), new(23, 17), new(31, 17) }); break;
                case "game": g.DrawArc(pen, 1, 7, 30, 21, 170, 205); g.DrawLines(pen, new PointF[] { new(1, 18), new(1, 28), new(8, 29), new(12, 23), new(20, 23), new(24, 29), new(31, 28), new(31, 18) }); g.DrawLine(pen, 7, 12, 7, 20); g.DrawLine(pen, 3, 16, 11, 16); g.FillEllipse(fill, 23, 12, 4, 4); g.FillEllipse(fill, 19, 17, 4, 4); break;
                case "ocr": g.DrawLine(pen, 5, 4, 27, 4); g.DrawLine(pen, 16, 4, 16, 29); break;
                case "keyboard": g.DrawRectangle(pen, 1, 5, 30, 22); for (int y = 11; y <= 17; y += 6) for (int x = 7; x < 28; x += 6) g.FillRectangle(fill, x, y, 3, 2); g.DrawLine(pen, 8, 23, 24, 23); break;
                case "send": g.DrawPolygon(pen, new PointF[] { new(1, 12), new(31, 1), new(22, 30), new(14, 18) }); g.DrawLine(pen, 14, 18, 29, 3); break;
                case "bell": g.DrawArc(pen, 7, 3, 18, 22, 180, 180); g.DrawLines(pen, new PointF[] { new(7, 13), new(7, 22), new(3, 25), new(29, 25), new(25, 22), new(25, 13) }); g.DrawArc(pen, 12, 24, 8, 6, 0, 180); break;
                case "server": for (int y = 3; y < 28; y += 10) { g.DrawRectangle(pen, 3, y, 26, 7); g.FillEllipse(fill, 6, y + 2, 3, 3); } break;
                case "log": g.DrawRectangle(pen, 6, 2, 20, 28); for (int y = 9; y <= 23; y += 7) g.DrawLine(pen, 11, y, 21, y); break;
                case "min": g.DrawLine(pen, 7, 16, 25, 16); break;
                case "max": g.DrawRectangle(pen, 7, 7, 18, 18); break;
                case "chevron": g.DrawLines(pen, new PointF[] { new(7, 12), new(16, 21), new(25, 12) }); break;
                case "sidebar":
                    g.DrawRectangle(pen, 3, 5, 26, 22); g.DrawLine(pen, 12, 5, 12, 27); break;
                case "stop": g.FillRectangle(fill, 6, 6, 20, 20); break;
                case "pin":
                    g.DrawLines(pen, new PointF[] { new(12, 3), new(23, 14), new(19, 18), new(9, 8), new(12, 3) });
                    g.DrawLine(pen, 15, 15, 4, 28); break;
                case "arrow-up-right":
                    g.DrawLine(pen, 5, 27, 26, 6); g.DrawLine(pen, 12, 6, 26, 6);
                    g.DrawLine(pen, 26, 6, 26, 20); break;
            }
            g.Restore(state);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _openMenu?.Dispose(); } catch { }
                _art.Dispose();
                foreach (var preview in _dungeonPreviews) preview?.Dispose();
                foreach (var font in _textFonts.Values) font.Dispose();
                _textFonts.Clear();
                _baseFont.Dispose();
                _tips.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class ReferenceButton : Button
        {
            private readonly ReferenceDashboard _ui;
            private readonly string _icon, _kind;
            private bool _hover, _pressed;
            public ReferenceButton(ReferenceDashboard ui, string icon, string kind)
            {
                _ui = ui; _icon = icon; _kind = kind;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                if (kind == "chrome")
                {
                    // Do not let native Button focus/border visuals masquerade as hover.
                    FlatStyle = FlatStyle.Flat;
                    FlatAppearance.BorderSize = 0;
                    FlatAppearance.MouseOverBackColor = _ui.NavBg;
                    FlatAppearance.MouseDownBackColor = _ui.NavBg;
                    UseVisualStyleBackColor = false;
                    TabStop = false;
                }
            }
            protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hover = _pressed = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
            protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                float sx = Top < 65f * _ui.ScaleY ? _ui.ScaleX : _ui.ContentScaleX, sy = _ui.ScaleY;
                g.ScaleTransform(sx, sy);
                float w = Width / sx, h = Height / sy;
                if (_kind == "nav")
                {
                    bool active = Text == (_ui._owner._logExpanded ? "기록" : _ui._selectedNavigation);
                    using var fill = new SolidBrush(_hover && !active ? _ui.CardBg2 : _ui.NavBg);
                    g.FillRectangle(fill, 0, 0, w, h);
                    if (active)
                    {
                        using var marker = new SolidBrush(_ui.Blue);
                        g.FillRectangle(marker, 0, h - 4, w, 4);
                    }
                    _ui.TextAt(g, Text, new(0, 0, w, h), 19, active,
                        active ? _ui.Blue : _ui.TitleText, StringAlignment.Center);
                    return;
                }
                if (_kind == "today-work")
                {
                    using var bg = new SolidBrush(_hover || Focused ? _ui.AccentSoft : _ui.CardBg2);
                    using var todayRowShape = Round(new RectangleF(0, 0, w, h), 9);
                    g.FillPath(bg, todayRowShape);
                    _ui.TextAt(g, Text, new(15, 0, w - 57, h), 17, false, _ui.TitleText);
                    _ui.Icon(g, "arrow-up-right", new(w - 33, (h - 18) / 2, 18, 18), _ui.TitleText);
                    return;
                }
                if (_kind == "card-link")
                {
                    using var bg = new SolidBrush(_pressed ? _ui.AccentSoft : _hover ? _ui.CardBg2 : _ui.AccentSoft);
                    using var cardLinkShape = Round(new RectangleF(0.5f, 0.5f, Math.Max(1, w - 1), Math.Max(1, h - 1)), 9);
                    g.FillPath(bg, cardLinkShape);
                    _ui.Icon(g, "arrow-up-right", new(7, 7, w - 14, h - 14), _ui.TitleText);
                    return;
                }
                if (_kind == "chrome")
                {
                    // Normal is completely flat. Only actual pointer hover/press
                    // paints a box; Close uses the familiar red hover feedback.
                    bool hot = Enabled && (_hover || _pressed);
                    bool close = _icon == "close";
                    Color surface = !hot ? _ui.NavBg : close
                        ? (_pressed ? Color.FromArgb(178, 34, 47) : Color.FromArgb(220, 53, 69))
                        : (_pressed ? _ui.AccentSoft : _ui.CardBg2);
                    using (var background = new SolidBrush(surface))
                        g.FillRectangle(background, 0, 0, w, h);
                    if (hot && !close)
                    {
                        using var outline = new Pen(_ui.Line, 1);
                        g.DrawRectangle(outline, 0.5f, 0.5f, Math.Max(1, w - 1), Math.Max(1, h - 1));
                    }
                    Color iconColor = !Enabled ? _ui.Muted : hot && close ? Color.White : _ui.TitleText;
                    _ui.Icon(g, _icon, new((w - 24) / 2, (h - 24) / 2, 24, 24), iconColor);
                    return;
                }
                bool selected = _kind == "choose" && Tag is int index && index == _ui._owner._abyssDungeon.SelectedIndex;
                bool action = _kind == "action";
                bool nav = _kind.StartsWith("nav");
                bool navSelected = nav && (Text == "실행 기록"
                    ? _ui._owner._logExpanded
                    : !_ui._owner._logExpanded && Text == _ui._selectedNavigation);
                bool modeSelected = _kind == "mode-tab" && Text == _ui.EffectiveMode;
                bool strong = action || selected || navSelected || modeSelected;
                // Unselected WORKSPACE entries retain visible card backgrounds and borders.
                Color top = navSelected || modeSelected ? _ui.AccentSoft : action ? _ui.Accent : nav ? _ui.NavBg : _ui.CardBg;
                Color bottom = top;
                if (action && _ui._owner.AnyRunning) { top = Color.FromArgb(170, 46, 63); bottom = Color.FromArgb(108, 25, 45); }
                if (_kind == "danger") top = bottom = _ui._darkTheme ? Color.FromArgb(103, 43, 55) : Color.FromArgb(253, 232, 235);
                if (_pressed) top = action ? _ui.AccentSoft : (navSelected || modeSelected ? _ui.AccentSoft : _ui.CardBg2);
                else if (_hover && !navSelected && !modeSelected) top = action ? _ui.AccentSoft : _ui.CardBg2;
                if (!Enabled) { top = bottom = _ui.CardBg2; }
                using (var baseFill = new SolidBrush(nav ? _ui.NavBg : _ui.WindowBg)) g.FillRectangle(baseFill, 0, 0, w, h);
                var r = new RectangleF(1, 1, Math.Max(1, w - 2), Math.Max(1, h - 2));
                using var shape = Round(r, action ? 11 : 7);
                {
                    using var fill = new SolidBrush(top);
                    g.FillPath(fill, shape);
                    using var border = new Pen(navSelected || modeSelected || selected ? _ui._cyan : _ui._line, navSelected || modeSelected || selected ? 1.7f : 1f);
                    if (!nav || navSelected) g.DrawPath(border, shape);
                    if (navSelected)
                    {
                        using var marker = new SolidBrush(_ui._cyan);
                        g.FillRectangle(marker, 4, 15, 4, Math.Max(4, h - 30));
                    }
                }
                Color fg = !Enabled ? _ui.Muted : action && _ui._owner.AnyRunning ? Color.White : action ? _ui.TitleText : navSelected || modeSelected ? _ui.Blue : _ui.TitleText;
                if (_kind == "danger") fg = _ui._darkTheme ? Color.FromArgb(255, 175, 184) : Color.FromArgb(175, 34, 48);
                {
                    string caption = Text.TrimStart('●', '○', '▶', '■', '▤', ' ');
                    float font = action ? 19 : nav ? 19 : _kind == "mode-tab" ? 19 : _kind == "log" ? 19 : _kind == "quiet" && w < 150 ? 14 : 18;
                    if (_kind == "sidebar-toggle")
                        _ui.Icon(g, _icon, new((w - 28) / 2, (h - 28) / 2, 28, 28), fg);
                    else if (nav || _kind == "mode-tab") { _ui.Icon(g, _icon, new(18, (h - 30) / 2, 30, 30), fg); _ui.TextAt(g, caption, new(67, 0, w - 73, h), font, strong, fg); }
                    else if (_kind == "choose")
                    {
                        using var ring = new Pen(selected ? _ui._cyan : fg, 2);
                        g.DrawEllipse(ring, 14, (h - 20) / 2, 20, 20);
                        if (selected) _ui.Dot(g, 24, h / 2, 6, _ui._cyan);
                        _ui.TextAt(g, selected ? "선택됨" : "선택하기", new(43, 0, w - 78, h), font, selected, fg, StringAlignment.Center);
                    }
                    else if (_kind == "log")
                    {
                        _ui.Icon(g, "log", new(28, (h - 28) / 2, 28, 28), fg);
                        _ui.TextAt(g, caption, new(76, 0, w - 130, h), font, false, fg);
                        _ui.Icon(g, "chevron", new(w - 46, (h - 24) / 2, 24, 24), fg);
                    }
                    else if (action)
                    {
                        float px = Math.Max(13f, MathF.Round(font * Math.Min(sx, sy)));
                        using var labelFont = new Font(_ui._baseFont.FontFamily, px, FontStyle.Bold, GraphicsUnit.Pixel);
                        float textWidth = TextRenderer.MeasureText(caption, labelFont,
                            Size.Empty, TextFormatFlags.NoPadding).Width / sx;
                        float startX = Math.Max(12f, (w - (30f + 14f + textWidth)) / 2f);
                        if (_ui._owner.AnyRunning)
                        {
                            using var stop = new SolidBrush(fg);
                            g.FillRectangle(stop, startX + 5, (h - 21) / 2, 21, 21);
                        }
                        else _ui.Icon(g, "play", new(startX, (h - 30) / 2, 30, 30), fg);
                        _ui.TextAt(g, caption, new(startX + 44, 0, textWidth + 12, h),
                            font, true, fg, StringAlignment.Center);
                    }
                    else _ui.TextAt(g, caption, new(5, 0, w - 10, h), font, false, fg, StringAlignment.Center);
                }
                if (Focused && ShowFocusCues)
                {
                    using var focus = new Pen(_ui.Blue, 1) { DashStyle = DashStyle.Dot };
                    g.DrawRectangle(focus, 5, 5, Math.Max(1, w - 10), Math.Max(1, h - 10));
                }
            }
        }
    }
}
