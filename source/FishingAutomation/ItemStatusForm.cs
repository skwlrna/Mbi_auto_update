using System.Text.Json;

namespace FishingAutomation;

internal sealed class ItemStatusForm : Form
{
    private static readonly string SnapshotDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MabiAuto", "item-status");
    private readonly MabinogiMobileCli _cli;
    private readonly Func<bool> _canQuery;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ComboBox _characters = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    private readonly TextBox _search = new() { PlaceholderText = "아이템 이름 검색", Width = 185 };
    private readonly CheckBox _materials = new() { Text = "영혼석·마력석", AutoSize = true };
    private readonly CheckBox _all = new() { Text = "전체 합산", AutoSize = true };
    private readonly Button _refresh = new() { Text = "새로고침", AutoSize = true };
    private readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
        AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect
    };

    private sealed record SavedCharacter(string Key, ItemStatusSnapshot Snapshot)
    {
        public override string ToString() => Snapshot.Character + (Snapshot.Stale ? " (24시간 경과)" : "");
    }

    private void ShowPlan()
    {
        var current = (_characters.SelectedItem as SavedCharacter)?.Snapshot;
        var saved = _characters.Items.Cast<SavedCharacter>().Select(x => x.Snapshot).Where(x => current?.SameGroup(x) == true).ToArray();
        using var dialog = new Form { Text = "장비 재료 계산 · " + (current?.Character ?? "재고 미조회"),
            ClientSize = new(940,510), StartPosition = FormStartPosition.CenterParent };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, Padding = new(6) };
        ComboBox Pick(string[] options)
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145 };
            box.Items.AddRange(options);
            box.SelectedIndex = 0;
            bar.Controls.Add(box);
            return box;
        }
        var tier = Pick(new[]{"서리","혹한"});
        var job = Pick(SeasonThreePlan.Classes);
        var armor = Pick(SeasonThreePlan.Armor);
        var part = Pick(SeasonThreePlan.Parts);
        var all = new CheckBox { Text = "전체 합산", Checked = _all.Checked, AutoSize = true };
        var shortage = new CheckBox { Text = "부족만", AutoSize = true };
        bar.Controls.AddRange(new Control[] { all, shortage });
        var combined = current == null ? null : current with { Items = ItemStatusSnapshot.Combined(saved, current) };
        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells };
        foreach (string title in new[]{"재료","필요","관측 합계","예상 부족","획득처"})
            grid.Columns.Add(title,title);
        foreach (var s in saved)
            grid.Columns.Add("char" + grid.Columns.Count, s.Character + s.CheckedAt.ToLocalTime().ToString(" MM/dd HH:mm"));
        var ready = new Label { Dock = DockStyle.Bottom, Height = 48 };
        void Render()
        {
            grid.Rows.Clear();
            var stock = (all.Checked ? combined : current)?.Items ?? Array.Empty<ItemStatusRow>();
            var possible = Enumerable.Range(1, SeasonThreePlan.Parts.Length - 1)
                .Where(i => SeasonThreePlan.Needs(tier.SelectedIndex == 1, job.SelectedIndex, armor.SelectedIndex, i)
                    .All(pair => stock.Any(row => row.Name == pair.Key && row.ObservedTotal >= pair.Value)))
                .Select(i => SeasonThreePlan.Parts[i]).ToArray();
            ready.Text = "부위별 재료 충족 (각각 1개 기준) · " + (possible.Length == 0 ? "확인된 부위 없음" : string.Join(", ", possible)) +
                (current?.StorageGroup == null ? "\n계정·서버 미확인 · 합산 제한, 캐릭터별 새로고침 필요" :
                 saved.Any(x => x.Stale) ? "\n24시간 경과한 저장값 포함 가능" : "");
            foreach (var (name, count) in SeasonThreePlan.Needs(tier.SelectedIndex == 1, job.SelectedIndex, armor.SelectedIndex, part.SelectedIndex))
            {
                ItemStatusRow? Find(ItemStatusSnapshot s) => s.Items.FirstOrDefault(x => x.Name.Replace(" ","") == name.Replace(" ",""));
                var source = all.Checked ? combined : current;
                long? total = source == null ? null : Find(source)?.ObservedTotal;
                if (shortage.Checked && (!total.HasValue || total.Value >= count)) continue;
                var cells = new List<object> { name, count, total?.ToString() ?? "—",
                    total.HasValue ? Math.Max(0L,count-total.Value).ToString() : "—", SeasonThreePlan.Source(name) };
                foreach (var s in saved)
                {
                    var row = Find(s);
                    cells.Add(row?.Bag == null && row?.CharacterStorage == null ? "—" :
                        ((row?.Bag ?? 0) + (row?.CharacterStorage ?? 0)).ToString());
                }
                grid.Rows.Add(cells.ToArray());
            }
        }
        all.CheckedChanged += (_, _) => Render();
        shortage.CheckedChanged += (_, _) => Render();
        foreach (var box in bar.Controls.OfType<ComboBox>()) box.SelectedIndexChanged += (_,_) => Render();
        dialog.Controls.Add(grid);
        dialog.Controls.Add(ready);
        dialog.Controls.Add(bar);
        dialog.Controls.Add(new Label { Dock = DockStyle.Bottom, Height = 48,
            Text = "전체 합산은 같은 계정·서버 캐릭터의 가방·개인 창고와 선택 캐릭터의 공용 창고 1회 포함\n— 미확인 · 일부 창고 미조회 시 부족량이 크게 표시될 수 있습니다." });
        Render();
        dialog.ShowDialog(this);
    }

    internal ItemStatusForm(MabinogiMobileCli cli, Func<bool> canQuery)
    {
        _cli = cli;
        _canQuery = canQuery;
        Text = "아이템 현황";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(1080, 540);
        MinimumSize = new(1040, 400);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new(12) };
        layout.RowStyles.Add(new(SizeType.Absolute, 42));
        layout.RowStyles.Add(new(SizeType.Absolute, 42));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var plan = new Button { Text = "장비 계산", AutoSize = true };
        plan.Click += (_, _) => ShowPlan();
        filters.Controls.AddRange(new Control[] { _characters, _search, _materials, _all, _refresh, plan });
        layout.Controls.Add(filters, 0, 0);
        layout.Controls.Add(_status, 0, 1);
        layout.Controls.Add(_grid, 0, 2);
        Controls.Add(layout);

        _grid.Columns.Add("name", "아이템");
        _grid.Columns[0].FillWeight = 185;
        _grid.Columns.Add("bag", "가방");
        _grid.Columns.Add("character", "캐릭터 보관함");
        _grid.Columns.Add("account", "공용 보관함");
        _grid.Columns.Add("total", "확인된 합계");
        _search.TextChanged += (_, _) => RenderRows();
        _all.CheckedChanged += (_, _) => RenderRows();
        _materials.CheckedChanged += (_, _) => RenderRows();
        _characters.SelectedIndexChanged += (_, _) => RenderRows();
        _refresh.Click += async (_, _) => await RefreshAsync();
        FormClosed += (_, _) => _lifetime.Cancel();
        LoadSnapshots();
        RenderRows();
    }

    private void LoadSnapshots(string? selectedKey = null)
    {
        var snapshots = new List<SavedCharacter>();
        if (Directory.Exists(SnapshotDirectory))
        {
            foreach (string file in Directory.EnumerateFiles(SnapshotDirectory, "*.json"))
            {
                try
                {
                    var snapshot = JsonSerializer.Deserialize<ItemStatusSnapshot>(File.ReadAllText(file));
                    if (snapshot is { Items: not null, Character.Length: > 0 } &&
                        snapshot.Items.All(x => x is { Name.Length: > 0 }))
                    {
                        foreach (var row in snapshot.Items) _ = row.ObservedTotal;
                        snapshots.Add(new(Path.GetFileNameWithoutExtension(file), snapshot));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or OverflowException) { }
            }
        }

        _characters.Items.Clear();
        foreach (var entry in snapshots.OrderByDescending(x => x.Snapshot.CheckedAt))
            _characters.Items.Add(entry);
        if (_characters.Items.Count > 0)
        {
            int index = _characters.Items.Cast<SavedCharacter>().ToList().FindIndex(x => x.Key == selectedKey);
            _characters.SelectedIndex = Math.Max(0, index);
        }
    }

    private async Task RefreshAsync()
    {
        if (!_canQuery())
        {
            RenderRows("자동 실행이 끝난 뒤 새로고침하세요.");
            return;
        }

        _refresh.Enabled = false;
        _characters.Enabled = false;
        _status.Text = "아이템 조회 중…";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        try
        {
            var before = CliAutomationGuards.ParseIdentity(await _cli.GetMyInfoAsync(token));
            string key = ItemStatusSnapshot.IdentityKey(before);
            if (!_canQuery()) throw new InvalidDataException("자동 실행이 시작됐습니다.");
            var result = await _cli.GetItemsAsync(token);
            if (!result.Success || result.Data is not JsonElement data)
                throw new InvalidDataException("아이템 조회에 실패했습니다.");
            var items = ItemStatusSnapshot.Parse(data);
            if (items.Length == 0)
                throw new InvalidDataException("빈 응답이라 이전 재고를 유지합니다. 다시 조회하세요.");
            if (!_canQuery()) throw new InvalidDataException("자동 실행이 시작됐습니다.");
            var after = CliAutomationGuards.ParseIdentity(await _cli.GetMyInfoAsync(token));
            if (key != ItemStatusSnapshot.IdentityKey(after) || before.ConflictsWith(after))
                throw new InvalidDataException("조회 중 캐릭터가 바뀌었습니다.");
            token.ThrowIfCancellationRequested();
            if (!_canQuery()) throw new InvalidDataException("자동 실행이 시작됐습니다.");

            string label = before.CharacterName ?? before.CharacterId!;
            if (before.RealmName is { } realm) label = $"{label} ({realm})";
            var snapshot = new ItemStatusSnapshot(label, DateTimeOffset.Now, items) { StorageGroup = ItemStatusSnapshot.GroupFor(before) };
            Directory.CreateDirectory(SnapshotDirectory);
            string destination = Path.Combine(SnapshotDirectory, key + ".json");
            string temporary = Path.Combine(SnapshotDirectory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(snapshot), token);
                token.ThrowIfCancellationRequested();
                File.Move(temporary, destination, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }

            LoadSnapshots(key);
            RenderRows();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (OperationCanceledException)
        {
            RenderRows("새로고침 시간 초과");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or OverflowException)
        {
            RenderRows(ex is InvalidDataException ? $"새로고침 실패 · {ex.Message}" : "새로고침 실패");
        }
        finally
        {
            if (!IsDisposed) _characters.Enabled = _refresh.Enabled = true;
        }
    }

    private void RenderRows(string? message = null)
    {
        if (IsDisposed) return;
        var snapshot = (_characters.SelectedItem as SavedCharacter)?.Snapshot;
        _status.Text = snapshot is null
            ? message ?? "저장된 조회 결과가 없습니다."
            : $"{(message is null ? "" : message + " · ")}마지막 확인 {snapshot.CheckedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss} · — 확인 안 됨";

        _grid.Rows.Clear();
        if (snapshot is null) return;
        string term = _search.Text.Trim();
        var rows = snapshot.Items;
        if (_all.Checked)
        {
            rows = ItemStatusSnapshot.Combined(_characters.Items.Cast<SavedCharacter>().Select(x => x.Snapshot), snapshot);
            _status.Text = (message == null ? "" : message + " · ") + "같은 계정·서버 합산 · 공용 창고는 선택 캐릭터 기준 1회 · — 미확인";
        }
        if (_all.Checked && snapshot.StorageGroup == null) _status.Text += " · 계정·서버 미확인으로 선택 캐릭터만 표시";
        if (snapshot.Stale || (_all.Checked && _characters.Items.Cast<SavedCharacter>().Any(s => snapshot.SameGroup(s.Snapshot) && s.Snapshot.Stale)))
            _status.Text += " · 24시간 경과";
        foreach (var row in rows)
        {
            if (!row.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)) continue;
            if (_materials.Checked && !row.Name.Contains("영혼석") && !row.Name.Contains("마력석")) continue;
            int index = _grid.Rows.Add(row.Name, row.Bag, row.CharacterStorage, row.AccountStorage, row.ObservedTotal);
            _grid.Rows[index].DefaultCellStyle.NullValue = "—";
            _grid.Rows[index].DefaultCellStyle.Format = "N0";
        }
    }
}
