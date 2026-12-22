using System.Drawing;
using System.Diagnostics;
namespace FishingAutomation
{
 internal static class LootStats
 {
  public const string HallucinationStone="h",DevouringStone="d",AbyssStone="a",RuneEngraving10="r",RuneEngraving10Plus="r+",RuneBinding10="b",RuneBinding10Plus="b+",MorCorsairCoat="c",MorCorsairGloves="g",MorCorsairBoots="boot",MorCorsairTricorne="hat";
  public static string GetDisplayName(string s)=>s;
  public static void RecordRound(IEnumerable<string> s){}
  public static Dictionary<string,int> Recorded = new();
  public static void RecordAmounts(IReadOnlyDictionary<string,int> amounts)
  { foreach(var x in amounts) Recorded[x.Key]=Recorded.GetValueOrDefault(x.Key)+x.Value; }
 }
}
namespace DungeonVisionBot
{
 internal record struct DetectionResult(bool Found,Rectangle Bounds,double Score,string? ReadText)
 {public Point Center=>new(Bounds.X+Bounds.Width/2,Bounds.Y+Bounds.Height/2);public static DetectionResult NotFound=>new(false,Rectangle.Empty,0,null);}
 class OcrRecognizer
 {
  public static bool Recruiting;
  public static bool ClearTitle, ClearTouch, OutsideClear, ForceRetryOcrMiss;
  public static IReadOnlyList<DetectionResult> Lines=Array.Empty<DetectionResult>();
  public Task<DetectionResult> FindCompactLabelAsync(Bitmap b,Rectangle r,string t,CancellationToken ct)
  {
   // Isolated harness: a real solid green middle result button exposes the
   // exact '다시 하기' text; recruitment OCR exists only on recruitment frames.
   if ((t=="던전 클리어" && ClearTitle) || (t=="화면을 터치해 주세요" && ClearTouch))
    return Task.FromResult(new DetectionResult(true,OutsideClear ? new Rectangle(0,0,20,20) : r,1,t));
   bool retry = t=="다시 하기" && !ForceRetryOcrMiss && b.GetPixel(Math.Min(400,b.Width-1),Math.Min(930,b.Height-1)).G>=200;
   bool recruiting = Recruiting && t=="우연한 만남";
   return Task.FromResult(retry || recruiting ? new DetectionResult(true,r,1,t) : DetectionResult.NotFound);
  }
  public Task<IReadOnlyList<DetectionResult>> ReadLinesAsync(Bitmap b,Rectangle r,int scale,CancellationToken ct)=>Task.FromResult<IReadOnlyList<DetectionResult>>(Recruiting ? new[]{new DetectionResult(true,r,1,"모든 플레이어가 모이면 자동 입장합니다.")} : Lines);
 }
 class Detector {public bool Hallucination; public Dictionary<string,DetectionResult> Hits=new(); public Task<DetectionResult> DetectAsync(string id,Bitmap b,CancellationToken ct)=>Task.FromResult(Hits.TryGetValue(id,out var hit) ? hit : Hallucination && id=="abyss_loot_hallucination_stone" ? new DetectionResult(true,new(100,300,40,40),.95,null) : DetectionResult.NotFound);}
 class Settings {public int PollIntervalMs=1,ClickSettleMs=1;}
 class Step {public string Target="abyss_touch_screen";}
 class Definition {public List<Step> Steps=new(){new()};}
 class Input {public int Clicks;public long At;public void ClickClientPoint(nint h,Point p){Clicks++;At=Stopwatch.GetTimestamp();}}
 static class NativeMethods {public static void SetForegroundWindow(nint h){}}
 static class WindowTools { public static Rectangle GetClientScreenRect(nint hwnd)=>new(0,0,800,1000); }
 class RestartCycleException:Exception{}
 internal sealed partial class ScenarioEngine
 {
  readonly string _baseDir="abyss";readonly Settings _settings=new();readonly Definition _scenario=new();readonly Detector _detector=new();readonly Input _input=new();nint _hwnd;
  enum AbyssFlowState {TouchClicked,ResultConfirmed,ClearConfirmed,RetryClicked,Reentering,Recruiting,CombatClearWait}
  AbyssFlowState flow;
  long? _abyssCombatStartedAt;
  bool mockActiveCombat;
  private static readonly Rectangle AbyssFinishedTimeRoi = new(320,222,270,80);
  private static readonly Rectangle AbyssFinishedLootRoi = new(295,450,265,100);
  private sealed class AbyssResumeVerifiedCombatException:Exception{}
  Task<bool> HasAbyssActiveCombatHudAsync(Bitmap frame,CancellationToken ct)=>Task.FromResult(mockActiveCombat);
  void AbyssRestoreVerifiedCombatFromPrematureResult(string reason)
  {
   if(flow!=AbyssFlowState.ResultConfirmed||!_abyssCombatStartedAt.HasValue)
    throw new InvalidOperationException("mock combat reversal requires result and timer");
   flow=AbyssFlowState.CombatClearWait;
  }
  void AbyssTransitionTo(AbyssFlowState s,string r){flow=s;}void AbyssRequireState(AbyssFlowState s,string r){}
  // The production V3.3.19 rescue uses methods supplied by other partial
  // files. This isolated retry harness needs equivalent stubs to compile.
  AbyssFlowState GetAbyssFlowState()=>flow;
  void AbyssRestoreVerifiedClearTouchFromPrematureResult(string reason)
  {
   if(flow!=AbyssFlowState.ResultConfirmed)throw new InvalidOperationException("unexpected mock flow");
   flow=AbyssFlowState.ClearConfirmed;
  }
  Task AdvanceAbyssClearScreenAsync(DetectionResult touch,CancellationToken ct)
  {
   if(flow!=AbyssFlowState.ClearConfirmed)throw new InvalidOperationException("mock touch flow");
   flow=AbyssFlowState.ResultConfirmed;
   return Task.CompletedTask;
  }
  void DiagnosticObserveDetection(string s,DetectionResult r){}void DiagnosticObserveClick(string s,Point p){}void DiagnosticPersistFailure(string s){}string DiagnosticSummary()=>"test";string AbyssFlowStateText()=>"test";
  // The production competition modal handler lives in a different partial
  // file. This isolated retry harness only models its absent-screen result.
  bool _retryCompetitionConfirmationClicked;
  Task<bool> TryAcknowledgeRetryCompetitionMissionCompleteAsync(
      Bitmap frame, CancellationToken ct) => Task.FromResult(false);
  public event Action<string>? Log;
  int captures;bool disappear;long detectedAt;
  Stopwatch? recruitmentClock;
  bool loading;
  Task<nint> ResolveRequiredGameWindowAsync(CancellationToken ct)=>Task.FromResult((nint)1);
  Task<bool> DetectAbyssOutsideWorkflowAsync(Bitmap b,CancellationToken ct)=>throw new Exception("retry transition must not query outside HUD");
  Task<bool> HasAbyssCombatEvidenceAsync(Bitmap b,CancellationToken ct)=>Task.FromResult(!loading || recruitmentClock!.Elapsed >= TimeSpan.FromSeconds(31));
  Task<bool> ConfirmHallucinationLootAsync(Bitmap a,Bitmap b,Dictionary<string,DetectionResult> x,Dictionary<string,DetectionResult> y,CancellationToken ct)=>Task.FromResult(false);
  Task<Bitmap> CaptureGameWindowAsync(CancellationToken ct)
  {
   ct.ThrowIfCancellationRequested();captures++;
   if(recruitmentClock != null) OcrRecognizer.Recruiting = !loading && recruitmentClock.Elapsed < TimeSpan.FromSeconds(31);
   if(captures==2)detectedAt=Stopwatch.GetTimestamp();
   var b=new Bitmap(800,1000);using var g=Graphics.FromImage(b);g.Clear(Color.Black);
   if(recruitmentClock==null&&_input.Clicks==0&&(!disappear||captures<=2))
   {
    g.FillRectangle(Brushes.Goldenrod,350,105,100,100);
    g.FillRectangle(Brushes.Lime,180,922,140,56);
    g.FillRectangle(Brushes.Lime,330,922,140,56);
    g.FillRectangle(Brushes.Lime,480,922,140,56);
   }
   return Task.FromResult(b);
  }
  static void Check(bool v,string s){if(!v)throw new Exception(s);Console.WriteLine("PASS "+s);}
  static async Task Main(string[] args)
  {
   using(var menu=new Bitmap(800,1000))
   {
    // Quantized, vertically shifted color measurements from the two list captures.
    byte[][] palette={
      new byte[]{48,64,88,40,72,112,48,80,120,88,128,144,64,48,56,24,64,112,56,96,128,32,56,120,64,96,136,120,120,128,72,64,80,32,80,136,48,56,88,48,96,144,88,112,128,176,152,160,56,72,104,24,80,160},
      new byte[]{64,32,40,48,16,24,56,24,24,160,88,88,40,16,24,64,8,8,72,24,32,40,16,16,104,24,24,152,104,104,48,8,8,80,24,24,80,24,24,56,8,16,104,24,16,72,56,64,64,16,24,104,48,40},
      new byte[]{80,72,88,80,80,104,96,88,104,160,168,184,144,160,184,32,40,72,104,104,120,56,48,72,88,88,112,168,168,200,40,56,80,152,176,208,96,88,112,64,64,88,88,88,112,160,168,192,40,56,80,96,120,152},
      new byte[]{80,104,64,72,104,64,16,24,32,56,40,48,56,48,40,0,0,0,112,136,72,88,80,80,88,120,64,48,16,16,8,8,8,24,40,8,32,40,40,40,56,40,32,32,24,40,0,0,56,64,32,8,8,0},
      new byte[]{32,32,40,40,40,56,40,40,64,40,40,64,8,8,24,0,0,8,32,32,48,40,40,56,64,72,88,136,128,128,72,72,120,144,120,168,40,48,72,48,48,64,72,80,96,112,112,112,64,56,96,120,96,176},
      new byte[]{48,56,80,32,72,88,40,48,56,120,112,128,56,72,64,64,88,104,32,64,80,16,40,56,64,72,80,104,120,136,64,40,48,56,88,104,32,64,80,16,24,32,40,32,40,72,72,96,136,136,88,72,80,88},
    };
    string[] ids75={"abyss_dungeon_undersea_temple","abyss_dungeon_phantom_anchor","abyss_dungeon_crimson_cradle","abyss_dungeon_hallucination_anchorage","abyss_dungeon_madness_cave","abyss_dungeon_scattered_waterway"};
    void PaintPage(int[] centers)
    {
     using var draw=Graphics.FromImage(menu);
     draw.Clear(Color.Black);
     draw.FillRectangle(Brushes.SlateBlue,355,405,96,22);
     for(int n=0;n<6;n++)
     {
      int y=centers[n]; if(y==0)continue;
      draw.FillRectangle(Brushes.White,196,y-22,78,12);
      int t=0;
      for(int dy=-29;dy<=29;dy+=29)
      for(int x=370;x<=590;x+=44)
      {
       using var paint=new SolidBrush(Color.FromArgb(palette[n][t++],palette[n][t++],palette[n][t++]));
       draw.FillRectangle(paint,x-15,y+dy-12,30,24);
      }
     }
    }
    for(int page=1;page<=2;page++)
    {
     int[] centers=page==1?new[]{564,671,778,930,0,0}:new[]{0,0,564,716,823,930};
     PaintPage(centers);
     for(int n=0;n<6;n++)
     {
      int located=AbyssSeasonList.Locate(menu,ids75[n],out var pos);
      Check(located==page && pos==(centers[n]==0?Point.Empty:new Point(400,centers[n])),
          $"Abyss card {ids75[n]} page {page}");
     }
    }
    Check(!AbyssSeasonList.NeedsMove(1,true,0,false) &&
        AbyssSeasonList.NeedsMove(2,true,0,false) &&
        !AbyssSeasonList.NeedsMove(2,true,1,false) &&
        !AbyssSeasonList.NeedsMove(0,true,1,false),"Abyss temple: no top drag or repeated drag");
    PaintPage(new[]{564,0,0,0,0,0});
    Check(AbyssSeasonList.Locate(menu,ids75[0],out var ignored)==0 && ignored.IsEmpty,
        "Abyss isolated artwork cannot authorize input");
   }
   using(var popup74=new Bitmap(800,1000))
   using(var paint74=Graphics.FromImage(popup74))
   using(var panel74=new SolidBrush(Color.FromArgb(34,39,51)))
   using(var button74=new SolidBrush(Color.FromArgb(12,179,118)))
   using(var empty74=new SolidBrush(Color.FromArgb(47,56,70)))
   {
    paint74.Clear(Color.Black);
    paint74.FillRectangle(button74,404,887,192,56);
    paint74.FillRectangle(Brushes.White,470,908,58,14);
    Check(!DungeonEntryPrompt.Visible(popup74),"V3374 entry button alone cannot trigger prompt");
    paint74.FillRectangle(panel74,180,679,440,205);
    paint74.FillRectangle(Brushes.White,300,712,200,16);
    paint74.FillRectangle(Brushes.Gray,304,758,180,22);
    paint74.FillRectangle(Brushes.White,280,906,38,15);
    Check(!DungeonEntryPrompt.Visible(popup74),"V3374 missing weekly caption rejected");
    paint74.FillRectangle(Brushes.Gray,336,848,150,10);
    paint74.FillRectangle(empty74,305,842,20,20);
    Check(DungeonEntryPrompt.Visible(popup74) && DungeonEntryPrompt.ClearlyEmpty(popup74),"V3374 empty weekly option");
    paint74.FillRectangle(Brushes.Gray,311,851,8,4);
    Check(!DungeonEntryPrompt.ClearlyEmpty(popup74),"V3374 dim check preserved");
    paint74.FillRectangle(button74,305,842,20,20);
    Check(!DungeonEntryPrompt.ClearlyEmpty(popup74),"V3374 active check preserved");
   }
   using(var frame=new Bitmap(800,1000))
   {
    var reader=new ScenarioEngine();
    OcrRecognizer.ClearTouch=true;
    var pair=await reader.ReadAbyssClearEvidenceAsync(frame,default);
    Check(pair.Touch.Found && !pair.Title.Found,"touch prompt accepted without animated title");
    Check(!AbyssClearEvidencePolicy.Confirmed(AbyssClearEvidencePolicy.Next(0,false,true)),"one prompt frame never clicks");
    Check(AbyssClearEvidencePolicy.Confirmed(AbyssClearEvidencePolicy.Next(1,false,true)),"two prompt frames without title confirm clear");
    Check(AbyssClearEvidencePolicy.Next(1,true,false)==0,"missing prompt resets counter");
    OcrRecognizer.OutsideClear=true;
    pair=await reader.ReadAbyssClearEvidenceAsync(frame,default);
    Check(!pair.Touch.Found,"out of bounds prompt rejected");
    OcrRecognizer.OutsideClear=false;OcrRecognizer.ClearTouch=false;
    var strongTitle=new DetectionResult(true,new Rectangle(240,190,210,70),.94,"clear");
    reader._detector.Hits["abyss_dungeon_clear_visual"]=strongTitle;
    pair=await reader.ReadAbyssClearEvidenceAsync(frame,default);
    Check(pair.Title.Found && !pair.Touch.Found,"high-confidence title fallback despite missing OCR");
    Check(!AbyssClearEvidencePolicy.Confirmed(AbyssClearEvidencePolicy.Next(0,false,pair.Title.Found)),"one title frame cannot click");
    Check(AbyssClearEvidencePolicy.SameTitle(strongTitle,new DetectionResult(true,new Rectangle(244,192,210,70),.91,"clear")),"two stationary title frames agree");
    Check(!AbyssClearEvidencePolicy.SameTitle(strongTitle,new DetectionResult(true,new Rectangle(410,400,210,70),.91,"clear")),"moved title is not stable");
    Check(AbyssClearEvidencePolicy.TitleTouchPoint(frame.Size).Found,"bounded portrait safe click");
    reader._detector.Hits["abyss_dungeon_clear_visual"]=new DetectionResult(true,new Rectangle(240,190,210,70),.65,"weak");
    pair=await reader.ReadAbyssClearEvidenceAsync(frame,default);
    Check(!pair.Title.Found,"weak title cannot click");
    reader._detector.Hits.Clear();
    using(var g=Graphics.FromImage(frame))
    {
     g.Clear(Color.Black);g.FillRectangle(Brushes.Goldenrod,350,105,100,100);
     g.FillRectangle(Brushes.Lime,180,922,140,56);
     g.FillRectangle(Brushes.Lime,330,922,140,56);
     g.FillRectangle(Brushes.Lime,480,922,140,56);
    }
    reader.mockActiveCombat=true;OcrRecognizer.ForceRetryOcrMiss=true;
    Check((await reader.DetectAbyssResultRetryAsync(frame,default)).Found,"reward proof independent of false combat flag and missing OCR");
    reader._detector.Hits["abyss_exit_confirm_title"]=new(true,new(100,100,100,100),1,null);
    Check(!(await reader.DetectAbyssResultRetryAsync(frame,default)).Found,"exit modal blocks underlying reward click");
    reader._detector.Hits.Clear();
    using(var g=Graphics.FromImage(frame))g.FillRectangle(Brushes.Black,350,105,100,100);
    Check(!(await reader.DetectAbyssResultRetryAsync(frame,default)).Found,"buttons alone do not establish rewards");
    OcrRecognizer.ForceRetryOcrMiss=false;
   }
   using (var shiftedAbyssResult = new Bitmap(800, 1000))
   {
    using var g = Graphics.FromImage(shiftedAbyssResult);
    g.Clear(Color.FromArgb(42, 76, 57));
    g.FillRectangle(Brushes.Goldenrod, 350, 105, 100, 100);
    g.FillRectangle(Brushes.Lime, 180, 921, 140, 57);
    g.FillRectangle(Brushes.Lime, 330, 921, 148, 57);
    g.FillRectangle(Brushes.Lime, 487, 921, 133, 57);
    Check(AbyssRewardVisualPolicy.TryDetect(shiftedAbyssResult, out var retry, out _)
     && retry.Contains(400, 950), "Abyss accepts a green-tinted right gap shifted seven reference pixels");
    g.FillRectangle(Brushes.Lime, 478, 921, 9, 57);
    Check(!AbyssRewardVisualPolicy.TryDetect(shiftedAbyssResult, out _, out _),
     "Abyss rejects merged buttons within the gap search range");
   }
   using (var dungeonResult = new Bitmap(800, 1000))
   {
    using var greenBackground = new SolidBrush(Color.FromArgb(42, 76, 57));
    using var greenButton = new SolidBrush(Color.FromArgb(10, 179, 112));
    using var g = Graphics.FromImage(dungeonResult);
    g.Clear(greenBackground.Color);
    g.FillRectangle(Brushes.Goldenrod, 350, 105, 100, 100);
    g.FillRectangle(greenButton, 180, 921, 140, 57);
    g.FillRectangle(greenButton, 330, 921, 140, 57);
    g.FillRectangle(greenButton, 480, 921, 140, 57);
    Check(AbyssRewardVisualPolicy.TryDetect(dungeonResult, out _, out _),
     "Abyss accepts separated buttons on green background");
    Check(AbyssRewardVisualPolicy.TryDetectDungeon(dungeonResult, out var dungeonRetry, out _)
     && dungeonRetry.Contains(400, 950), "dungeon retry accepts separated buttons on green background");
    g.FillRectangle(greenBackground, 350, 105, 100, 100);
    Check(!AbyssRewardVisualPolicy.TryDetectDungeon(dungeonResult, out _, out _),
     "dungeon rejects a missing chest without a confirmed restart notice");
    g.FillRectangle(greenButton, 233, 142, 334, 38);
    dungeonResult.SetPixel(400, 58, Color.White);
    foreach (int x in new[] { 265, 283, 311, 355, 377, 413, 452, 494, 531 })
     dungeonResult.SetPixel(x, 82, Color.White);
    foreach (int x in new[] { 324, 347, 381, 396, 411, 427, 454, 467 })
     dungeonResult.SetPixel(x, 110, Color.White);
    var notice = AbyssRewardVisualPolicy.DungeonRestartNoticeBounds(dungeonResult);
    Check(notice.Contains(400, 160) && !notice.Contains(400, 950),
     "restart notice covers the exit action and leaves the retry action outside");
    Check(AbyssRewardVisualPolicy.TryDetectDungeon(dungeonResult, out var coveredRetry, out _)
     && coveredRetry.Contains(400, 950), "dungeon accepts the proved button row under the restart notice");
    Check(!AbyssRewardVisualPolicy.TryDetect(dungeonResult, out _, out _),
     "Abyss still requires chest evidence");
    g.FillRectangle(greenButton, 320, 921, 10, 57);
    Check(!AbyssRewardVisualPolicy.TryDetectDungeon(dungeonResult, out _, out _),
     "merged dungeon buttons fail contrast");
    g.FillRectangle(greenBackground, 180, 921, 150, 57);
    g.FillRectangle(greenBackground, 470, 921, 150, 57);
    Check(!AbyssRewardVisualPolicy.TryDetectDungeon(dungeonResult, out _, out _),
     "single dungeon button fails reward proof");
   }
   // Synthetic geometry from the 2026-12-19 actual-screen incident.
   using (var wide = new Bitmap(800, 1000))
   {
    using var g = Graphics.FromImage(wide);
    using var bg = new SolidBrush(Color.FromArgb(20, 21, 35));
    using var green = new SolidBrush(Color.FromArgb(10, 179, 112));
    g.Clear(bg.Color);
    g.FillRectangle(Brushes.Goldenrod, 350, 105, 100, 100);
    g.FillRectangle(green, 181, 922, 138, 56);
    g.FillRectangle(green, 331, 922, 288, 56);
    g.FillRectangle(Brushes.White, 230, 944, 40, 7);
    g.FillRectangle(Brushes.White, 440, 944, 70, 7);
    Check(AbyssRewardVisualPolicy.TryDetectDungeon(wide, out var area, out var proof)
     && area.Contains(475, 950) && area.Contains(399, 950) && area.Contains(545, 950)
     && !area.Contains(250, 950) && !area.Contains(324, 950)
     && proof.Contains("layout=two-button-wide-retry"), "wide retry accepted, exit and gap excluded");
    Check(!AbyssRewardVisualPolicy.TryDetect(wide, out _, out _), "Abyss retains three-button result policy");
    g.FillRectangle(green, 430, 938, 88, 25);
    Check(!AbyssRewardVisualPolicy.TryDetectDungeon(wide, out _, out _), "wide green region without retry label rejected");
    g.FillRectangle(Brushes.White, 440, 944, 70, 7);
    g.FillRectangle(Brushes.White, 370, 944, 45, 7);
    Check(!AbyssRewardVisualPolicy.TryDetectDungeon(wide, out _, out _), "merged old controls with old label rejected");
    g.FillRectangle(green, 350, 938, 70, 25);
    g.FillRectangle(bg, 350, 105, 100, 100);
    Check(!AbyssRewardVisualPolicy.TryDetectDungeon(wide, out _, out _), "wide buttons without chest rejected");
    g.Clear(bg.Color);
    Check(!AbyssRewardVisualPolicy.TryDetectDungeon(wide, out _, out _), "world HUD is not a dungeon result");
   }
   if(args.Contains("--visual-confirmed-only")) return;
   if(args.Contains("--clear-only")) return;
   Check(AbyssOutsidePolicy.IsLeaveIcon(766,118) && !AbyssOutsidePolicy.IsLeaveIcon(664,961), "exit icon 12/22 positions");
   Check(AbyssOutsidePolicy.SupportsFieldReturn(true,2,true,.959,.866,.698,.576) &&
         AbyssOutsidePolicy.SupportsFieldReturn(true,2,true,.966,.860,.697,.528), "two 12/22 field returns");
   Check(!AbyssOutsidePolicy.SupportsFieldReturn(false,2,true,.959,.866,.698,.576) &&
         !AbyssOutsidePolicy.SupportsFieldReturn(true,2,true,.959,.866,.45,.576), "K/I alone cannot end combat");
   Check(!AbyssOutsidePolicy.CanAccept(false,4,false,false),"outside HUD cannot count without explicit exit");
   Check(AbyssOutsidePolicy.CanAccept(true,3,false,false),"outside HUD accepted only after exit is armed");
   Check(!AbyssOutsidePolicy.CanAccept(true,4,true,false),"clear screen blocks outside acceptance");
   Check(!AbyssOutsidePolicy.CanAccept(true,4,false,true),"touch prompt blocks outside acceptance");
   var waiting=new ScenarioEngine(){recruitmentClock=Stopwatch.StartNew()};
   using(var ct=new CancellationTokenSource(40000))await waiting.WaitForAbyssRetryTransitionAsync(Stopwatch.StartNew(), ct.Token);
   Check(waiting.recruitmentClock.Elapsed.TotalSeconds>=31 && waiting.flow==AbyssFlowState.CombatClearWait && waiting._input.Clicks==0,"recruitment beyond 30 seconds waits without clicks, then accepts combat");
   OcrRecognizer.Recruiting=false;
   var loadingWait=new ScenarioEngine(){recruitmentClock=Stopwatch.StartNew(),loading=true};
   using(var ct=new CancellationTokenSource(40000))await loadingWait.WaitForAbyssRetryTransitionAsync(Stopwatch.StartNew(), ct.Token);
   Check(loadingWait.recruitmentClock.Elapsed.TotalSeconds>=31 && loadingWait.flow==AbyssFlowState.CombatClearWait && loadingWait._input.Clicks==0,"loading without recruitment OCR beyond 30 seconds waits then accepts combat without clicks");
   var cancelled=new ScenarioEngine(){recruitmentClock=Stopwatch.StartNew(),loading=true};
   bool stopped=false;
   using(var ct=new CancellationTokenSource(700)){try{await cancelled.WaitForAbyssRetryTransitionAsync(Stopwatch.StartNew(), ct.Token);}catch(OperationCanceledException){stopped=true;}}
   Check(stopped && cancelled._input.Clicks==0 && cancelled.flow!=AbyssFlowState.CombatClearWait,"unknown loading remains cancellable and cannot imply combat");
   var e=new ScenarioEngine();e._detector.Hallucination=true;
   using(var frame=new Bitmap(800,1000))Check((await e.DetectAbyssLootAsync(frame,default)).Count==0,"production template winner cannot bypass protected-item gate");
   e=new();OcrRecognizer.Lines=new[]{new DetectionResult(true,new(150,300,150,20),1,"허상의 마력석")};
   using(var frame=new Bitmap(800,1000))Check((await e.DetectAbyssLootAsync(frame,default)).Count==0,"production OCR fallback cannot bypass protected-item gate");
   OcrRecognizer.Lines=Array.Empty<DetectionResult>();
   e=new ScenarioEngine(){_abyssLootCountedForCurrentResult=true};
   using(var ct=new CancellationTokenSource(15000))await e.RetryAbyssResultAsync(ct.Token);
   double retryDelayMs=Stopwatch.GetElapsedTime(e.detectedAt,e._input.At).TotalMilliseconds;
   Check(e._input.Clicks==1 && retryDelayMs>=740 && retryDelayMs<5000,
    "Abyss retry observes the new settle and two-frame delay, then clicks once");
   e=new(){_abyssLootCountedForCurrentResult=true,disappear=true};
   using(var ct=new CancellationTokenSource(1800)){try{await e.RetryAbyssResultAsync(ct.Token);}catch(OperationCanceledException){}}
   Check(e._input.Clicks==0,"production retry does not click vanished button");
   e=new(){_abyssLootCountedForCurrentResult=true};
   using(var ct=new CancellationTokenSource(5000))
   {
    e.Log+=line=>{if(line.Contains("전리품 확인 완료 · 다시 하기 버튼 재확인"))ct.Cancel();};
    try{await e.RetryAbyssResultAsync(ct.Token);}catch(OperationCanceledException){}
   }
   Check(e.detectedAt!=0 && e._input.Clicks==0,"Abyss retry cancellation after result detection sends no click");
   var responses=new Queue<string>(new[]{"[]", "[{\"DisplayName\":\"허상의 마력석\",\"Count\":3,\"Location\":\"inventory\"}]", "[{\"DisplayName\":\"허상의 마력석\",\"Count\":3,\"Location\":\"inventory\"}]", "[{\"DisplayName\":\"허상의 마력석\",\"Count\":3,\"Location\":\"inventory\"}]"});
   e=new();e._inventoryLoot=new FishingAutomation.InventoryLootTracker(_=>Task.FromResult(FishingAutomation.MabinogiMobileCli.Parse("get_items",new(0,responses.Dequeue(),""))),new Dictionary<string,string>{{"h","허상의 마력석"}});
   await e.BeginInventoryLootRoundAsync(default);
   using(var ct=new CancellationTokenSource(15000))await e.RetryAbyssResultAsync(ct.Token);
   Check(FishingAutomation.LootStats.Recorded.GetValueOrDefault("h")==3,"production retry records actual CLI quantity before clicking");
   Check(e._input.Clicks==1&&!e._inventoryNextRoundClicked&&!e._abyssLootCountedForCurrentResult,"production retry commits next baseline only after combat transition");

  }
 }
}
