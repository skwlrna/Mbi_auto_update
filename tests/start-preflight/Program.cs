using FishingAutomation;

static void Check(bool ok, string label)
{
    if (!ok) throw new Exception("PRE-FLIGHT FAIL: " + label);
    Console.WriteLine("PASS PRE-FLIGHT: " + label);
}

static AutomationStartReadiness Test(string mode, bool window = true, bool input = true,
    bool ocr = true, bool templates = true, bool config = true)
    => AutomationStartPreflightPolicy.Evaluate(mode, window, input, ocr, templates, config);

foreach (var mode in new[] { "낚시", "던전", "어비스", "가공", "채집", "제작", "스케줄러" })
{
    Check(Test(mode).CanStart, mode + ": clean environment accepted");
    Check(!Test(mode, window: false).CanStart, mode + ": no game window vetoes F9");
}

Check(!Test("낚시", input: false).CanStart, "fishing input driver unavailable vetoes start");
Check(Test("스케줄러", input: false).CanStart &&
      Test("스케줄러", input: false).Warnings.Length > 0,
    "scheduler retains own input route but exposes missing-input warning");
Check(!Test("어비스", config: false).CanStart &&
      !Test("던전", config: false).CanStart,
    "scenario configuration is mandatory only for dungeon/abyss");
Check(Test("가공", config: false).CanStart,
    "production does not inherit unrelated scenario config requirement");
Check(Test("어비스", ocr: false, templates: false).CanStart &&
      Test("어비스", ocr: false, templates: false).Warnings.Length == 2,
    "OCR and generic templates cannot overrule proven mode-specific visual/CLI route");
Check(Test("낚시", ocr: false).CanStart &&
      Test("낚시", ocr: false).Warnings.Length == 1,
    "OCR fallback warning, not global click permission or false stop");
CheckFishingDefaults();
CheckSlotRecovery();
Console.WriteLine("START_PREFLIGHT_POLICY_OK");

static void CheckFishingDefaults()
{
    var config = AutomationConfig.Load(Path.Combine(AppContext.BaseDirectory,"fishing-test.json"));
    foreach (var c in new[] { config, new AutomationConfig() })
    {
        var area = c.GaugeRoi.ToRectangle();
        Check(area.Top == 180 && area.Bottom == 551 && c.Stage2TimeoutMs == 15000 &&
            area.Contains(new System.Drawing.Rectangle(290,462,100,13)), "full gauge near Y=468");
    }
    string path = Path.GetTempFileName();
    try
    {
        File.WriteAllText(path, """{"GaugeRoi":{"X":250,"Y":200,"Width":310,"Height":270},"Stage2TimeoutMs":15000}""");
        var old = AutomationConfig.Load(path);
        Check(old.Stage2TimeoutMs == 15000 && old.GaugeRoi.Height == 371, "existing installation");
        File.WriteAllText(path, """{"GaugeRoi":{"X":250,"Y":185,"Width":310,"Height":330},"Stage2TimeoutMs":21000}""");
        var custom = AutomationConfig.Load(path);
        File.WriteAllText(path, """{"GaugeRoi":{"X":250,"Y":180,"Width":310,"Height":371},"Stage2TimeoutMs":25000}""");
        var previous = AutomationConfig.Load(path);
        Check(previous.Stage2TimeoutMs == 15000 && previous.GaugeRoi.Height == 371, "V3.3.80 upgrade");
        Check(custom.Stage2TimeoutMs == 21000 && custom.GaugeRoi.Y == 185, "custom settings");
    }
    finally { File.Delete(path); }
}

static void CheckSlotRecovery()
{
    var green = System.Drawing.Color.FromArgb(133,220,150);
    var blue = System.Drawing.Color.FromArgb(58,206,255);
    var brown = System.Drawing.Color.FromArgb(148,90,50);
    var black = System.Drawing.Color.Black;
    var white = System.Drawing.Color.White;
    Check(FishingRecovery.Identify(800,1000,(x,y) => (x,y) switch
    {
        (403,846) or (415,854) or (425,863) or (432,873) => brown,
        _ => y >= 884 ? blue : green
    }) == FishingSlot.Rod, "rod on snow without a strong template");
    Check(FishingRecovery.Identify(800,1000,(x,y) => green) == FishingSlot.Unknown, "mount");
    Check(FishingRecovery.Identify(800,1000,(x,y) => y >= 884 ? blue : green)
        == FishingSlot.Unknown, "no shaft");
    foreach (int hub in new[] {870,877})
        Check(FishingRecovery.Identify(800,1000,(x,y) => y == hub && Math.Abs(x-400) <= 12 ?
            (x == 400 ? black : white) : green) == FishingSlot.Compass, "shifted compass");
    var limit = new CompassRecoveryLimit();
    Check(limit.TryReserve(0) && !limit.TryReserve(1000) && limit.TryReserve(2000)
        && limit.TryReserve(4000) && !limit.TryReserve(60000), "bounded S across retries");
    limit.Reset();
    Check(limit.TryReserve(60000), "rearm after cast");
}
