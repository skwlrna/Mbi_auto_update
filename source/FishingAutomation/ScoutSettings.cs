using System.Text.Json;
using DungeonVisionBot;
namespace FishingAutomation;

internal sealed record ScoutArea(Rectangle Bounds, string Label);
internal sealed class ScoutSettings
{
    public bool Enabled { get; set; }
    public bool Preview { get; set; } = true;
    public int Threshold { get; set; } = 50;
    public ScoutArea?[] Areas { get; set; } = new ScoutArea?[4];
    private static string FileName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MabiAuto", "scout.json");
    internal bool Valid => Areas is {Length:4} && Areas.All(a => a != null &&
        a.Bounds.Width is >= 12 and <= 500 && a.Bounds.Height is >= 8 and <= 100) &&
        Threshold is >= 25 and <= 100 && Areas[0]!.Label.Length >= 3 && Areas[1]!.Label.Length >= 2 &&
        !Areas[2]!.Bounds.IntersectsWith(Areas[3]!.Bounds);
    internal static ScoutSettings Load()
    {
        try
        {
            var value = JsonSerializer.Deserialize<ScoutSettings>(File.ReadAllText(FileName));
            if (value?.Areas is {Length:4} && value.Threshold is >= 25 and <= 100 && (!value.Enabled || value.Valid)) return value;
        }
        catch (Exception) { }
        return new();
    }
    internal static Bitmap Grab(Rectangle r)
    {
        if (!SystemInformation.VirtualScreen.Contains(r)) throw new InvalidOperationException("화면 위치 변경");
        var bmp = new Bitmap(r.Width, r.Height);
        try
        {
            using var g = Graphics.FromImage(bmp);
            g.CopyFromScreen(r.Location, Point.Empty, r.Size, CopyPixelOperation.SourceCopy);
            return bmp;
        }
        catch { bmp.Dispose(); throw; }
    }
    internal static async Task<string> ReadAsync(OcrRecognizer ocr, Rectangle r, CancellationToken ct)
    {
        using var b = Grab(r);
        var lines = await ocr.ReadLinesAsync(b, new Rectangle(Point.Empty,b.Size),3,ct);
        return lines.Count == 1 ? string.Concat((lines[0].ReadText ?? "").Where(c => !char.IsWhiteSpace(c))) : "";
    }
    internal static void Configure(Form owner)
    {
        var config = Load();
        using var dialog = new Form { Text="모비스카우터 Lite · 어비스 1번방", ClientSize=new Size(600,385),
            StartPosition=FormStartPosition.CenterParent, MaximizeBox=false, MinimizeBox=false, FormBorderStyle=FormBorderStyle.FixedDialog };
        var enable = new CheckBox { Text="측정 사용", Checked=config.Enabled, Left=20,Top=14,Width=100 };
        var preview = new CheckBox { Text="기록만 (퇴장 안 함)", Checked=config.Preview, Left=135,Top=14,Width=170 };
        var threshold = new NumericUpDown { Minimum=25, Maximum=100, Value=config.Threshold, Left=480,Top=14,Width=90 };
        dialog.Controls.AddRange(new Control[]{enable,preview,threshold,new Label {Left=330,Top=18,Width=145,Text="내 기여도 기준 (%)"},
            new Label {Left=20,Top=51,Width=565,Height=62,Text="각 버튼을 누른 뒤 3초 안에 해당 화면을 띄우고 글자 한 줄만 드래그하세요.\n랜덤 전용 문구와 첫 보스 이름은 매 판 동일해야 합니다. 숫자는 %까지 포함하세요.\n화면 위치와 배율을 유지하세요. 설정은 다음 어비스 실행부터 적용됩니다."}});
        string[] titles = ["랜덤 매칭 전용 문구","1번방 보스 이름","내 기여도 (%)","보스 잔여 체력 (%)"];
        for(int i=0;i<4;i++)
        {
            int k=i;
            var button = new Button { Text=titles[i],Left=20,Top=116+i*43,Width=200,Height=35 };
            var label = new Label { Left=235,Top=124+i*43,Width=345,Text=config.Areas[k]?.Label ?? "미설정" };
            dialog.Controls.AddRange(new Control[]{button,label});
            button.Click += async (_,_) =>
            {
                dialog.WindowState = FormWindowState.Minimized;
                try
                {
                    await Task.Delay(3000);
                    Rectangle screen=SystemInformation.VirtualScreen;
                    using var snapshot=Grab(screen);
                    using var pick=new Form { FormBorderStyle=FormBorderStyle.None, StartPosition=FormStartPosition.Manual,
                        Bounds=screen, TopMost=true, BackgroundImage=snapshot, Cursor=Cursors.Cross, KeyPreview=true };
                    Point? from=null;
                    Rectangle box=Rectangle.Empty;
                    pick.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Escape)pick.DialogResult=DialogResult.Cancel;};
                    pick.MouseDown+=(_,e)=>from=e.Location;
                    pick.MouseMove+=(_,e)=>{
                        if(from is not Point p)return;
                        box=Rectangle.FromLTRB(Math.Min(p.X,e.X),Math.Min(p.Y,e.Y),Math.Max(p.X,e.X),Math.Max(p.Y,e.Y));
                        pick.Invalidate();
                    };
                    pick.Paint+=(_,e)=>e.Graphics.DrawRectangle(Pens.Lime,box);
                    pick.MouseUp+=(_,_)=>pick.DialogResult=DialogResult.OK;
                    if(pick.ShowDialog()!=DialogResult.OK)return;
                    if(box.Width is <12 or >500 || box.Height is <8 or >100)throw new Exception("글자 한 줄만 선택하세요.");
                    var lines=await new OcrRecognizer().ReadLinesAsync(snapshot,box,3,CancellationToken.None);
                    string value=lines.Count==1 ? string.Concat((lines[0].ReadText??"").Where(c=>!char.IsWhiteSpace(c))) : "";
                    if(k<2 ? value.Length < (k==0?3:2) : ScoutPolicy.Percent(value)==null)
                        throw new Exception("인식 실패 · 문구 한 줄 또는 숫자와 %를 선택하세요.");
                    box.Offset(screen.Location);
                    config.Areas[k]=new ScoutArea(box,value);
                    label.Text=value;
                    preview.Checked=true;
                }
                catch(Exception ex){ MessageBox.Show(ex.Message); }
                finally { if(!dialog.IsDisposed) dialog.WindowState=FormWindowState.Normal; }
            };
        }
        var save=new Button {Text="저장",Left=460,Top=334,Width=110,Height=35};
        dialog.Controls.Add(new Label{Left=20,Top=294,Width=560,Height=38,Text="30초 후 1초마다 측정 시도 · 10초 유지 · 체력 50% 이하 또는 빠른 처치 시 유지\n등록한 문구가 고정 파티에도 보이면 자동 퇴장을 사용하지 마세요."});
        var replay = new Button { Text="방별 전투 기록 대조 (JSONL)", Left=20, Top=334, Width=250, Height=35 };
        dialog.Controls.Add(replay);
        replay.Click += (_,_) =>
        {
            using var file = new OpenFileDialog { Filter="전투 기록|*.jsonl", Title="방별 누적 피해량 기록 열기" };
            if (file.ShowDialog(dialog) != DialogResult.OK) return;
            try
            {
                if (new FileInfo(file.FileName).Length > 4000000) throw new InvalidDataException("4MB 이하만 지원합니다.");
                var combat = new ScoutCombat((int)threshold.Value);
                var rows = new List<string>();
                foreach (string line in File.ReadLines(file.FileName))
                {
                    var frame = JsonSerializer.Deserialize<ScoutFrame>(line) ?? throw new InvalidDataException();
                    combat.Observe(frame);
                    rows.Add($"{frame.Room}방  {frame.Ms/1000.0:F1}초   내 지분 {combat.Share:F2}%   체력 {frame.Hp}%   {combat.Status}");
                }
                using var report = new Form { Text="피해량 대조 · 기록 전용", ClientSize=new Size(660,450) };
                report.Controls.Add(new TextBox { Multiline=true, ReadOnly=true, Dock=DockStyle.Fill, ScrollBars=ScrollBars.Both, WordWrap=false, Lines=rows.ToArray() });
                report.ShowDialog(dialog);
            }
            catch (Exception ex) { MessageBox.Show(dialog, ex.Message); }
        };
        dialog.Controls.Add(save);
        save.Click+=(_,_)=>{
            config.Enabled=enable.Checked; config.Preview=preview.Checked; config.Threshold=(int)threshold.Value;
            if(config.Enabled && !config.Valid){MessageBox.Show(dialog,"네 영역을 지정하고 기여도와 체력이 겹치지 않는지 확인하세요.");return;}
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
                File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(config));
                File.Move(FileName+".tmp",FileName,true);
                dialog.Close();
            } catch(Exception ex){MessageBox.Show(dialog,ex.Message);}
        };
        dialog.ShowDialog(owner);
    }
}
