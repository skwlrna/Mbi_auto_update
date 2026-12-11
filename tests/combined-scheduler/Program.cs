using FishingAutomation;
using DungeonVisionBot;
using System.Drawing;
using System.Text.Json;

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine("PASS " + message);
}

var priority = ProductionTimePriority.Default;
priority.Validate();
Assert(priority.ForTime(new TimeOnly(0, 59)) == ProductionPriority.Altering &&
       priority.ForTime(new TimeOnly(1, 0)) == ProductionPriority.Crafting &&
       priority.ForTime(new TimeOnly(7, 0)) == ProductionPriority.Altering,
    "time priority applies at each boundary and wraps across midnight");
bool duplicateTimeRejected = false;
try
{
    (priority with { Periods = [priority.Periods[0], priority.Periods[0]] }).Validate();
}
catch (InvalidDataException)
{
    duplicateTimeRejected = true;
}
Assert(duplicateTimeRejected, "duplicate time priority starts are rejected");

{
    int waits = 0, drains = 0, newBatches = 0;
    bool yielded = false;
    var priorityPlan = new AlteringPlan("가죽 가공 시설", "가죽", 100, 10, false);
    try
    {
        await new MultiAlteringCoordinator().RunAsync([priorityPlan],
            (_, _, _) => { newBatches++; return Task.FromResult(false); },
            _ => Task.FromResult<IReadOnlyList<AlteringWork>>([Work(5, waits > 0)]),
            (_, _) => { waits++; return Task.CompletedTask; },
            CancellationToken.None,
            shouldYield: () => true,
            drainPriorityBatch: (works, _) =>
            {
                Assert(works.All(work => work.IsCompleted), "priority receipt waits for the full batch");
                drains++;
                return Task.CompletedTask;
            });
    }
    catch (MultiAlteringBoundaryStopException)
    {
        yielded = true;
    }
    Assert(yielded && waits == 1 && drains == 1 && newBatches == 0,
        "priority handoff drains the existing altering batch without new registration");
}

static AlteringWork Work(long seconds, bool completed = false)
    => new("가죽", "가죽 가공 시설",
        completed ? "Completed" : "InProgress", completed, seconds);

// The actual October 16 failure was in wood, not the leather test lane.
static AlteringWork WoodWork(long seconds, bool completed = false)
    => new("목재", "목재 가공 시설",
        completed ? "Completed" : "InProgress", completed, seconds);

 // Live 2026-10-15 20:15 false clear: combat still active, title similarity
 // 0.693, touch signal 0.520. Neither a title nor a touch alone is enough.
 int clearFrames = 0;
 clearFrames = AbyssClearEvidencePolicy.Next(clearFrames, true, false);
 clearFrames = AbyssClearEvidencePolicy.Next(clearFrames, true, false);
 Assert(!AbyssClearEvidencePolicy.Confirmed(clearFrames) && clearFrames == 0,
     "live combat title-only frames never authorize a clear touch");
 clearFrames = AbyssClearEvidencePolicy.Next(clearFrames, false, true);
 Assert(clearFrames == 1 && !AbyssClearEvidencePolicy.Confirmed(clearFrames),
     "touch-prompt-like combat image alone cannot end combat");
 clearFrames = 0;
 clearFrames = AbyssClearEvidencePolicy.Next(clearFrames, true, true);
 Assert(clearFrames == 1 && !AbyssClearEvidencePolicy.Confirmed(clearFrames),
     "one paired title-and-prompt frame cannot trigger input");
 clearFrames = AbyssClearEvidencePolicy.Next(clearFrames, true, false);
 Assert(clearFrames == 0, "interrupted paired evidence resets clear confirmation");
 clearFrames = AbyssClearEvidencePolicy.Next(clearFrames, true, true);
 clearFrames = AbyssClearEvidencePolicy.Next(clearFrames, true, true);
 Assert(AbyssClearEvidencePolicy.Confirmed(clearFrames) && clearFrames == 2,
     "two fresh paired title-and-prompt frames confirm actual clear");

// Passive Abyss recruitment/loading monitor: 15-minute warnings are only
// diagnostics. Its observation cannot satisfy any clear/entry/exit gate.
DateTimeOffset abyssWaitClock = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
var passiveAbyssWait = new AbyssPassiveWaitAdvisory(() => abyssWaitClock);
Assert(passiveAbyssWait.Observe(AbyssPassiveWaitKind.UnconfirmedLoading) is null,
    "Abyss unknown loading starts a warning clock without new game input");
abyssWaitClock += TimeSpan.FromMinutes(14);
Assert(passiveAbyssWait.Observe(AbyssPassiveWaitKind.UnconfirmedLoading) is null,
    "Abyss loading does not warn before 15 minutes");
abyssWaitClock += TimeSpan.FromMinutes(1);
Assert(passiveAbyssWait.Observe(AbyssPassiveWaitKind.UnconfirmedLoading) == TimeSpan.FromMinutes(15) &&
       passiveAbyssWait.Observe(AbyssPassiveWaitKind.UnconfirmedLoading) is null,
    "Abyss unconfirmed loading warns once without retrying a click");
abyssWaitClock += TimeSpan.FromHours(1);
Assert(passiveAbyssWait.Observe(AbyssPassiveWaitKind.Recruiting) is null,
    "verified recruitment starts a separate passive timer");
abyssWaitClock += TimeSpan.FromMinutes(15);
Assert(passiveAbyssWait.Observe(AbyssPassiveWaitKind.Recruiting) == TimeSpan.FromMinutes(15) &&
       passiveAbyssWait.Observe(AbyssPassiveWaitKind.Recruiting) is null,
    "Abyss recruitment emits one bounded diagnostic without forcing timeout");

// Regression for 2026-10-12 V3.1.87 live report: the game menu was
// visibly open, but step 1 searched only the CLOSED-menu ESC template
// until it timed out. Two independent frames of the Abyss item in the
// correct right-side menu must bypass the ESC click.
// Existing menu layout is still supported.
var menuA = new DetectionResult(true, new Rectangle(495, 315, 64, 68), 0.91, null);
var menuB = new DetectionResult(true, new Rectangle(497, 316, 64, 68), 0.90, null);
Assert(AbyssMenuEntryPolicy.IconEvidence(menuA.Bounds) &&
       AbyssMenuEntryPolicy.Stable(menuA, menuB),
    "legacy already-open menu: two stable frames");
Assert(!AbyssMenuEntryPolicy.Stable(DetectionResult.NotFound, menuA),
    "one menu frame cannot authorize click");
Assert(!AbyssMenuEntryPolicy.Stable(menuA,
       new DetectionResult(true, new Rectangle(170, 315, 64, 68), 0.97, null)),
    "other screen cannot authorize click");
Assert(AbyssMenuEntryPolicy.ContextEvidence(menuA.Bounds, new Rectangle(498, 575, 48, 18)) &&
       !AbyssMenuEntryPolicy.ContextEvidence(menuA.Bounds, new Rectangle(498, 360, 48, 18)),
    "legacy OCR needs matching Guild label");
// 2026-11-12 incident: event banner shifts right-hand Abyss and Guild cells.
var eventMenuA = new DetectionResult(true, new Rectangle(495, 440, 68, 68), 0.91, null);
var eventMenuB = new DetectionResult(true, new Rectangle(498, 441, 68, 68), 0.90, null);
Assert(AbyssMenuEntryPolicy.IconEvidence(eventMenuA.Bounds) &&
       AbyssMenuEntryPolicy.Stable(eventMenuA, eventMenuB),
    "event-banner menu accepts two fresh Abyss icon frames");
Assert(!AbyssMenuEntryPolicy.Stable(menuA, eventMenuA),
    "mixed legacy/event frames never authorize click");
Assert(!AbyssMenuEntryPolicy.IconEvidence(new Rectangle(625, 440, 64, 68)) &&
       !AbyssMenuEntryPolicy.IconEvidence(new Rectangle(500, 565, 64, 68)),
    "neighbor and unrelated menu cells remain excluded");
Assert(AbyssMenuEntryPolicy.ContextEvidence(eventMenuA.Bounds, new Rectangle(585, 720, 39, 20)) &&
       !AbyssMenuEntryPolicy.ContextEvidence(eventMenuA.Bounds, new Rectangle(498, 575, 48, 18)) &&
       !AbyssMenuEntryPolicy.ContextEvidence(menuA.Bounds, new Rectangle(585, 720, 39, 20)),
    "Guild OCR context must match recognized Abyss menu layout");

Assert(AbyssMenuEntryPolicy.ShouldRunAnotherCycle(false, true, false, 1, 6),
    "non-repeating scheduled Abyss continues after verified entry recovery");
Assert(!AbyssMenuEntryPolicy.ShouldRunAnotherCycle(false, true, true, 1, 6),
    "verified outside HUD ends scheduled dungeon without restart");
Assert(!AbyssMenuEntryPolicy.ShouldRunAnotherCycle(false, true, false, 6, 6),
    "bounded recovery prevents endless scheduled menu retries");
Assert(!AbyssMenuEntryPolicy.ShouldRunAnotherCycle(false, false, false, 1, 6),
    "ordinary non-repeat mode never inherits scheduler-specific retry behavior");

Assert(!AbyssAlteringSchedulePolicy.CanRun(Array.Empty<AlteringWork>()),
    "no work: never enter abyss");
Assert(!AbyssAlteringSchedulePolicy.CanRun(new[] { Work(89) }),
    "short remaining work: wait normally");
Assert(AbyssAlteringSchedulePolicy.CanRun(new[] { Work(90) }),
    "90s remaining: safe to yield");
Assert(AbyssAlteringSchedulePolicy.CanRun(new[] { Work(700), Work(180), Work(0, true) }),
    "completed slots may remain with other running slots");
Assert(!AbyssAlteringSchedulePolicy.CanRun(new[] { Work(500), Work(30) }),
    "shortest remaining active job controls handoff");
Assert(!AbyssAlteringSchedulePolicy.CanRun(new[] { Work(-1) }),
    "invalid timer: no excursion");
Assert(!AbyssAlteringSchedulePolicy.CanRun(new[] { Work(0, true) }),
    "all slots complete: process before abyss");

// Post-round work selection: the manager collects a whole facility batch,
// not one finished slot. Read-only CLI does not authorize UI processing.
var leatherOnly = new[] { "가죽 가공 시설" };
var woodLeather = new[] { "가죽 가공 시설", "목재 가공 시설" };
Assert(!AbyssAlteringSchedulePolicy.NeedsProcessingAfterRound(leatherOnly, new[] { Work(360) }),
    "running queue only -> scheduled Abyss result must retry, not exit");
Assert(!AbyssAlteringSchedulePolicy.NeedsProcessingAfterRound(leatherOnly,
    new[] { Work(0, true), Work(280) }),
    "partially completed facility batch -> stay in Abyss, no premature collection");
Assert(!AbyssAlteringSchedulePolicy.NeedsProcessingAfterRound(woodLeather,
    new[] { Work(240), WoodWork(420) }),
    "all selected facilities running -> retry Abyss without field trip");
Assert(!AbyssAlteringSchedulePolicy.NeedsProcessingAfterRound(leatherOnly,
    new[] { Work(350), WoodWork(0, true) }),
    "unselected completed facility does not force exit");
Assert(AbyssAlteringSchedulePolicy.NeedsProcessingAfterRound(leatherOnly,
    new[] { Work(0, true), Work(0, true) }),
    "whole leather facility completed -> exit for receipt/registration");
Assert(AbyssAlteringSchedulePolicy.NeedsProcessingAfterRound(woodLeather,
    new[] { Work(360), WoodWork(0, true) }),
    "one facility batch completed -> exit even if other facility runs");
Assert(AbyssAlteringSchedulePolicy.NeedsProcessingAfterRound(woodLeather,
    new[] { Work(250) }),
    "selected empty facility needs processing reconciliation, not Abyss repeat");
Assert(AbyssAlteringSchedulePolicy.NeedsProcessingAfterRound(leatherOnly,
    new[] { new AlteringWork("가죽", "가죽 가공 시설", "NotStarted", false, 0) }),
    "unstarted facility queue requires manager to decide next registration");
bool invalidAfterRoundBlocked = false;
try
{
    _ = AbyssAlteringSchedulePolicy.NeedsProcessingAfterRound(leatherOnly,
        new[] { new AlteringWork("가죽", "가죽 가공 시설", "Unknown", false, 0) });
}
catch (InvalidDataException) { invalidAfterRoundBlocked = true; }
Assert(invalidAfterRoundBlocked,
    "unrecognized CLI state cannot authorize another Abyss round");
bool missingFacilitiesBlocked = false;
try
{
    _ = AbyssAlteringSchedulePolicy.NeedsProcessingAfterRound(
        Array.Empty<string>(), new[] { Work(300) });
}
catch (InvalidOperationException) { missingFacilitiesBlocked = true; }
Assert(missingFacilitiesBlocked,
    "missing selected facilities cannot authorize another Abyss round");

// Departure is an efficiency gate, NOT an Abyss battle duration limit.
Assert(!AbyssAlteringSchedulePolicy.CanRun(new[] { Work(120) }, 180),
    "180s selectable departure gate rejects a shorter processing wait");
Assert(AbyssAlteringSchedulePolicy.CanRun(new[] { Work(200), Work(180) }, 180),
    "180s selectable departure gate accepts all active lanes");
Assert(!AbyssAlteringSchedulePolicy.CanRun(new[] { Work(200) }, -1),
    "invalid departure gate fails closed");

// The manager watchdog excludes every second spent inside Abyss, regardless
// of how long the dungeon takes. The server-owned processing countdown does
// not stop; the next manager read must query the real works anew.
DateTimeOffset pauseClock = new(2026, 10, 12, 1, 0, 0, TimeSpan.Zero);
var pauseWatch = new MultiAlteringWaitWatchdog(
    TimeSpan.FromSeconds(120), () => pauseClock);
var pauseWork = Work(400);
pauseWatch.Observe("가죽 가공 시설", new[] { pauseWork });
pauseClock = pauseClock.AddSeconds(100);
pauseWatch.PauseForAbyss();
pauseClock = pauseClock.AddMinutes(11); // variable dungeon length, longer than stall threshold
bool pausedWatchRejectedRead = false;
try { pauseWatch.Observe("가죽 가공 시설", new[] { pauseWork }); }
catch (InvalidOperationException) { pausedWatchRejectedRead = true; }
Assert(pausedWatchRejectedRead,
    "no processing manager/watchdog observation while Abyss owns the UI");
pauseWatch.ResumeAfterAbyssExit();
pauseWatch.Observe("가죽 가공 시설", new[] { pauseWork });
pauseClock = pauseClock.AddSeconds(19);
pauseWatch.Observe("가죽 가공 시설", new[] { pauseWork });
pauseClock = pauseClock.AddSeconds(2);
bool pauseWatchEventuallyStopped = false;
try { pauseWatch.Observe("가죽 가공 시설", new[] { pauseWork }); }
catch (InvalidOperationException ex)
{
    pauseWatchEventuallyStopped = ex.Message.Contains("다중가공 시설별 정체 감지");
}
Assert(pauseWatchEventuallyStopped,
    "11 minutes inside Abyss excluded, 101+20 seconds active stall still detected");

// Even a 1-hour Abyss excursion cannot trigger a false stall on the first
// fresh processing read after verified exit.
DateTimeOffset longClock = new(2026, 10, 12, 1, 0, 0, TimeSpan.Zero);
var longWatch = new MultiAlteringWaitWatchdog(
    TimeSpan.FromSeconds(120), () => longClock);
longWatch.Observe("가죽 가공 시설", new[] { pauseWork });
longWatch.PauseForAbyss();
longClock = longClock.AddHours(1);
longWatch.ResumeAfterAbyssExit();
longWatch.Observe("가죽 가공 시설", new[] { pauseWork });
Assert(true, "Abyss duration never becomes manager stall time after return");

// Fully completed output is ready for managed receipt, not stalled production.
// Reproduce the reported five completed slots unchanged across 133 active seconds.
DateTimeOffset receiptClock = new(2026, 10, 16, 0, 0, 0, TimeSpan.Zero);
var receiptWatch = new MultiAlteringWaitWatchdog(
    TimeSpan.FromSeconds(120), () => receiptClock);
var receiptWorks = Enumerable.Repeat(Work(0, true), 5).ToArray();
receiptWatch.Observe("가죽 가공 시설", receiptWorks);
receiptClock = receiptClock.AddSeconds(133);
bool completedReceiptRejected = false;
try { receiptWatch.Observe("가죽 가공 시설", receiptWorks); }
catch (InvalidOperationException) { completedReceiptRejected = true; }
Assert(!completedReceiptRejected,
    "five completed slots waiting 133 seconds remain eligible for managed receipt");

// Veto: completed slots must not mask a frozen unfinished job in the same lane.
var mixedReceiptWorks = receiptWorks.Concat(new[] { Work(45) }).ToArray();
receiptWatch.Observe("가죽 가공 시설", mixedReceiptWorks);
receiptClock = receiptClock.AddSeconds(133);
bool mixedReceiptStopped = false;
try { receiptWatch.Observe("가죽 가공 시설", mixedReceiptWorks); }
catch (InvalidOperationException ex)
{
    mixedReceiptStopped = ex.Message.Contains("다중가공 시설별 정체 감지");
}
Assert(mixedReceiptStopped,
    "five completed slots plus a frozen unfinished slot still veto processing after 133 seconds");

Assert(ScheduledAbyssReturnPolicy.RecoveryResultAction(true) ==
       AbyssRecoveryResultAction.ExitForProcessing,
    "scheduled recovery result must use LEFT exit, never middle retry");
Assert(ScheduledAbyssReturnPolicy.RecoveryResultAction(false) ==
       AbyssRecoveryResultAction.RetryDungeon,
    "ordinary Abyss recovery keeps its existing middle retry behavior");

// A non-repeating scenario can return without finishing after network restart,
// Timeout Smart Recovery, or RestartCycleException. Such a return is NOT proof
// that the character left Abyss.
bool silentRestartBlocked = false;
try
{
    ScheduledAbyssReturnPolicy.RequireVerifiedOutside(
        scheduledResultExit: true, outsideHudVerified: false, CancellationToken.None);
}
catch (InvalidOperationException ex)
{
    silentRestartBlocked = ex.Message.Contains("던전 밖 HUD 확인 기록이 없습니다");
}
Assert(silentRestartBlocked,
    "silent scheduled restart/reconnect/recovery return cannot release processing");
ScheduledAbyssReturnPolicy.RequireVerifiedOutside(
    scheduledResultExit: true, outsideHudVerified: true, CancellationToken.None);
Assert(true, "only verified outside HUD allows scheduled return");
ScheduledAbyssReturnPolicy.RequireVerifiedOutside(
    scheduledResultExit: false, outsideHudVerified: false, CancellationToken.None);
Assert(true, "ordinary unscheduled Abyss unaffected by scheduler proof");
using (var stopAfterExit = new CancellationTokenSource())
{
    stopAfterExit.Cancel();
    bool canceledEvenWithProof = false;
    try
    {
        ScheduledAbyssReturnPolicy.RequireVerifiedOutside(
            scheduledResultExit: true, outsideHudVerified: true, stopAfterExit.Token);
    }
    catch (OperationCanceledException) { canceledEvenWithProof = true; }
    Assert(canceledEvenWithProof,
        "F10 always prevents processing even after outside HUD proof");
}

// Run the real coordinator with pure fake data: the input owner never overlaps.
var plan = new AlteringPlan("가죽 가공 시설", "가죽", 1, 1, false);
var simulatedWorks = new List<AlteringWork> { Work(200) };
var events = new List<string>();
int readsAfterOutside = 0;
var coordinator = new MultiAlteringCoordinator();
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
await coordinator.RunAsync(
    new[] { plan },
    async (_, _, token) =>
    {
        events.Add("processing");
        token.ThrowIfCancellationRequested();
        await Task.CompletedTask;
        return true;
    },
    token =>
    {
        if (events.Contains("abyss")) readsAfterOutside++;
        return Task.FromResult<IReadOnlyList<AlteringWork>>(simulatedWorks.ToArray());
    },
    (_, _) => throw new Exception("Unexpected ordinary delay when abyss was eligible"),
    timeout.Token,
    onIdleAbyssRound: async token =>
    {
        token.ThrowIfCancellationRequested();
        Assert(!events.Contains("processing"), "no processing input during abyss turn");
        events.Add("abyss");
        simulatedWorks.Clear(); // Simulate verified exit followed by refreshed CLI.
        await Task.CompletedTask;
    });
Assert(events.SequenceEqual(new[] { "abyss", "processing" }),
    "abyss finishes and yields before processing next action");
Assert(readsAfterOutside > 0,
    "confirmed outside exit causes a fresh server works read before processing");

// A failed exit must never release the input lease back to production.
int callsAfterFailure = 0;
bool caughtExitFailure = false;
try
{
    var failureCoordinator = new MultiAlteringCoordinator();
    using var failureTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    await failureCoordinator.RunAsync(
        new[] { plan },
        (_, _, _) =>
        {
            callsAfterFailure++;
            return Task.FromResult(false);
        },
        _ => Task.FromResult<IReadOnlyList<AlteringWork>>(new[] { Work(300) }),
        (_, _) => throw new Exception("Delay is not permitted on failure"),
        failureTimeout.Token,
        onIdleAbyssRound: _ => throw new InvalidOperationException("Unverified exit"));
}
catch (InvalidOperationException ex) when (ex.Message == "Unverified exit")
{
    caughtExitFailure = true;
}
Assert(caughtExitFailure && callsAfterFailure == 0,
    "failed abyss exit stops before any further processing action");

// Regression for the real bug: previously a scheduled non-repeat Abyss engine
// could silently complete after a network restart. The callback must reject
// this and the manager must never read fresh processing jobs or press a key.
int readsAfterSilentReturn = 0;
int registrationsAfterSilentReturn = 0;
bool silentReturnStoppedCoordinator = false;
try
{
    var coordinatorAfterSilentReturn = new MultiAlteringCoordinator();
    using var timeoutAfterSilentReturn = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    await coordinatorAfterSilentReturn.RunAsync(
        new[] { plan },
        (_, _, _) =>
        {
            registrationsAfterSilentReturn++;
            return Task.FromResult(false);
        },
        _ =>
        {
            readsAfterSilentReturn++;
            return Task.FromResult<IReadOnlyList<AlteringWork>>(new[] { Work(300) });
        },
        (_, _) => throw new Exception("Unexpected delay after unverified recovery"),
        timeoutAfterSilentReturn.Token,
        onIdleAbyssRound: token =>
        {
            ScheduledAbyssReturnPolicy.RequireVerifiedOutside(
                scheduledResultExit: true, outsideHudVerified: false, token);
            return Task.CompletedTask;
        });
}
catch (InvalidOperationException ex) when (
    ex.Message.Contains("던전 밖 HUD 확인 기록이 없습니다"))
{
    silentReturnStoppedCoordinator = true;
}
Assert(silentReturnStoppedCoordinator && readsAfterSilentReturn > 0 &&
       readsAfterSilentReturn < 4 && registrationsAfterSilentReturn == 0,
    "failed scheduled return blocks subsequent processing polling and registration");

// Cancellation during the handoff also forbids subsequent input.
int callsAfterCancel = 0;
using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
bool cancellationObserved = false;
try
{
    var cancelCoordinator = new MultiAlteringCoordinator();
    await cancelCoordinator.RunAsync(
        new[] { plan },
        (_, _, _) =>
        {
            callsAfterCancel++;
            return Task.FromResult(false);
        },
        _ => Task.FromResult<IReadOnlyList<AlteringWork>>(new[] { Work(300) }),
        (_, _) => throw new Exception("Delay is not permitted on cancellation"),
        cancel.Token,
        onIdleAbyssRound: _ =>
        {
            cancel.Cancel();
            return Task.CompletedTask;
        });
}
catch (OperationCanceledException)
{
    cancellationObserved = true;
}
Assert(cancellationObserved && callsAfterCancel == 0,
    "F10 cancellation inside abyss prevents another processing action");

var cfg = JsonDocument.Parse(File.ReadAllText(
    Path.Combine(Directory.GetCurrentDirectory(), "source/FishingAutomation/abyss/config/scenario.json")));
Assert(cfg.RootElement.GetProperty("Repeat").GetBoolean(),
    "packaged ordinary abyss scenario still repeats forever");
// User-supplied full-screen phone image (706 x 1536) provides independent
// *layout* evidence, not a Windows client capture. Normalized to 800 x 1000,
// the left "나가기" text begins left of the original x=160 OCR crop.
var leftCrop = AbyssResultLayout.ScheduledExitLabelRoi;
Assert(leftCrop.Contains(new Rectangle(120, 915, 90, 25)),
    "portrait screenshot's normalized full left exit label fits the OCR crop");
Assert(leftCrop.Right < 310, "left exit-label crop cannot include the middle retry label");
Assert(AbyssResultLayout.HasStableScheduledExitLabel(
        new Rectangle(120, 918, 93, 22), new Rectangle(122, 917, 89, 23),
        leftCrop, leftCrop),
    "two exact left exit labels in overlapping locations authorize the click");
Assert(!AbyssResultLayout.HasStableScheduledExitLabel(
        new Rectangle(120, 918, 93, 22), new Rectangle(230, 918, 60, 22),
        leftCrop, leftCrop),
    "two different left-side text locations do not authorize the click");
Assert(!AbyssResultLayout.HasStableScheduledExitLabel(
        new Rectangle(120, 918, 93, 22), new Rectangle(320, 918, 75, 22),
        leftCrop, leftCrop),
    "OCR in middle retry button must never authorize left exit");
Assert(!AbyssResultLayout.HasStableScheduledExitLabel(
        Rectangle.Empty, new Rectangle(120, 918, 93, 22), leftCrop, leftCrop),
    "missing first result text fails closed");

// Fixed input targets must be independent of OCR glyph centers. The actual
// 2026-10-12 Windows 800x1000 runtime failure screenshot shows the left green
// "나가기" button at roughly x=180..319/y=922..977 and retry at x=330..469.
// Regression: (165,930) was *outside* the exit button and failed the click
// patch green check, even though all three result buttons had been detected.
Point fixedExit = AbyssResultLayout.FixedButtonCenter(true, new Size(800, 1000));
Point fixedRetry = AbyssResultLayout.FixedButtonCenter(false, new Size(800, 1000));
var observedExitButton = new Rectangle(180, 922, 140, 56);
var observedRetryButton = new Rectangle(330, 922, 140, 56);
var exitGreenPatch = new Rectangle(fixedExit.X - 24, fixedExit.Y - 24, 48, 48);
Assert(fixedExit == new Point(250, 950) && fixedRetry == new Point(400, 930),
    "live-capture-corrected exit center; ordinary retry center stays unchanged");
Assert(!observedExitButton.Contains(new Point(165, 930)),
    "old scheduled exit coordinate is outside the captured green button");
Assert(observedExitButton.Contains(fixedExit) && observedExitButton.Contains(exitGreenPatch),
    "scheduled exit target and entire 48x48 green patch lie inside captured exit button");
Assert(observedRetryButton.Contains(fixedRetry) && !observedRetryButton.Contains(fixedExit) &&
       !observedExitButton.Contains(fixedRetry),
    "exit and retry click positions stay in different buttons");
Assert(AbyssResultLayout.FixedButtonCenter(true, new Size(815, 920)) == new Point(255, 874) &&
       AbyssResultLayout.FixedButtonCenter(false, new Size(815, 920)) == new Point(408, 856),
    "fixed centers scale independently for real 815x920 game-client capture");
bool refusedInvalidAspect = false;
try { _ = AbyssResultLayout.FixedButtonCenter(true, new Size(706, 1536)); }
catch (InvalidOperationException) { refusedInvalidAspect = true; }
Assert(refusedInvalidAspect, "do not click unadjusted coordinates on an iPhone screenshot aspect");
bool refusedMissingClient = false;
try { _ = AbyssResultLayout.FixedButtonCenter(false, Size.Empty); }
catch (InvalidOperationException) { refusedMissingClient = true; }
Assert(refusedMissingClient, "missing client geometry blocks fixed click");


// Scheduler resume path must reuse the durable manual-resume gate, not sneak a
// new F9 ledger under an "이어하기" label. This is a source wiring contract;
// the Windows workflow also builds the real MainForm implementation.
string schedulerRunner = File.ReadAllText(
    Path.Combine(Directory.GetCurrentDirectory(),
        "source/FishingAutomation/MainForm.SchedulerRunner.cs"));
string schedulerResume = File.ReadAllText(
    Path.Combine(Directory.GetCurrentDirectory(),
        "source/FishingAutomation/MainForm.SchedulerResume.cs"));
Assert(schedulerRunner.Contains("ChooseSchedulerMultiAlteringAsync(") &&
       schedulerRunner.Contains("resume?.Directory, resume?.BatchId") &&
       schedulerRunner.Contains("resume?.ConfirmedSingleCharacter ?? false"),
    "scheduler forwards verified batch identity and character consent to multi-altering");
Assert(schedulerResume.Contains("MultiAlteringRecentResume.Latest(root)") &&
       schedulerResume.Contains("MultiAlteringRecentResume.VerifyAsync(") &&
       schedulerResume.Contains("DialogResult.Yes") &&
       schedulerResume.Contains("DialogResult.Cancel"),
    "scheduler requires explicit fresh/resume/cancel and verified latest manifest");
Assert(schedulerResume.Contains("token.ThrowIfCancellationRequested()") &&
       schedulerResume.Contains("craftingSelected") &&
       schedulerRunner.IndexOf("ChooseSchedulerMultiAlteringAsync(", StringComparison.Ordinal) <
       schedulerRunner.IndexOf("await StartCraftingAsync(token);", StringComparison.Ordinal),
    "F10 and user cancel block crafting, and crafting restarts only after resume selection");


// 2026-10-13 21:24 V3.2.1 live failure: a single long green 확인
// button remains under 협동 미션 완료 after the validated LEFT exit.
// The previous three-green-region detector must not treat the one
// continuous button as the ordinary 3-button retry result screen.
using (var missionFrame = new Bitmap(800, 1000))
using (var g = Graphics.FromImage(missionFrame))
{
    g.Clear(Color.FromArgb(12, 23, 29));
    using var green = new SolidBrush(Color.FromArgb(14, 176, 120));
    using var gold = new SolidBrush(Color.FromArgb(230, 182, 66));
    g.FillRectangle(green, 176, 922, 448, 56);
    g.FillRectangle(gold, 340, 110, 120, 115);
    Assert(AbyssMissionCompletePolicy.HasVisualEvidence(missionFrame),
        "long single confirm button + gold mission title accepts post-exit panel evidence");
    Assert(AbyssMissionCompletePolicy.ConfirmCenter(missionFrame.Size) == new Point(400, 950),
        "post-exit mission confirm uses fixed center of ONE green button");

    // Real 2026-10-16 22:42 screenshot has exact independent gold title,
    // white "미션 선물" and white "확인" on a continuous green bar. Windows
    // OCR missed both strings for 90 seconds; the fail-closed fallback must
    // verify all three text areas on TWO frames, never green+crest alone.
    Assert(!AbyssMissionCompletePolicy.HasMissionTextVisualEvidence(missionFrame),
        "gold crest and green confirm WITHOUT three text glyphs never authorize fallback");
    g.FillRectangle(gold, 312, 235, 184, 26);
    Assert(!AbyssMissionCompletePolicy.HasMissionTextVisualEvidence(missionFrame),
        "gold mission title without gift/confirm glyphs is insufficient");
    g.FillRectangle(Brushes.White, 366, 320, 73, 20);
    Assert(!AbyssMissionCompletePolicy.HasMissionTextVisualEvidence(missionFrame),
        "title and gift without white confirm label cannot click green bar");
    g.FillRectangle(Brushes.White, 380, 941, 44, 19);
    Assert(AbyssMissionCompletePolicy.HasMissionTextVisualEvidence(missionFrame),
        "actual-style title + gift + confirm glyphs and crest + green bar pass");
    using (var secondMissionFrame = (Bitmap)missionFrame.Clone())
    {
        Assert(AbyssMissionCompletePolicy.HasStableMissionVisualFallback(
            missionFrame, secondMissionFrame),
            "two independent identical mission frames authorize one post-exit fallback");
        g.FillRectangle(Brushes.Black, 366, 320, 73, 20);
        Assert(!AbyssMissionCompletePolicy.HasStableMissionVisualFallback(
            missionFrame, secondMissionFrame),
            "lost mission-gift heading on first frame blocks fallback");
    }

    using var threeButtons = new Bitmap(800, 1000);
    using var three = Graphics.FromImage(threeButtons);
    three.Clear(Color.Black);
    three.FillRectangle(gold, 340, 110, 120, 115);
    three.FillRectangle(green, 180, 922, 140, 56);
    three.FillRectangle(green, 330, 922, 140, 56);
    three.FillRectangle(green, 480, 922, 140, 56);
    Assert(!AbyssMissionCompletePolicy.HasVisualEvidence(threeButtons),
        "three-button result layout rejected even with gold backdrop");

    g.FillRectangle(Brushes.Black, 340, 110, 120, 115);
    Assert(!AbyssMissionCompletePolicy.HasVisualEvidence(missionFrame),
        "green generic confirm alone must not authorize mission panel");
}
Assert(AbyssMissionCompletePolicy.IsStableTextEvidence(
        new Rectangle(337, 326, 97, 16), new Rectangle(339, 326, 95, 16),
        new Rectangle(381, 939, 41, 20), new Rectangle(382, 940, 39, 18),
        new Size(800, 1000), new Size(800, 1000), giftHeading: true),
    "two frames must agree on exact gift heading and exact 확인 label");
Assert(!AbyssMissionCompletePolicy.IsStableTextEvidence(
        new Rectangle(337, 326, 97, 16), Rectangle.Empty,
        new Rectangle(381, 939, 41, 20), new Rectangle(382, 940, 39, 18),
        new Size(800, 1000), new Size(800, 1000), giftHeading: true),
    "missing heading on second frame forbids confirmation click");
Assert(!AbyssMissionCompletePolicy.IsStableTextEvidence(
        new Rectangle(337, 326, 97, 16), new Rectangle(339, 326, 95, 16),
        new Rectangle(381, 939, 41, 20), Rectangle.Empty,
        new Size(800, 1000), new Size(800, 1000), giftHeading: true),
    "missing button label on second frame forbids confirmation click");
bool badMissionAspectBlocked = false;
try { _ = AbyssMissionCompletePolicy.ConfirmCenter(new Size(706, 1536)); }
catch (InvalidOperationException) { badMissionAspectBlocked = true; }
Assert(badMissionAspectBlocked, "mission confirm never clicks invalid client aspect");

string scheduleExitSource = File.ReadAllText(Path.Combine(
    Directory.GetCurrentDirectory(), "source/FishingAutomation/dungeon/ScenarioEngine.AbyssSchedulerExit.cs"));
string sceneSource = File.ReadAllText(Path.Combine(
    Directory.GetCurrentDirectory(), "source/FishingAutomation/dungeon/ScenarioEngine.cs"));
string sceneMissionSource = File.ReadAllText(Path.Combine(
    Directory.GetCurrentDirectory(), "source/FishingAutomation/dungeon/ScenarioEngine.AbyssMissionComplete.cs"));
Assert(scheduleExitSource.Contains("_scheduledExitClicked = true") &&
       sceneSource.Contains("TryAcknowledgeScheduledMissionCompleteAsync(frame, ct)") &&
       sceneMissionSource.Contains("VerifyAbyssClickClientGeometry") &&
       sceneMissionSource.Contains("_scheduledMissionConfirmationClicked = true") &&
       sceneMissionSource.Contains("FindCompactLabelAsync") &&
       sceneMissionSource.Contains("HasStableMissionVisualFallback"),
    "post-exit mission confirm is one-shot, OCR-checked and guarded by exit proof");

string retryTransitionSource = File.ReadAllText(Path.Combine(
    Directory.GetCurrentDirectory(),
    "source/FishingAutomation/dungeon/ScenarioEngine.AbyssRetry.cs"));
Assert(sceneMissionSource.Contains("TryAcknowledgeRetryCompetitionMissionCompleteAsync") &&
       sceneMissionSource.Contains("\"경쟁 미션 완료\"") &&
       sceneMissionSource.Contains("_inventoryNextRoundClicked") &&
       sceneMissionSource.Contains("_retryCompetitionConfirmationClicked = true") &&
       sceneMissionSource.Contains("AbyssMissionCompletePolicy.HasStableMissionVisualFallback") &&
       sceneMissionSource.Contains("AbyssMissionCompletePolicy.IsStableTextEvidence") &&
       sceneMissionSource.Contains("VerifyAbyssClickClientGeometry") &&
       sceneMissionSource.Contains("경쟁 미션 완료 확인 버튼을 한 번") &&
       retryTransitionSource.Contains(
           "TryAcknowledgeRetryCompetitionMissionCompleteAsync(frame, ct)") &&
       retryTransitionSource.Contains("_retryCompetitionConfirmationClicked = false") &&
       retryTransitionSource.IndexOf(
           "TryAcknowledgeRetryCompetitionMissionCompleteAsync(frame, ct)",
           StringComparison.Ordinal) <
       retryTransitionSource.IndexOf(
           "HasAbyssRecruitmentEvidenceAsync(frame, ct)",
           StringComparison.Ordinal),
    "competition popup after retry needs exact two-frame/glyph proof, one click, visual dismissal, then recruitment");


// Scheduler supervisory monitor: no new game input, replay or automatic restart.
// A prior process's diagnostic snapshot is NEVER a durable resume authorization.
string schedulerStateDir = Path.Combine(Path.GetTempPath(), "mabiauto-scheduler-monitor-" + Guid.NewGuid().ToString("N"));
string schedulerStateFile = Path.Combine(schedulerStateDir, "state.json");
try
{
    DateTimeOffset monitorClock = new(2026, 10, 15, 0, 0, 0, TimeSpan.Zero);
    var monitor = new SchedulerRunMonitor(schedulerStateFile, () => monitorClock);
    Assert(monitor.TryStart(crafting: true, altering: true, abyss: false),
        "scheduler monitor acquires a first run");
    Assert(!monitor.TryStart(crafting: true, altering: true, abyss: true),
        "duplicate scheduler start does not replace the active run");
    using (var json = JsonDocument.Parse(File.ReadAllText(schedulerStateFile)))
    {
        Assert(json.RootElement.GetProperty("running").GetBoolean() &&
               json.RootElement.GetProperty("phase").GetString() == "preparing" &&
               json.RootElement.GetProperty("automaticRestart").GetBoolean() == false,
            "scheduler snapshot is local observational state without automatic restart");
        Assert(json.RootElement.GetProperty("planFlags").GetString() ==
               "crafting=True;altering=True;abyss=False",
            "scheduler snapshot stores only plan flags, no character or recipe");
    }

    monitor.Advance("resume_selection");
    monitorClock = monitorClock.AddHours(2); // user may leave a manual resume dialog open
    Assert(!monitor.Observe(TimeSpan.FromMinutes(15)),
        "manual resume selection does not trigger a false stall warning");
    monitor.Advance("crafting");
    monitorClock = monitorClock.AddMinutes(14);
    Assert(!monitor.Observe(TimeSpan.FromMinutes(15)),
        "running craft stage tolerates quiet activity below the advisory threshold");
    monitorClock = monitorClock.AddMinutes(1);
    Assert(monitor.Observe(TimeSpan.FromMinutes(15)) &&
           !monitor.Observe(TimeSpan.FromMinutes(15)) &&
           monitor.IsRunning,
        "quiet activity causes one advisory but never cancels or restarts work");

    monitor.ObserveLog("[12:34] [제작] 검증된 제작 화면 진행");
    // Repeated OCR retry and wait-notification logs are not proof that the
    // game crafted anything. They must not reset the supervisor warning.
    monitorClock = monitorClock.AddMinutes(14);
    monitor.ObserveLog("[제작][순환 재시도] 동일 품목 OCR 실패, 작업 보류");
    monitor.ObserveLog("[제작][OCR 장기 대기 알림] 제작 확정 없음");
    monitor.ObserveLog("[어비스][장기 대기 알림] 모집/로딩 시간 제한 없음");
    monitorClock = monitorClock.AddMinutes(1);
    Assert(monitor.Observe(TimeSpan.FromMinutes(15)),
        "new crafting activity resets the advisory window");
    monitor.Advance("handoff");
    monitorClock = monitorClock.AddHours(3);
    Assert(!monitor.Observe(TimeSpan.FromMinutes(15)),
        "handoff is already bounded by scheduler ownership verification");
    monitor.Advance("altering");
    monitor.ObserveLog("[12:35] [다중가공] 배치 수령 완료");
    monitorClock = monitorClock.AddMinutes(15);
    Assert(monitor.Observe(TimeSpan.FromMinutes(15)), "altering quiet interval is observable");
    monitor.RequestStop();
    Assert(monitor.PhaseLabel == "사용자 정지 처리 중" &&
           !monitor.Observe(TimeSpan.FromMinutes(15)),
        "F10 request marks stopping and disables advisory without resuming");
    monitor.Finish("completed");
    Assert(!monitor.IsRunning, "monitor releases the run after a stop");
    using (var json = JsonDocument.Parse(File.ReadAllText(schedulerStateFile)))
        Assert(json.RootElement.GetProperty("outcome").GetString() == "cancelled" &&
               !json.RootElement.GetProperty("running").GetBoolean(),
            "F10 final state is cancelled even if a worker completes late");

    var independentProcess = new SchedulerRunMonitor(schedulerStateFile, () => monitorClock);
    Assert(!independentProcess.IsRunning,
        "stale disk snapshot never auto-starts a new scheduler");
    Assert(independentProcess.TryStart(false, true, false),
        "new session may start only through explicit TryStart gate");
    independentProcess.Finish("completed");
    using (var json = JsonDocument.Parse(File.ReadAllText(schedulerStateFile)))
        Assert(json.RootElement.GetProperty("outcome").GetString() == "completed",
            "normal completion is distinct from F10 and crash snapshots");

    // A read-only/unwritable evidence location cannot block an actual run.
    string fileAsParent = Path.Combine(schedulerStateDir, "not-a-directory");
    File.WriteAllText(fileAsParent, "occupied");
    var diskFailure = new SchedulerRunMonitor(Path.Combine(fileAsParent, "state.json"), () => monitorClock);
    Assert(diskFailure.TryStart(true, false, false), "diagnostic I/O failure does not block execution");
    diskFailure.Finish("failed");
}
finally
{
    try { Directory.Delete(schedulerStateDir, recursive: true); } catch (IOException) { }
}
Assert(schedulerRunner.Contains("_schedulerMonitor.TryStart(") &&
       schedulerRunner.Contains("_schedulerMonitor.Finish(schedulerOutcome)") &&
       schedulerRunner.Contains("ChooseSchedulerMultiAlteringAsync("),
    "scheduler start guard and cleanup preserve existing resume choice");
string mainFormSource = File.ReadAllText(Path.Combine(
    Directory.GetCurrentDirectory(), "source/FishingAutomation/MainForm.cs"));
Assert(mainFormSource.Contains("_schedulerMonitor.RequestStop()") &&
       mainFormSource.Contains("_schedulerCts.Cancel()") &&
       mainFormSource.Contains("_schedulerMonitor.Observe(TimeSpan.FromMinutes(15))"),
    "F10 and application stop update telemetry without changing cancellation ownership");

// Repeated transient read failures may recover on the fourth bounded attempt.
int lateReadCalls = 0;
var readBackoffs = new List<double>();
int lateRead = await SchedulerReadOnlyRetry.RunAsync<int>(_ =>
    ++lateReadCalls < 4 ? Task.FromException<int>(new TimeoutException()) : Task.FromResult(9),
    CancellationToken.None, delay: (wait, _) =>
    {
        readBackoffs.Add(wait.TotalMilliseconds);
        return Task.CompletedTask;
    });
Assert(lateRead == 9 && lateReadCalls == 4 && readBackoffs.SequenceEqual(new double[] { 300, 1000, 3000 }),
    "fourth read recovers with bounded incremental backoff and no input replay");

// Phase 3: retries are authorized ONLY for read-only scheduler queries.
int readCalls = 0;
int readAdvisories = 0;
int readResult = await SchedulerReadOnlyRetry.RunAsync<int>(ct =>
{
    readCalls++;
    return readCalls == 1
        ? Task.FromException<int>(new TimeoutException("transient mock"))
        : Task.FromResult(7);
}, CancellationToken.None, _ => readAdvisories++,
    (_, _) => Task.CompletedTask);
Assert(readResult == 7 && readCalls == 2 && readAdvisories == 1,
    "transient read-only query gets exactly one automatic retry");

int unsafeCalls = 0;
try
{
    await SchedulerReadOnlyRetry.RunAsync<int>(ct =>
    {
        unsafeCalls++;
        return Task.FromException<int>(new InvalidOperationException("state mismatch"));
    }, CancellationToken.None, delay: (_, _) => Task.CompletedTask);
    throw new Exception("unsafe data mismatch should have failed closed");
}
catch (InvalidOperationException ex) when (ex.Message == "state mismatch") { }
Assert(unsafeCalls == 1, "verified state mismatch never gets a retry");

int forbiddenHttpCalls = 0;
try
{
    await SchedulerReadOnlyRetry.RunAsync<int>(ct =>
    {
        forbiddenHttpCalls++;
        return Task.FromException<int>(new HttpRequestException(
            "unauthorized", null, System.Net.HttpStatusCode.Unauthorized));
    }, CancellationToken.None, delay: (_, _) => Task.CompletedTask);
    throw new Exception("401 should not retry");
}
catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized) { }
Assert(forbiddenHttpCalls == 1 && SchedulerReadOnlyRetry.IsTransient(
        new HttpRequestException("503", null, System.Net.HttpStatusCode.ServiceUnavailable)),
    "HTTP auth failures fail closed while temporary 503 is eligible");

int exhausted = 0;
try
{
    await SchedulerReadOnlyRetry.RunAsync<int>(ct =>
    {
        exhausted++;
        return Task.FromException<int>(new IOException("read unavailable"));
    }, CancellationToken.None, delay: (_, _) => Task.CompletedTask);
    throw new Exception("read retry overflow");
}
catch (IOException) { }
Assert(exhausted == 4, "read-only retry budget is at most four attempts");

using (var stopCts = new CancellationTokenSource())
{
    int beforeCancel = 0;
    stopCts.Cancel();
    try
    {
        await SchedulerReadOnlyRetry.RunAsync<int>(ct =>
        {
            beforeCancel++;
            return Task.FromResult(0);
        }, stopCts.Token);
        throw new Exception("cancelled query started");
    }
    catch (OperationCanceledException) { }
    Assert(beforeCancel == 0, "F10 cancellation blocks queries before the first attempt");
}
using (var stopCts = new CancellationTokenSource())
{
    int callsBeforeDelayCancel = 0;
    try
    {
        await SchedulerReadOnlyRetry.RunAsync<int>(ct =>
        {
            callsBeforeDelayCancel++;
            return Task.FromException<int>(new TimeoutException());
        }, stopCts.Token, delay: (_, ct) =>
        {
            stopCts.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });
        throw new Exception("cancelled delay did not stop");
    }
    catch (OperationCanceledException) { }
    Assert(callsBeforeDelayCancel == 1,
        "F10 during retry delay prevents replay of read-only query");
}

string recoveryResumeSource = File.ReadAllText(Path.Combine(
    Directory.GetCurrentDirectory(), "source/FishingAutomation/MainForm.SchedulerResume.cs"));
Assert(recoveryResumeSource.Contains("SchedulerReadOnlyRetry.RunAsync(") &&
       recoveryResumeSource.Contains("CaptureForMultiAlteringAsync(") &&
       recoveryResumeSource.Contains("MultiAlteringRecentResume.VerifyAsync("),
    "read-only retry is attached to resume preflight without bypassing queue verification");
Assert(schedulerRunner.Contains("MarkVerifiedBoundary(\"crafting_input_released\")") &&
       schedulerRunner.Contains("MarkVerifiedBoundary(\"altering_resume_user_verified\")"),
    "verified handoff and explicit resume consent are observed as checkpoints only");

string recoveryDir = Path.Combine(Path.GetTempPath(),
    "mabiauto-readonly-recovery-" + Guid.NewGuid().ToString("N"));
try
{
    DateTimeOffset tm = new(2026, 10, 15, 1, 0, 0, TimeSpan.Zero);
    var recoveryMonitor = new SchedulerRunMonitor(
        Path.Combine(recoveryDir, "state.json"), () => tm);
    Assert(recoveryMonitor.TryStart(true, true, false), "recovery snapshot starts empty");
    recoveryMonitor.MarkVerifiedBoundary("crafting_input_released");
    using (var snapshot = JsonDocument.Parse(File.ReadAllText(
        Path.Combine(recoveryDir, "state.json"))))
    {
        Assert(snapshot.RootElement.GetProperty("lastVerifiedBoundary").GetString() ==
                   "crafting_input_released" &&
               !snapshot.RootElement.GetProperty("automaticGameActionRetry").GetBoolean() &&
               snapshot.RootElement.GetProperty("resumeRequiresUserConfirmation").GetBoolean(),
            "verified boundary records evidence only, never authorizes automated game replay");
    }
    recoveryMonitor.RequestStop();
    recoveryMonitor.MarkVerifiedBoundary("altering_resume_user_verified");
    using (var snapshot = JsonDocument.Parse(File.ReadAllText(
        Path.Combine(recoveryDir, "state.json"))))
        Assert(snapshot.RootElement.GetProperty("lastVerifiedBoundary").GetString() ==
                   "crafting_input_released",
            "F10 stop prevents adding any further verified boundaries");
    recoveryMonitor.Finish("cancelled");
    var fresh = new SchedulerRunMonitor(Path.Combine(recoveryDir, "state.json"), () => tm);
    Assert(fresh.TryStart(false, true, false), "stale checkpoint is not an auto-resume");
    using (var snapshot = JsonDocument.Parse(File.ReadAllText(
        Path.Combine(recoveryDir, "state.json"))))
        Assert(snapshot.RootElement.GetProperty("lastVerifiedBoundary").GetString() == "none",
            "new run cannot inherit any old checkpoint authority");
    fresh.Finish("completed");
}
finally
{
    try { Directory.Delete(recoveryDir, recursive: true); } catch (IOException) { }
}

// Phase 5: local-only performance metrics, bounded retention and no game action.
string perfDir = Path.Combine(Path.GetTempPath(),
    "mabiauto-scheduler-perf-" + Guid.NewGuid().ToString("N"));
try
{
    DateTimeOffset at = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);
    string statePath = Path.Combine(perfDir, "scheduler-runtime.json");
    string journalPath = Path.Combine(perfDir, "scheduler-performance.json");
    var tracker = new SchedulerRunMonitor(statePath, () => at);
    Assert(tracker.TryStart(false, true, false), "metrics run starts with no live game input");
    at = at.AddSeconds(3);
    tracker.Advance("resume_selection");
    at = at.AddSeconds(6);
    tracker.Advance("altering");

    // No new progress event: snapshot I/O is throttled to 30 seconds.
    using (var before = JsonDocument.Parse(File.ReadAllText(statePath)))
    {
        string oldHeartbeat = before.RootElement.GetProperty("uiHeartbeatUtc").GetString()!;
        at = at.AddSeconds(20);
        tracker.Observe(TimeSpan.FromMinutes(15));
        using var unchanged = JsonDocument.Parse(File.ReadAllText(statePath));
        Assert(unchanged.RootElement.GetProperty("uiHeartbeatUtc").GetString() == oldHeartbeat,
            "unchanged scheduler snapshot avoids redundant disk writes under 30 seconds");
    }
    at = at.AddSeconds(10);
    tracker.Observe(TimeSpan.FromMinutes(15));
    using (var updated = JsonDocument.Parse(File.ReadAllText(statePath)))
        Assert(updated.RootElement.GetProperty("phaseElapsedMilliseconds")
               .GetProperty("altering").GetInt64() == 30000,
            "snapshot includes accumulated live phase time after 30-second throttle");

    at = at.AddSeconds(90);
    tracker.Finish("completed");
    var perf = tracker.LastRun!;
    Assert(perf.Outcome == "completed" && perf.TotalMilliseconds == 129000 &&
           perf.PhaseMilliseconds["preparing"] == 3000 &&
           perf.PhaseMilliseconds["resume_selection"] == 6000 &&
           perf.PhaseMilliseconds["altering"] == 120000,
        "phase statistics measure observed time, never game success");
    Assert(tracker.LastRunSummary.Contains("가공") &&
           tracker.LastRunSummary.Contains("결과=completed"),
        "finished scheduler provides a compact local diagnostics summary");
    using (var saved = JsonDocument.Parse(File.ReadAllText(journalPath)))
    {
        Assert(saved.RootElement.GetArrayLength() == 1 &&
               saved.RootElement[0].GetProperty("outcome").GetString() == "completed",
            "one completed run is written to the local-only performance journal");
    }

    Assert(tracker.TryStart(true, false, false), "new run starts only after old run finishes");
    at = at.AddSeconds(1);
    tracker.Advance("crafting");
    at = at.AddSeconds(4);
    tracker.RequestStop();
    at = at.AddSeconds(2);
    tracker.Finish("completed");
    Assert(tracker.LastRun!.Outcome == "cancelled" &&
           tracker.LastRun.PhaseMilliseconds["crafting"] == 4000 &&
           tracker.LastRun.PhaseMilliseconds["stopping"] == 2000,
        "late worker completion after F10 stays cancelled in performance history");

    // A malformed stats file must not prevent normal scheduler completion.
    File.WriteAllText(journalPath, "{damaged performance file");
    Assert(tracker.TryStart(false, true, false),
        "corrupt telemetry does not affect scheduler start gate");
    at = at.AddSeconds(2);
    tracker.Finish("failed");
    using (var repaired = JsonDocument.Parse(File.ReadAllText(journalPath)))
        Assert(repaired.RootElement.GetArrayLength() == 1 &&
               repaired.RootElement[0].GetProperty("outcome").GetString() == "failed",
            "corrupt local history safely resets to a new bounded record");

    // Bound disk use regardless of the number of historical completed runs.
    for (int n = 0; n < 35; n++)
    {
        Assert(tracker.TryStart(true, false, false),
            "repeat scheduler run bookkeeping does not block new requested run");
        at = at.AddSeconds(1);
        tracker.Finish("completed");
    }
    using (var retained = JsonDocument.Parse(File.ReadAllText(journalPath)))
        Assert(retained.RootElement.GetArrayLength() == 30,
            "performance journal retains at most 30 compact outcomes");
    string savedText = File.ReadAllText(journalPath);
    Assert(!savedText.Contains("characterName", StringComparison.OrdinalIgnoreCase) &&
           !savedText.Contains("recipe", StringComparison.OrdinalIgnoreCase) &&
           !savedText.Contains("token", StringComparison.OrdinalIgnoreCase),
        "performance stats never include recipe, character or token material");

    // The existing journal and snapshot cannot trigger recovery or game input.
    string monitorCode = File.ReadAllText(Path.Combine(
        Directory.GetCurrentDirectory(), "source/FishingAutomation/SchedulerRunMonitor.cs"));
    Assert(monitorCode.Contains("SchedulerPerformanceJournal.Append(") &&
           monitorCode.Contains("automaticRestart = false") &&
           monitorCode.Contains("automaticGameActionRetry = false"),
        "performance journal remains separate from scheduler recovery and game control");
}
finally
{
    try { Directory.Delete(perfDir, recursive: true); } catch (IOException) { }
}

// Live V3.2.19, 2026-10-16 12:36:46 KST: five Completed jobs
// in the wood facility were misclassified as a stall after 133 seconds.
// Deferral lasts only until the next GUARDED manager attempt, not forever.
DateTimeOffset woodClock = new(2026, 10, 16, 0, 0, 0, TimeSpan.Zero);
var woodWatch = new MultiAlteringWaitWatchdog(
    TimeSpan.FromSeconds(120), () => woodClock);
var woodReady = Enumerable.Repeat(WoodWork(0, true), 5).ToArray();
woodWatch.Observe("목재 가공 시설", woodReady);
woodClock = woodClock.AddSeconds(133);
woodWatch.Observe("목재 가공 시설", woodReady, deferTimeout: true);
bool woodNoProgressRejected = false;
try { woodWatch.Observe("목재 가공 시설", woodReady); }
catch (InvalidOperationException ex)
{
    woodNoProgressRejected = ex.Message.Contains("목재 가공 시설") &&
        ex.Message.Contains("완료 5건") && ex.Message.Contains("133초");
}
Assert(woodNoProgressRejected,
    "wood: one deferred receipt turn retains the original 120s deadline");

// The real coordinator gets a single guarded manager opportunity after
// 133 active seconds. Completion is a simulated verified manager result;
// unchanged jobs plus a no-op MUST still stop at the original deadline.
foreach (bool managerCompletes in new[] { true, false })
{
    DateTimeOffset readyClock = new(2026, 10, 16, 0, 0, 0, TimeSpan.Zero);
    DateTimeOffset initialClock = readyClock;
    int readyReads = 0;
    int managerCalls = 0;
    bool readyStopped = false;
    try
    {
        await new MultiAlteringCoordinator(now: () => readyClock).RunAsync(
            new[] { new AlteringPlan("목재 가공 시설", "목재", 1, 1, false) },
            (_, _, _) =>
            {
                managerCalls++;
                if (managerCalls > 2)
                    throw new Exception("Unbounded completed wood-lane retries");
                return Task.FromResult(managerCompletes && managerCalls == 2);
            },
            _ =>
            {
                // The first manager yielded, then another activity aged the
                // unchanged five completed works to 133 active seconds.
                if (++readyReads == 5) readyClock = initialClock.AddSeconds(133);
                return Task.FromResult<IReadOnlyList<AlteringWork>>(woodReady);
            },
            (_, _) => throw new Exception("Completed lane must not wait for timer"),
            CancellationToken.None);
    }
    catch (InvalidOperationException ex) when (
        ex.Message.Contains("다중가공 시설별 정체 감지") &&
        ex.Message.Contains("목재 가공 시설"))
    {
        readyStopped = true;
    }
    Assert(readyReads >= 5 && managerCalls == 2 &&
           readyStopped == !managerCompletes,
        managerCompletes
            ? "wood: completed five-slot lane permits one guarded completion"
            : "wood: unchanged five slots fail closed after manager no-op");
}

// Partial completion must never permit any receipt: the running job's
// frozen timer still triggers the original watchdog before manager input.
DateTimeOffset mixedWoodClock = new(2026, 10, 16, 0, 0, 0, TimeSpan.Zero);
int mixedWoodManagerCalls = 0;
bool mixedWoodStopped = false;
try
{
    await new MultiAlteringCoordinator(now: () => mixedWoodClock).RunAsync(
        new[] { new AlteringPlan("목재 가공 시설", "목재", 1, 1, false) },
        (_, _, _) =>
        {
            mixedWoodManagerCalls++;
            return Task.FromResult(true);
        },
        _ => Task.FromResult<IReadOnlyList<AlteringWork>>(
            woodReady.Concat(new[] { WoodWork(500) }).ToArray()),
        (_, _) =>
        {
            mixedWoodClock = mixedWoodClock.AddSeconds(133);
            return Task.CompletedTask;
        },
        CancellationToken.None);
}
catch (InvalidOperationException ex) when (
    ex.Message.Contains("다중가공 시설별 정체 감지") &&
    ex.Message.Contains("목재 가공 시설"))
{
    mixedWoodStopped = true;
}
Assert(mixedWoodStopped && mixedWoodManagerCalls == 0,
    "wood: mixed completed/running lane stops before manager input");

// V3.3.03: a frozen wood lane must not prevent a healthy metal lane
// from reaching its guarded callback. Queue recovery must be read, not assumed.
foreach (bool recoverWood in new[] { false, true })
{
    DateTimeOffset clock = new(2026, 11, 8, 0, 0, 0, TimeSpan.Zero);
    var start = clock;
    var wood = new AlteringPlan("목재 가공 시설", "목재", 1, 1, false);
    var metal = new AlteringPlan("금속 가공 시설", "철괴", 1, 1, false);
    int woodCalls = 0, metalCalls = 0;
    bool allStalled = false;
    var messages = new List<string>();
    var runner = new MultiAlteringCoordinator(now: () => clock);
    runner.Log += messages.Add;
    try
    {
        await runner.RunAsync(new[] { wood, metal }, (plan, _, _) =>
        {
            if (plan.FacilityName == wood.FacilityName)
            {
                woodCalls++;
                Assert(recoverWood && (clock - start).TotalSeconds >= 240,
                    "stalled lane receives no callback until its live works recover");
            }
            else metalCalls++;
            return Task.FromResult(true);
        }, _ =>
        {
            double elapsed = (clock - start).TotalSeconds;
            long woodSeconds = recoverWood && elapsed >= 180 ? Math.Max(0, 240 - (long)elapsed) : 500;
            long metalSeconds = Math.Max(0, 180 - (long)elapsed);
            return Task.FromResult<IReadOnlyList<AlteringWork>>(new[] {
                new AlteringWork("목재", wood.FacilityName, woodSeconds == 0 ? "Completed" : "InProgress", woodSeconds == 0, woodSeconds),
                new AlteringWork("철괴", metal.FacilityName, metalSeconds == 0 ? "Completed" : "InProgress", metalSeconds == 0, metalSeconds)
            });
        }, (_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            clock += TimeSpan.FromSeconds(60);
            if ((clock - start).TotalMinutes > 10) throw new Exception("unbounded stall recovery loop");
            return Task.CompletedTask;
        }, CancellationToken.None);
    }
    catch (InvalidOperationException ex) when (ex.Message.Contains("다중가공 시설별 정체 감지"))
    {
        allStalled = true;
    }
    Assert(metalCalls == 1 && woodCalls == (recoverWood ? 1 : 0) && allStalled == !recoverWood,
        "healthy independent facility completes despite another frozen lane");
    Assert(messages.Any(x => x.Contains("[시설 보류]")) &&
           (!recoverWood || messages.Any(x => x.Contains("[시설 재확인]"))),
        "stall hold and observed recovery are visible in runtime logs");
}

Console.WriteLine("Combined scheduler regressions passed.");
