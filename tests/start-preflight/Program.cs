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
CheckFishingRecovery();
Console.WriteLine("START_PREFLIGHT_POLICY_OK");

static void CheckFishingRecovery()
{
    var green = System.Drawing.Color.FromArgb(133,220,150);
    var blue = System.Drawing.Color.FromArgb(58,206,255);
    var white = System.Drawing.Color.White;
    var black = System.Drawing.Color.Black;
    Check(FishingRecovery.Identify(800,1000, (x,y) => y >= 888 ? blue : green,
        .55,1.05,397,861) == FishingSlot.Rod, "snow background weak rod with blue water");
    Check(FishingRecovery.Identify(800,1000, (x,y) => green,
        .55,1.05,397,861) == FishingSlot.Unknown, "green mount must not cast");
    Check(FishingRecovery.Identify(800,1000, (x,y) => y >= 888 ? blue : green,
        .55,1.05,310,861) == FishingSlot.Unknown, "off-center match");
    Check(FishingRecovery.Identify(800,1000, (x,y) => y == 870 && Math.Abs(x-400)<12 ?
        (x == 400 ? black : white) : green, .13,.70,390,854) == FishingSlot.Compass,
        "compass with rotating needle");
    var e = new FishingSlotEvidence();
    Check(!e.Stable(FishingSlot.Rod,3) && !e.Stable(FishingSlot.Rod,3) &&
        !e.Stable(FishingSlot.Unknown,3) && !e.Stable(FishingSlot.Compass,3) &&
        !e.Stable(FishingSlot.Compass,3) && e.Stable(FishingSlot.Compass,3), "fresh slot streak");
    var h = new FishingHealth();
    h.Start(0);
    h.Begin(FishingPhase.Gauge, 1000, 15000);
    Check(h.Alert(11000,10) == null && h.Alert(16000,10) == null, "normal gauge wait");
    h.Begin(FishingPhase.Return,16000,10000);
    h.Begin(FishingPhase.Ready,19000,10000);
    h.Begin(FishingPhase.Gauge,21000,15000);
    h.Begin(FishingPhase.Drop,23000,8000);
    Check(h.Alert(24000,10) == null, "successful recovery");
    h.Begin(FishingPhase.Ready,25000,10000);
    h.Begin(FishingPhase.Ready,35000,10000);
    Check(h.Alert(45000,10) != null && h.Alert(46000,10) == null, "same stage cannot reset stall");
    h.Begin(FishingPhase.Drop,47000,8000);
    h.Begin(FishingPhase.Window,48000,10000);
    Check(h.Alert(69000,10) == null && h.Alert(166000,10) != null, "repeat cooldown");
    h.Start(0);
    for (int i=1; i<=5; i++)
        h.Begin(i%2==0 ? FishingPhase.Return : FishingPhase.Gauge,i*9000,15000);
    Check(h.Alert(46000,10) != null, "endless recast without gauge");
}
