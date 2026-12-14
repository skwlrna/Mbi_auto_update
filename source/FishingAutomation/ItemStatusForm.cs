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
        public override string ToString() => Snapshot.Character;
    }

    internal ItemStatusForm(MabinogiMobileCli cli, Func<bool> canQuery)
    {
        _cli = cli;
        _canQuery = canQuery;
        Text = "아이템 현황";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(840, 540);
        MinimumSize = new(740, 400);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new(12) };
        layout.RowStyles.Add(new(SizeType.Absolute, 42));
        layout.RowStyles.Add(new(SizeType.Absolute, 42));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        filters.Controls.AddRange(new Control[] { _characters, _search, _materials, _refresh });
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
            if (!_canQuery()) throw new InvalidDataException("자동 실행이 시작됐습니다.");
            var after = CliAutomationGuards.ParseIdentity(await _cli.GetMyInfoAsync(token));
            if (key != ItemStatusSnapshot.IdentityKey(after) || before.ConflictsWith(after))
                throw new InvalidDataException("조회 중 캐릭터가 바뀌었습니다.");
            token.ThrowIfCancellationRequested();

            string label = before.CharacterName ?? before.CharacterId!;
            if (before.RealmName is { } realm) label = $"{label} ({realm})";
            var snapshot = new ItemStatusSnapshot(label, DateTimeOffset.Now, items);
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
            if (!IsDisposed) _refresh.Enabled = true;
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
        foreach (var row in snapshot.Items)
        {
            if (!row.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)) continue;
            if (_materials.Checked && !row.Name.Contains("영혼석") && !row.Name.Contains("마력석")) continue;
            int index = _grid.Rows.Add(row.Name, row.Bag, row.CharacterStorage, row.AccountStorage, row.ObservedTotal);
            _grid.Rows[index].DefaultCellStyle.NullValue = "—";
            _grid.Rows[index].DefaultCellStyle.Format = "N0";
        }
    }
}
