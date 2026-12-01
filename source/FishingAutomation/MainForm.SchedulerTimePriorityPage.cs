using System.Globalization;
using System.Text.Json;

namespace FishingAutomation;

public sealed partial class MainForm
{
    private sealed partial class SchedulerPage
    {
        private static readonly string PriorityFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MabiAuto", "scheduler-time-priority.json");

        private readonly Label _priorityStatus = new();
        private readonly Label _priorityFeedback = new();
        private readonly CheckBox _priorityEnabled = new() { Text = "제작·가공 시간대 우선 실행", AutoSize = true };
        private readonly DataGridView _priorityRows = new();
        private readonly Button _addPriority = new() { Text = "+ 시간대 추가", AutoSize = true };
        private readonly Button _removePriority = new() { Text = "선택 행 삭제", AutoSize = true };
        private readonly Button _savePriority = new() { Text = "변경사항 저장", AutoSize = true };

        internal ProductionTimePriority SavedTimePriority { get; private set; } = ProductionTimePriority.Default;

        private TabPage MakeTimePriority()
        {
            var tab = Tab("시간대");
            var layout = Vertical(6);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));

            _priorityStatus.Dock = DockStyle.Fill;
            _priorityStatus.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(_priorityStatus, 0, 0);
            layout.Controls.Add(_priorityEnabled, 0, 1);
            layout.Controls.Add(Txt(
                "한국 시간 기준으로 매일 반복됩니다. 현재 배치가 끝나면 전환합니다.\n" +
                "우선 작업이 비어 있으면 다른 작업을 진행합니다.", Muted, 15), 0, 2);

            _priorityRows.Dock = DockStyle.Fill;
            _priorityRows.AllowUserToAddRows = false;
            _priorityRows.AllowUserToDeleteRows = false;
            _priorityRows.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _priorityRows.RowHeadersVisible = false;
            _priorityRows.RowTemplate.Height = 33;
            _priorityRows.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _priorityRows.MultiSelect = false;
            _priorityRows.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "시작 시간 (HH:mm)",
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            var work = new DataGridViewComboBoxColumn
            {
                HeaderText = "우선 작업",
                FlatStyle = FlatStyle.Flat,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            work.Items.AddRange("제작", "가공");
            _priorityRows.Columns.Add(work);
            layout.Controls.Add(_priorityRows, 0, 3);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            actions.Controls.AddRange([_addPriority, _removePriority, _savePriority]);
            layout.Controls.Add(actions, 0, 4);
            _priorityFeedback.Dock = DockStyle.Fill;
            layout.Controls.Add(_priorityFeedback, 0, 5);

            _addPriority.Click += (_, _) => _priorityRows.Rows.Add("", "제작");
            _removePriority.Click += (_, _) =>
            {
                if (_priorityRows.SelectedRows.Count > 0)
                    _priorityRows.Rows.Remove(_priorityRows.SelectedRows[0]);
            };
            _savePriority.Click += (_, _) => SaveTimePriority();
            try
            {
                if (File.Exists(PriorityFile))
                {
                    var saved = JsonSerializer.Deserialize<ProductionTimePriority>(
                        File.ReadAllText(PriorityFile)) ?? throw new InvalidDataException("시간대 설정이 비어 있습니다.");
                    saved.Validate();
                    SavedTimePriority = saved;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {
                _priorityFeedback.Text = "저장된 시간대를 읽지 못했습니다. 설정을 확인해 주세요.";
            }

            _priorityEnabled.Checked = SavedTimePriority.Enabled;
            foreach (var period in SavedTimePriority.Periods)
                _priorityRows.Rows.Add(period.Start.ToString("HH:mm", CultureInfo.InvariantCulture),
                    period.Work == ProductionPriority.Crafting ? "제작" : "가공");

            tab.Controls.Add(layout);
            return tab;
        }

        private void SaveTimePriority()
        {
            if (_owner._schedulerRunning) return;
            try
            {
                _priorityRows.EndEdit();
                var periods = new List<ProductionPriorityPeriod>();
                foreach (DataGridViewRow row in _priorityRows.Rows)
                {
                    string? value = row.Cells[0].Value?.ToString();
                    if (!TimeOnly.TryParseExact(value?.Trim(), "HH:mm",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                        throw new InvalidDataException("시작 시간은 00:00부터 23:59까지 HH:mm으로 입력하세요.");
                    periods.Add(new(time, row.Cells[1].Value?.ToString() == "가공"
                        ? ProductionPriority.Altering : ProductionPriority.Crafting));
                }
                var settings = new ProductionTimePriority(_priorityEnabled.Checked, periods.ToArray());
                settings.Validate();
                Directory.CreateDirectory(Path.GetDirectoryName(PriorityFile)!);
                string temporary = PriorityFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
                    File.Move(temporary, PriorityFile, overwrite: true);
                }
                finally { File.Delete(temporary); }
                SavedTimePriority = settings;
                _priorityFeedback.Text = "시간대 설정을 저장했습니다.";
                RefreshSnapshot();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                _priorityFeedback.Text = "저장 실패 · " + ex.Message;
            }
        }

        private void RefreshTimePriority(bool running)
        {
            _priorityEnabled.Enabled = _priorityRows.Enabled = _addPriority.Enabled =
                _removePriority.Enabled = _savePriority.Enabled = !running;
            if (!SavedTimePriority.Enabled)
            {
                _priorityStatus.Text = "시간대 우선 실행 꺼짐";
                return;
            }
            string preferred = SavedTimePriority.Current == ProductionPriority.Crafting ? "제작" : "가공";
            string? active = running ? _owner._activeMode : null;
            bool nextIsCraft = active == "가공" && preferred == "제작" && _owner._timePriorityCraftPending;
            bool nextIsAlter = active == "제작" && preferred == "가공" && _owner._timePriorityAlterPending;
            string activity = nextIsCraft || nextIsAlter
                ? $"이번 배치가 끝나면 {preferred}으로 전환"
                : _owner._productionProgressSummary;
            _priorityStatus.Text = active is "제작" or "가공"
                ? $"현재 {preferred} 우선 · {active} 실행 중\n{activity}"
                : $"현재 {preferred} 우선 · {(_owner._schedulerRunning ? "작업 확인 중" : "대기 중")}";
        }
    }
}
