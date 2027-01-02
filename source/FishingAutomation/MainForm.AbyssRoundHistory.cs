namespace FishingAutomation;

public sealed partial class MainForm
{
    private void ShowAbyssRoundHistory() => ShowWorkHistoryDialog("어비스 판별 기록", AbyssRoundHistory.Latest(50));

    private void ShowWorkHistoryDialog(string title, string[] rounds)
    {
        using var dialog = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            Size = new Size(760, 490),
            MinimizeBox = false
        };
        dialog.Controls.Add(new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Text = rounds.Length == 0 ? "기록이 없습니다." : string.Join("\r\n\r\n", rounds)
        });
        if (title == "어비스 판별 기록")
        {
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
            var seconds = new NumericUpDown { Minimum = 180, Maximum = 1200, Increment = 30, Value = RestProbe.LimitSeconds };
            var save = new Button { Text = "저장", AutoSize = true };
            save.Click += (_, _) =>
            {
                try { RestProbe.SaveLimit((int)seconds.Value); save.Text = "저장됨"; }
                catch (Exception ex) { MessageBox.Show(dialog, ex.Message); }
            };
            seconds.ValueChanged += (_, _) => save.Text = "저장";
            bar.Controls.AddRange(new Control[] { new Label { Text = "어비스 제한시간(초) · 다음 실행부터", AutoSize = true, Padding = new Padding(0,5,0,0) }, seconds, save });
            var scout = new Button { Text = "모비스카우터 설정", AutoSize = true };
            scout.Click += (_, _) => ScoutSettings.Configure(dialog);
            bar.Controls.Add(scout);
            var live = new Button { Text = "실시간 피해량", AutoSize = true };
            live.Click += (_, _) => { using var meter = new ScoutLive(); meter.ShowDialog(dialog); };
            bar.Controls.Add(live);
            dialog.Controls.Add(bar);
        }
        dialog.ShowDialog(this);
    }
}
