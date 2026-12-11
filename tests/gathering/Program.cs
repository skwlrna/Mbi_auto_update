using FishingAutomation;

try
{
int checks=0;
void Check(bool ok,string label) { if(!ok) throw new Exception(label); checks++; Console.WriteLine("PASS " + label); }
var log = new AppLog(Path.Combine(AppContext.BaseDirectory,"gathering-test.log"), 1000000);

// A verified ESC->world empty-bottle HOLD releases only a proven idle
// gathering work ticket; it never claims an output increase or lets an
// uncertain attempt be replayed.
var bottleFence = new LifeSkillWorkFence();
var bottleTicket = bottleFence.Begin("gather:우유");
bottleFence.ConfirmSafeGatheringDeferral(bottleTicket, 12, 12);
var bottleAgain = bottleFence.Begin("gather:우유");
bool invalidDeferral = false;
try { bottleFence.ConfirmSafeGatheringDeferral(bottleAgain, 12, 11); }
catch (InvalidOperationException) { invalidDeferral = true; }
Check(invalidDeferral, "empty bottle cannot defer when inventory decreased");
bottleFence.MarkUncertain(bottleAgain, "unverified_field");
bool uncertainStillBlocked = false;
try { bottleFence.Begin("gather:우유"); }
catch (InvalidOperationException) { uncertainStillBlocked = true; }
var bottleMetrics = bottleFence.OutcomeSnapshot().Single(x => x.Kind == LifeSkillWorkKind.Gathering);
Check(uncertainStillBlocked && bottleMetrics.OutputVerified == 0 &&
      bottleMetrics.Uncertain == 1 && bottleMetrics.InFlight == 0,
    "safe empty-bottle deferral allows one future retry but never masks an uncertain attempt");

var outcomeJournal = new LifeSkillRecoveryJournal();
Check(outcomeJournal.OutcomeSnapshot().CompletedReadRecoveryRate is null,
    "V3.2.37 cannot invent a CLI read recovery rate without concluded attempts");
outcomeJournal.Note(LifeSkillStage.Gathering, "inventory",
    LifeSkillRecoveryDecisionPolicy.ForReadFailure(new TimeoutException(), 0));
Check(outcomeJournal.OutcomeSnapshot().CompletedReadRecoveryRate is null,
    "V3.2.37 a pending read-only retry is excluded from recovery success denominator");
outcomeJournal.Note(LifeSkillStage.Gathering, "inventory",
    new LifeSkillRecoveryDecision("transient_read_recovered",
        LifeSkillRecoveryDisposition.ContinueAfterVerifiedRead));
outcomeJournal.Note(LifeSkillStage.Altering, "works",
    LifeSkillRecoveryDecisionPolicy.ForReadFailure(new IOException(), 0));
outcomeJournal.Note(LifeSkillStage.Altering, "works",
    LifeSkillRecoveryDecisionPolicy.ForReadFailure(new IOException(), 1));
outcomeJournal.Note(LifeSkillStage.Crafting, "craft",
    LifeSkillRecoveryDecisionPolicy.ForUncertainAction());
var outcome = outcomeJournal.OutcomeSnapshot();
Check(outcome.ReadRetryAttempts == 2 &&
      outcome.VerifiedReadRecoveries == 1 &&
      outcome.ExhaustedReadRetries == 1 &&
      outcome.CompletedReadRecoveryRate == 0.5 &&
      outcome.UncertainActions == 1,
    "V3.2.37 CLI retry success counts only verified reads, never crafting actions");
outcomeJournal.Note(LifeSkillStage.Crafting, "craft",
    LifeSkillRecoveryDecisionPolicy.ForUncertainAction());
Check(outcomeJournal.OutcomeSnapshot().SameSessionRepeatedObservations == 1 &&
      outcomeJournal.OutcomeSnapshot().UncertainActions == 2,
    "V3.2.37 repeated uncertain actions are not mistaken for recovered operations");
for(int i=0;i<30;i++)
    outcomeJournal.Note(LifeSkillStage.Altering, "tag"+i,
        LifeSkillRecoveryDecisionPolicy.ForIncident(new InvalidDataException()));
outcome = outcomeJournal.OutcomeSnapshot();
Check(outcomeJournal.Snapshot().Count == 24 &&
      outcome.DistinctPatterns == 24 &&
      outcome.ReadRetryAttempts == 2 &&
      outcome.VerifiedReadRecoveries == 1 &&
      outcome.ExhaustedReadRetries == 1 &&
      outcome.TotalObservations == 36 &&
      outcome.CompletedReadRecoveryRate == 0.5,
    "V3.2.37 cumulative read metrics survive bounded pattern eviction");
var outcomeManager = new LifeSkillManagerState(recoveryDelay: (_, _) => Task.CompletedTask);
outcomeManager.BeginStage(LifeSkillStage.Gathering, "outcome");
int outcomeReads = 0;
_ = await outcomeManager.ReadWithRecoveryAsync(
    LifeSkillStage.Gathering, "activity",
    _ => {
        if(++outcomeReads == 1) throw new TimeoutException();
        return Task.FromResult("fresh");
    }, CancellationToken.None);
outcomeManager.RecordUncertainAction(LifeSkillStage.Crafting, "craft");
Check(outcomeReads == 2 &&
      outcomeManager.RecoveryOutcomeSnapshot().VerifiedReadRecoveries == 1 &&
      outcomeManager.RecoveryOutcomeSnapshot().UncertainActions == 1 &&
      outcomeManager.RecoveryOutcomeSnapshot().CompletedReadRecoveryRate == 1,
    "V3.2.37 verified CLI recovery is independent of an uncertain craft");
var outcomeDir=Path.Combine(Path.GetTempPath(),
    "mabiauto-v3237-"+Guid.NewGuid().ToString("N"));
try {
    var outcomePath=await MultiAlteringIncidentSnapshot.CaptureAsync(
        Array.Empty<AlteringPlan>(), nameof(TimeoutException),
        _ => Task.FromResult<IReadOnlyList<AlteringRecipe>>(Array.Empty<AlteringRecipe>()),
        _ => Task.FromResult<IReadOnlyList<AlteringWork>>(Array.Empty<AlteringWork>()),
        outcomeDir, CancellationToken.None,
        recoveryMetrics: outcomeJournal.OutcomeSnapshot());
    using var document=System.Text.Json.JsonDocument.Parse(File.ReadAllText(outcomePath));
    var metric=document.RootElement.GetProperty("recovery").GetProperty("metrics");
    Check(metric.GetProperty("completedReadRecoveryRate").GetDouble() == 0.5 &&
          metric.GetProperty("uncertainActions").GetInt64() == 2 &&
          !metric.GetProperty("gameRepairRateAvailable").GetBoolean(),
       "V3.2.37 local F9 report cannot claim live-game repair verification");
} finally {
    if(Directory.Exists(outcomeDir)) Directory.Delete(outcomeDir, recursive: true);
}

int launches=0;
foreach(bool zeroWing in new[]{true,false})
{
    var cli=new MabinogiMobileCli(log,zeroWing,(_,_) => { launches++; return Task.FromResult(new CliProcessOutput(0,"{}","")); });
    foreach(string command in new[]{"execute_gathering","execute_altering","execute_crafting","stop_action","get_gatherable_items extra","get_inventory;execute_gathering"})
        Check((await cli.QueryAsync(command)).State=="blocked","paid and action commands cannot launch: " + command);
}
Check(launches==0,"no action runner launched regardless of ZeroWingMode");
var response=MabinogiMobileCli.Parse("get_gatherable_items",new(0,"{\"items\":[{\"DisplayName\":\"상급 통나무+\",\"ToolOk\":true},{\"DisplayName\":\"철 광석\",\"ToolOk\":false}]}",""));
var catalog=GatheringQueries.ParseCatalog(response);
Check(catalog[0].DisplayName=="상급 통나무+" && !catalog[1].ToolOk,"catalog preserves exact plus names and unavailable tools");
try { GatheringQueries.ParseCatalog(MabinogiMobileCli.Parse("get_gatherable_items",new(0,"{\"items\":[{\"DisplayName\":\"철 광석\",\"ToolOk\":\"true\"}]}",""))); throw new Exception("bad tool data accepted"); }
catch(InvalidOperationException) { checks++; }
try { GatheringQueries.ParseWeight(MabinogiMobileCli.Parse("get_inventory",new(0,"{\"CurrentInventoryWeightAsDecimal\":1,\"MaxInventoryWeightAsDecimal\":0}",""))); throw new Exception("unknown capacity accepted"); }
catch(InvalidDataException) { Check(true,"unavailable bag capacity never treated as empty bag"); }
try { GatheringQueries.ParseActivity(MabinogiMobileCli.Parse("get_activity",new(0,"{}",""))); throw new Exception("missing activity accepted"); }
catch(InvalidDataException ex) { Check(ex.Message.Contains("$.Interaction", StringComparison.Ordinal), "missing activity fails closed with exact $.Interaction path"); }

// Exact safe-idle CLI fixture is also used for post-update schema regressions.
string validActivityPayload = "{\"IsDead\":false,\"IsReviving\":false,\"IsInCombat\":false,\"IsAutoPlaying\":false,\"IsAutoTraveling\":false,\"IsDialoguePlaying\":false,\"IsWaitingForSelection\":false,\"Dungeon\":{\"State\":\"NotInDungeon\"},\"Battlefield\":{\"IsInBattleField\":false},\"Tutorial\":{\"IsPlaying\":false},\"Scenario\":{\"IsInScenario\":false},\"Performance\":{\"IsPlaying\":false},\"Mode\":{\"IsPlayingMiniGame\":false,\"IsHousingEditMode\":false,\"MainButtonState\":\"Compass\"},\"Interaction\":{\"HasTarget\":false,\"AvailableInteractionType\":\"None\",\"LastRunningInteractionType\":\"None\"}}";
int activityRejects = 0, itemRejects = 0, weightRejects = 0;
var loadingCli = new MabinogiMobileCli(log, true, (command, ct) =>
{
    ct.ThrowIfCancellationRequested();
    if (command == "get_activity")
    {
        activityRejects++;
        if (activityRejects <= 2)
            return Task.FromResult(new CliProcessOutput(0, "{\"status\":\"rejected\",\"reason\":\"loading\"}", ""));
        return Task.FromResult(new CliProcessOutput(0,
            validActivityPayload, ""));
    }
    if (command == "get_items")
    {
        itemRejects++;
        if (itemRejects <= 2)
            return Task.FromResult(new CliProcessOutput(0, "{\"status\":\"rejected\",\"reason\":\"loading\"}", ""));
        return Task.FromResult(new CliProcessOutput(0,
            "[{\"DisplayName\":\"철 광석\",\"Count\":42,\"Location\":\"inventory\"}]", ""));
    }
    if (command == "get_inventory")
    {
        weightRejects++;
        if (weightRejects <= 2)
            return Task.FromResult(new CliProcessOutput(0, "{\"status\":\"rejected\",\"reason\":\"loading\"}", ""));
        return Task.FromResult(new CliProcessOutput(0,
            "{\"CurrentInventoryWeightAsDecimal\":1,\"MaxInventoryWeightAsDecimal\":100}", ""));
    }
    throw new Exception("unexpected loading retry command: " + command);
});
var loadingData = new GatheringCliData(loadingCli);
Check((await loadingData.ActivityAsync(default)).IsSafeField && activityRejects == 3,
    "gathering retries transient get_activity loading rejection");

// 2026-11-05 16:57 V3.2.89: a successful get_activity transport can still
// return an incomplete schema. Do not infer false/idle, leak raw values or
// authorize a K/Space input. Report the exact missing field path.
void CheckRejectedActivity(string json, string schemaPath, string label)
{
    try
    {
        _ = GatheringQueries.ParseActivity(MabinogiMobileCli.Parse(
            "get_activity", new(0, json, "")));
        throw new Exception("incomplete or changed activity schema accepted: " + label);
    }
    catch (InvalidDataException ex)
    {
        Check(ex.Message.Contains(schemaPath, StringComparison.Ordinal) &&
              ex.Message.Contains("입력 차단", StringComparison.Ordinal) &&
              !ex.Message.Contains("HID\\", StringComparison.Ordinal),
            label + " (field path only; no payload)");
    }
}
var activityWithoutMode = System.Text.Json.Nodes.JsonNode.Parse(validActivityPayload)!.AsObject();
activityWithoutMode.Remove("Mode");
CheckRejectedActivity(activityWithoutMode.ToJsonString(), "$.Mode",
    "post-update missing Mode cannot authorize managed K");
var activityWithoutInteraction = System.Text.Json.Nodes.JsonNode.Parse(validActivityPayload)!.AsObject();
activityWithoutInteraction.Remove("Interaction");
CheckRejectedActivity(activityWithoutInteraction.ToJsonString(), "$.Interaction",
    "post-update missing Interaction cannot be treated as idle");
var activityWithoutButton = System.Text.Json.Nodes.JsonNode.Parse(validActivityPayload)!.AsObject();
activityWithoutButton["Mode"]!.AsObject().Remove("MainButtonState");
CheckRejectedActivity(activityWithoutButton.ToJsonString(), "$.Mode.MainButtonState",
    "post-update missing nested main-button state is diagnosed");
var activityWithoutDungeon = System.Text.Json.Nodes.JsonNode.Parse(validActivityPayload)!.AsObject();
activityWithoutDungeon["Dungeon"]!.AsObject().Remove("State");
CheckRejectedActivity(activityWithoutDungeon.ToJsonString(), "$.Dungeon.State",
    "post-update missing nested dungeon state fails closed");
var activityWrongCombatType = System.Text.Json.Nodes.JsonNode.Parse(validActivityPayload)!.AsObject();
activityWrongCombatType["IsInCombat"] = "false";
CheckRejectedActivity(activityWrongCombatType.ToJsonString(), "$.IsInCombat",
    "post-update changed Boolean to text fails closed");
var activityWithoutRunningAction = System.Text.Json.Nodes.JsonNode.Parse(validActivityPayload)!.AsObject();
activityWithoutRunningAction["Interaction"]!.AsObject().Remove("LastRunningInteractionType");
CheckRejectedActivity(activityWithoutRunningAction.ToJsonString(),
    "$.Interaction.LastRunningInteractionType",
    "missing running interaction cannot authorize action");
Check(GatheringQueries.ParseActivity(MabinogiMobileCli.Parse(
        "get_activity", new(0, validActivityPayload, ""))).IsSafeField,
    "unchanged complete get_activity schema remains accepted");

// 2026-11-05 game update: IsReviving was entirely absent in four
// get_activity samples. Only THIS flag is now optional; no missing values
// become false. The F9 managed predicate already ignores stale IsReviving.
var postUpdateShape = System.Text.Json.Nodes.JsonNode.Parse(validActivityPayload)!.AsObject();
postUpdateShape.Remove("IsReviving");
postUpdateShape["IsResurrecting"] = true; // unverified alias is never used
postUpdateShape["Mode"]!.AsObject()["IsReviving"] = true; // unverified relocation
postUpdateShape["PlayerAuthToken"] = "PRIVATE_DO_NOT_LOG";
postUpdateShape["IsCharacterName"] = "PRIVATE_DO_NOT_LOG";
postUpdateShape["Odd\\nSecretKey"] = "PRIVATE_DO_NOT_LOG";
var incidentResponse = MabinogiMobileCli.Parse(
    "get_activity", new(0, postUpdateShape.ToJsonString(), ""));
Check(incidentResponse.Success, "2026-11-05 real post-update shape has connected CLI status");
var postUpdateActivity = GatheringQueries.ParseActivity(incidentResponse);
Check(postUpdateActivity.IsReviving is null &&
      !postUpdateActivity.IsDead && !postUpdateActivity.IsInCombat,
    "missing IsReviving remains null/unknown, never falsely set to false");
Check(GatheringSafetyPolicy.IsSafeField(postUpdateActivity) &&
      AlteringTravelActivityPolicy.IsManagedSafeIdle(postUpdateActivity),
    "F9 can use other verified status fields without IsReviving");
using (var schemaJson = System.Text.Json.JsonDocument.Parse(postUpdateShape.ToJsonString()))
{
    var shape = GatheringQueries.DescribeActivitySchema(schemaJson.RootElement);
    Check(shape.Contains("IsReviving:missing", StringComparison.Ordinal) &&
          shape.Contains("IsDead:Boolean", StringComparison.Ordinal) &&
          shape.Contains("IsResurrecting:Boolean", StringComparison.Ordinal) &&
          shape.Contains("+후보[IsReviving:Boolean]", StringComparison.Ordinal) &&
          shape.Contains("Interaction{", StringComparison.Ordinal),
        "diagnostic still distinguishes optional absent field without guessing aliases");
    Check(!shape.Contains("PRIVATE_DO_NOT_LOG", StringComparison.Ordinal) &&
          !shape.Contains("PlayerAuthToken", StringComparison.Ordinal) &&
          !shape.Contains("IsCharacterName", StringComparison.Ordinal) &&
          !shape.Contains("Odd", StringComparison.Ordinal),
        "bounded schema diagnostic never exposes account keys or values");
}
var revivingTrue = System.Text.Json.Nodes.JsonNode.Parse(validActivityPayload)!.AsObject();
revivingTrue["IsReviving"] = true;
var observedReviving = GatheringQueries.ParseActivity(MabinogiMobileCli.Parse(
    "get_activity", new(0, revivingTrue.ToJsonString(), "")));
Check(observedReviving.IsReviving is true && !observedReviving.IsSafeField,
    "when IsReviving is present and true the known value is preserved");
var observedFalse = GatheringQueries.ParseActivity(MabinogiMobileCli.Parse(
    "get_activity", new(0, validActivityPayload, "")));
Check(observedFalse.IsReviving is false,
    "when IsReviving is present and false the known value is preserved");
var combatDuringGathering = System.Text.Json.Nodes.JsonNode.Parse(postUpdateShape.ToJsonString())!.AsObject();
combatDuringGathering["IsInCombat"] = true;
var combat = GatheringQueries.ParseActivity(MabinogiMobileCli.Parse(
    "get_activity", new(0, combatDuringGathering.ToJsonString(), "")));
Check(GatheringSafetyPolicy.ShouldWaitForCombat(combat) &&
      !AlteringTravelActivityPolicy.IsManagedSafeIdle(combat),
    "combat still prevents F9 input and makes gathering wait");
var deadWithoutReviving = System.Text.Json.Nodes.JsonNode.Parse(postUpdateShape.ToJsonString())!.AsObject();
deadWithoutReviving["IsDead"] = true;
var dead = GatheringQueries.ParseActivity(MabinogiMobileCli.Parse(
    "get_activity", new(0, deadWithoutReviving.ToJsonString(), "")));
Check(!GatheringSafetyPolicy.IsSafeField(dead) &&
      !AlteringTravelActivityPolicy.IsManagedSafeIdle(dead),
    "death remains unsafe even when IsReviving is missing");
var travelingWithoutReviving = System.Text.Json.Nodes.JsonNode.Parse(postUpdateShape.ToJsonString())!.AsObject();
travelingWithoutReviving["IsAutoTraveling"] = true;
var moving = GatheringQueries.ParseActivity(MabinogiMobileCli.Parse(
    "get_activity", new(0, travelingWithoutReviving.ToJsonString(), "")));
Check(!AlteringTravelActivityPolicy.IsManagedSafeIdle(moving),
    "auto travel still blocks F9 managed input when IsReviving is missing");
var incidentSecond = System.Text.Json.Nodes.JsonNode.Parse(validActivityPayload)!.AsObject();
incidentSecond["IsReviving"] = "false";
CheckRejectedActivity(incidentSecond.ToJsonString(), "$.IsReviving",
    "post-update string-typed IsReviving also fails closed");
var incidentNested = System.Text.Json.Nodes.JsonNode.Parse(validActivityPayload)!.AsObject();
incidentNested["Mode"]!.AsObject().Remove("MainButtonState");
try
{
    _ = GatheringQueries.ParseActivity(MabinogiMobileCli.Parse(
        "get_activity", new(0, incidentNested.ToJsonString(), "")));
    throw new Exception("missing nested status falsely allowed");
}
catch (InvalidDataException ex)
{
    Check(ex.Message.Contains("$.Mode.MainButtonState", StringComparison.Ordinal) &&
          ex.Message.Contains("MainButtonState:missing", StringComparison.Ordinal),
        "nested status mismatch also emits safe bounded structure");
}


Check(await loadingData.ItemCountAsync("철 광석", default) == 42 && itemRejects == 3,
    "gathering retries transient get_items loading rejection");
Check((await loadingData.WeightAsync(default)).Maximum == 100 && weightRejects == 3,
    "gathering retries transient get_inventory loading rejection");
// V3.2.92 2026-11-05 20:31 real 800x1000 herb screenshot:
// 산뜻 버섯 exact row label/icon near (280,930) were invisible to the
// previous y=145..845 OCR crop. Expand ONLY the verified search area;
// scanning is not permission to click a hardcoded last-row coordinate.
var herbSearchRoi = LifeSkillListLayout.VerifiedListSearchRoi;
Check(herbSearchRoi == new System.Drawing.Rectangle(150, 145, 630, 835) &&
      herbSearchRoi.Contains(new System.Drawing.Point(280, 930)) &&
      herbSearchRoi.Contains(new System.Drawing.Point(280, 955)) &&
      !new System.Drawing.Rectangle(150,145,630,700).Contains(new System.Drawing.Point(280,930)),
    "2026-11-05 20:31 산뜻 버섯 bottom-row OCR included; legacy y845 crop excluded it");
Check(!herbSearchRoi.Contains(new System.Drawing.Point(280, 990)) &&
      !herbSearchRoi.Contains(new System.Drawing.Point(130, 930)) &&
      !LifeSkillListLayout.TryFixedRowPoint("약초 채집", "산뜻 버섯", out _) &&
      !LifeSkillListLayout.NeverScroll("약초 채집"),
    "herb bottom-row still uses bounded scroll and exact OCR not guessed coordinates");
Check(GatheringNavigationPolicy.IsStableFirstRow(
        new System.Drawing.Rectangle(264,925,115,28),
        new System.Drawing.Rectangle(267,927,115,28)) &&
      !GatheringNavigationPolicy.IsStableFirstRow(
        new System.Drawing.Rectangle(264,925,115,28),
        new System.Drawing.Rectangle(267,825,115,28)),
    "bottom-row requires two stable independent text boxes, not a shifted adjacent row");
Check(GatheringNavigationPolicy.IsStableFirstRow(
        new System.Drawing.Rectangle(176,620,465,66),
        new System.Drawing.Rectangle(181,624,465,66)),
    "first gathering row tolerates normal OCR/header jitter");
Check(!GatheringNavigationPolicy.IsStableFirstRow(
        new System.Drawing.Rectangle(176,620,465,66),
        new System.Drawing.Rectangle(176,700,465,66)),
    "first gathering row rejects a different vertical row");
Check(!GatheringNavigationPolicy.IsStableFirstRow(
        new System.Drawing.Rectangle(176,620,465,66),
        new System.Drawing.Rectangle(310,620,300,66)),
    "first gathering row rejects a large horizontal/layout change");
Check(GatheringNavigationPolicy.IsSameLifeSkillRow(
        new System.Drawing.Rectangle(265,590,115,20),
        new System.Drawing.Rectangle(238,612,155,20)),
    "15:47 life-skill row regression: exact OCR boxes may stop overlapping while remaining on the same row");
Check(!GatheringNavigationPolicy.IsSameLifeSkillRow(
        new System.Drawing.Rectangle(265,590,115,20),
        new System.Drawing.Rectangle(238,660,155,20)),
    "life-skill row final check rejects a different vertical row");
Check(LifeSkillProfilePolicy.IsConfirmed(true, false, 0, 0),
    "profile opens from stable stat OCR without visual fallback");
Check(LifeSkillProfilePolicy.IsConfirmed(false, true, 0.24, 0.02),
    "profile accepts bottom life-skill label plus large body transition when stat OCR misses");
Check(LifeSkillProfilePolicy.IsConfirmed(false, false, 0.36, 0.12),
    "profile accepts strong fixed-screen transition when all profile OCR misses");
Check(!LifeSkillProfilePolicy.MayRetryToggle(0.20, 0.10),
    "C toggle is never retried after a meaningful profile-like screen transition");
Check(LifeSkillProfilePolicy.MayRetryToggle(0.01, 0.01),
    "C may retry only when both profile regions remain effectively unchanged");
Check(LifeSkillStopPolicy.IsStoppedAfterSpace(false, false, false, false),
    "post-Space completion requires idle CLI and no visible Stop icon");
Check(!LifeSkillStopPolicy.IsStoppedAfterSpace(false, false, false, true),
    "13:14 regression: CLI flags idle while the real Stop icon is still visible");
var staleStopButton = new GatheringActivity(
    false, false, false, false, false, false, false,
    "NotInDungeon", false, false, false, false, false, false,
    "Stop", false, "None", "None");
Check(LifeSkillStopPolicy.IsStoppedAfterSpace(staleStopButton, false),
    "post-Space completion ignores stale MainButtonState ONLY when Stop UI is absent");
Check(!LifeSkillStopPolicy.IsStoppedAfterSpace(staleStopButton, true),
    "stale CLI stop with visible Stop UI must not authorize the next material");

// Incident 2026-11-05 01:35:59: 576/576 water bottles obtained, but the
// onscreen Stop control temporarily disagreed with CLI MainButtonState.
// This is a no-input WAIT, not a terminal exception or permission to advance.
var transientStopMismatch = staleStopButton with { MainButtonState = "Compass" };
Check(LifeSkillStopPolicy.DecideStopInput(true, transientStopMismatch.MainButtonState) ==
      LifeSkillStopInputDecision.AwaitCliStop,
    "2026-11-05 576/576 Stop UI + CLI Compass defers Space rather than failing immediately");
Check(!LifeSkillStopPolicy.IsStoppedAfterSpace(transientStopMismatch, true),
    "2026-11-05 visible Stop while CLI idle must not allow the next F9 batch");
Check(LifeSkillStopPolicy.DecideStopInput(true, staleStopButton.MainButtonState) ==
      LifeSkillStopInputDecision.VerifiedStop,
    "CLI Stop becoming ready with visible Stop allows only a freshly reverified stop attempt");
Check(LifeSkillStopPolicy.DecideStopInput(false, "Stop") ==
      LifeSkillStopInputDecision.NoVisibleStop,
    "stale CLI Stop without a visible Stop button must never send Space");
Check(LifeSkillStopPolicy.DecideStopInput(true, null) ==
      LifeSkillStopInputDecision.AwaitCliStop,
    "missing CLI MainButton cannot authorize a stop input");
Check(LifeSkillStopPolicy.IsStoppedAfterSpace(transientStopMismatch, false),
    "2026-11-05 final idle field with absent Stop UI allows inventory verification");
Check(!LifeSkillStopPolicy.IsStoppedAfterSpace(
        transientStopMismatch with { MainButtonState = "Stop", LastRunningInteractionType = "Gathering" }, false),
    "even after Stop UI disappears, active CLI gathering blocks F9 continuation");
Check(!LifeSkillStopPolicy.IsStoppedAfterSpace(true, false, false, false),
    "post-Space completion rejects active gathering");
Check(!LifeSkillStopPolicy.IsStoppedAfterSpace(false, true, false, false),
    "post-Space completion rejects active travel");
Check(!LifeSkillStopPolicy.IsStoppedAfterSpace(false, false, true, false),
    "post-Space completion rejects active fishing");
Check(LifeSkillStopPolicy.CanAttemptBoundedStop(0, 2, true),
    "2026-11-18 deferred initial Space does not consume the first actual stop input");
Check(LifeSkillStopPolicy.CanAttemptBoundedStop(1, 2, true),
    "2026-11-18 first actual Space may be retried once after verified persistent Stop");
Check(!LifeSkillStopPolicy.CanAttemptBoundedStop(2, 2, true),
    "2026-11-18 never send a third stop Space");
Check(!LifeSkillStopPolicy.CanAttemptBoundedStop(1, 1, true),
    "2026-11-18 one Stop observation is not enough for retry");
Check(!LifeSkillStopPolicy.CanAttemptBoundedStop(1, 2, false),
    "2026-11-18 honor cooldown before a second actual stop Space");

var revivingField = new GatheringActivity(
    false, true, false, false, false, false, false,
    "NotInDungeon", false, false, false, false, false, false,
    "Compass", false, "None", "Talk");
Check(GatheringSafetyPolicy.IsSafeField(revivingField),
    "Reviving=true is ignored by gathering safety policy");
Check(GatheringSafetyPolicy.IsSafeField(revivingField with { HasTarget = true }),
    "Reviving=true never becomes a gathering blocker because of target state");
Check(!GatheringSafetyPolicy.IsSafeField(revivingField with { IsDead = true }),
    "real death remains a hard gathering safety gate even though Reviving is ignored");
var combatField = FakeWorld.Idle with { IsInCombat = true };
Check(GatheringSafetyPolicy.IsSafeField(combatField) &&
      GatheringSafetyPolicy.ShouldWaitForCombat(combatField),
    "combat is a wait state rather than an unsafe gathering failure");

Check(LifeSkillListLayout.TryFixedRowPoint("추수", "밀", out var harvestWheat) &&
      harvestWheat == new System.Drawing.Point(400, 488) &&
      LifeSkillListLayout.TryFixedRowPoint("추수", "쌀", out var harvestRice) &&
      harvestRice == new System.Drawing.Point(400, 753) &&
      LifeSkillListLayout.TryFixedRowPoint("추수", "귀리", out var harvestOat) &&
      harvestOat == new System.Drawing.Point(400, 842),
    "harvest uses user-confirmed one-page fixed rows including rice");
Check(LifeSkillListLayout.TryFixedRowPoint("양털 깎기", "양털", out var woolFirst) &&
      woolFirst == new System.Drawing.Point(400, 488) &&
      LifeSkillListLayout.TryFixedRowPoint("양털 깎기", "특급 양털", out var woolLast) &&
      woolLast == new System.Drawing.Point(400, 930),
    "wool uses fixed one-page row geometry without scrolling");
Check(LifeSkillListLayout.NeverScroll("추수") &&
      LifeSkillListLayout.NeverScroll("양털 깎기") &&
      !LifeSkillListLayout.NeverScroll("나무 베기"),
    "only confirmed one-page categories disable scrolling");
Check(LifeSkillListLayout.SafeDragStart == new System.Drawing.Point(580, 760) &&
      LifeSkillListLayout.SafeDragEnd == new System.Drawing.Point(580, 350) &&
      LifeSkillListLayout.SafeDragStart.X < 640 &&
      LifeSkillListLayout.SafeDragEnd.X < 640,
    "scrolling categories keep drag points safely inside the life-skill modal");
// Replays the 2026-10-21 nest-not-visible failure without issuing any game input.
Check(LifeSkillListLayout.NeedsNestTopReset("일상 채집", "둥지") &&
      LifeSkillListLayout.MaxNestTopResetSwipes > 0 &&
      LifeSkillListLayout.MaxNestTopResetSwipes <= 4 &&
      LifeSkillListLayout.SafeDragEnd.Y < LifeSkillListLayout.SafeDragStart.Y,
    "nest first-row recovery permits only a bounded upward-list reset");
Check(!LifeSkillListLayout.NeedsNestTopReset("일상 채집", "물") &&
      !LifeSkillListLayout.NeedsNestTopReset("나무 베기", "둥지") &&
      !LifeSkillListLayout.NeedsNestTopReset("추수", "밀"),
    "other materials and fixed one-page categories cannot invoke nest reset");
long bulkOwned = 0;
int bulkStarts = 0;
int bulkWaits = 0;
long seenTargetTotal = -1;
var bulk = new LifeSkillBulkGatheringAutomation(
    _ => Task.FromResult(bulkOwned),
    _ =>
    {
        bulkStarts++;
        return Task.CompletedTask;
    },
    (before, targetTotal, _) =>
    {
        bulkWaits++;
        seenTargetTotal = targetTotal;
        bulkOwned = targetTotal + 110;
        return Task.FromResult(true);
    });
await bulk.RunAsync(new GatheringPlan("통나무", 340), default);
Check(bulkStarts == 1 && bulkWaits == 1 && seenTargetTotal == 340 && bulkOwned == 450,
    "life-skill bulk gathering stops the active 100-action cycle when requested material target is reached");

// The 23:49 live error continued gaining inventory at the old 30m boundary.
Check(LifeSkillGatheringTimeoutPolicy.Evaluate(TimeSpan.FromMinutes(31),
    TimeSpan.FromMinutes(30), true) == LifeSkillGatheringTimeoutStatus.None,
    "gathering continues beyond 30m when inventory just increased");
Check(LifeSkillGatheringTimeoutPolicy.Evaluate(TimeSpan.FromHours(2),
    TimeSpan.FromHours(2) - TimeSpan.FromMinutes(4), true) ==
    LifeSkillGatheringTimeoutStatus.None,
    "two-hour processing remains allowed with verified progress");
Check(LifeSkillGatheringTimeoutPolicy.Evaluate(TimeSpan.FromMinutes(35) - TimeSpan.FromSeconds(1),
    TimeSpan.FromMinutes(30), true) == LifeSkillGatheringTimeoutStatus.None &&
    LifeSkillGatheringTimeoutPolicy.Evaluate(TimeSpan.FromMinutes(35),
    TimeSpan.FromMinutes(30), true) == LifeSkillGatheringTimeoutStatus.Stalled,
    "after any gain, exactly five minutes without progress triggers safe stop");
Check(LifeSkillGatheringTimeoutPolicy.Evaluate(TimeSpan.FromMinutes(30) - TimeSpan.FromSeconds(1),
    TimeSpan.Zero, false) == LifeSkillGatheringTimeoutStatus.None &&
    LifeSkillGatheringTimeoutPolicy.Evaluate(TimeSpan.FromMinutes(30),
    TimeSpan.Zero, false) == LifeSkillGatheringTimeoutStatus.NoProgress,
    "never-progressed cycle retains the 30m no-gain bound");
Check(LifeSkillGatheringTimeoutPolicy.Evaluate(TimeSpan.FromHours(6) - TimeSpan.FromSeconds(1),
    TimeSpan.FromHours(6) - TimeSpan.FromSeconds(20), true) ==
    LifeSkillGatheringTimeoutStatus.None &&
    LifeSkillGatheringTimeoutPolicy.Evaluate(TimeSpan.FromHours(6),
    TimeSpan.FromHours(6) - TimeSpan.FromSeconds(1), true) ==
    LifeSkillGatheringTimeoutStatus.HardLimit,
    "the hard six-hour ceiling still stops a cycle with fresh inventory gains");
try
{
    LifeSkillGatheringTimeoutPolicy.Evaluate(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(11), true);
    throw new Exception("future-dated progress accepted");
}
catch (ArgumentOutOfRangeException) { Check(true, "invalid progress timestamps are rejected"); }

// Capacity policy is based on fresh get_inventory values, never guessed unit weight.
var bagUnder = GatheringWeightPolicy.Read(79.9m, 100m);
var bagWarn = GatheringWeightPolicy.Read(80m, 100m);
var bagBelowLimit = GatheringWeightPolicy.Read(89.99m, 100m);
var bagAtLimit = GatheringWeightPolicy.Read(90m, 100m);
Check(!bagUnder.ShouldWarn && !bagUnder.MustStop &&
      bagWarn.ShouldWarn && !bagWarn.MustStop &&
      !bagBelowLimit.MustStop && bagAtLimit.MustStop &&
      bagAtLimit.RemainingToSafetyLimit == 0m &&
      bagBelowLimit.RemainingToSafetyLimit == 0.01m,
    "capacity rule warns at 80%, stops at 90%, never rounds up before comparing");
try { GatheringWeightPolicy.Read(-1m, 100m); throw new Exception("negative bag weight accepted"); }
catch(InvalidDataException) { Check(true, "negative bag weight is rejected"); }
try { GatheringWeightPolicy.Read(1m, 0m); throw new Exception("unknown bag maximum accepted"); }
catch(InvalidDataException) { Check(true, "missing capacity is rejected"); }
Check(GatheringWeightPolicy.Read(101m, 100m).MustStop,
    "overfilled bag is stopped rather than treated as free space");

// A read-only state observation never establishes packet ID or screen row identity.
var stableIdle = FakeWorld.Idle;
Check(GatheringStartCliGuard.IsStableSafeToStart(stableIdle, stableIdle, false),
    "two fresh matching safe CLI samples may precede guarded screen flow");
Check(!GatheringStartCliGuard.IsStableSafeToStart(
        stableIdle, stableIdle with { IsAutoTraveling = true }, false),
    "new travel between CLI samples blocks start without screen input");
Check(!GatheringStartCliGuard.IsStableSafeToStart(
        stableIdle, stableIdle with { IsInCombat = true }, false),
    "combat in final CLI sample blocks start");
Check(!GatheringStartCliGuard.IsStableSafeToStart(
        stableIdle, stableIdle with { IsDialoguePlaying = true }, false),
    "dialogue in final CLI sample blocks start");
Check(!GatheringStartCliGuard.IsStableSafeToStart(
        stableIdle, stableIdle with { IsAutoPlaying = true }, false),
    "auto-play state changing between reads is unknown, not permission");
Check(!GatheringStartCliGuard.IsStableSafeToStart(
        stableIdle with { MainButtonState = "Stop" },
        stableIdle with { MainButtonState = "Stop" }, false),
    "CLI Stop flag alone cannot authorize starting another material");
Check(GatheringStartCliGuard.IsStableSafeToStart(
        stableIdle with { MainButtonState = "Stop" },
        stableIdle with { MainButtonState = "Stop" }, true),
    "stale CLI Stop allowed only after existing independent visual Stop-absence proof");

var plan=new GatheringPlan("철 광석",5);
try { (plan with {SourceRecipe=new AlteringPlan("금속 가공 시설","철괴(철 광석)",1,3,true)}).Validate(); throw new Exception("paid source accepted"); }
catch(InvalidDataException){Check(true,"source recipe cannot enable paid altering button");}
var success=new FakeWorld();
await new GatheringAutomation(success,success,(_,_)=>Task.CompletedTask).RunAsync(plan,default);
Check(success.Starts==1 && success.Stops==1 && success.Owned==106,"target counts new inventory only and stops after target");

var lateTravelBeforeClick = new FakeWorld { UnsafeOnActivityRead = 3 };
try
{
    await new GatheringAutomation(lateTravelBeforeClick, lateTravelBeforeClick,
        (_, _) => Task.CompletedTask).RunAsync(plan, default);
    throw new Exception("late auto-travel was not blocked");
}
catch (InvalidOperationException)
{
    Check(lateTravelBeforeClick.Starts == 0 && lateTravelBeforeClick.Stops == 0 &&
          lateTravelBeforeClick.ActivityReads >= 3,
        "travel appearing in the second preflight CLI sample prevents all screen input");
}
var silentComplete=new FakeWorld{SilentCompleteOnStart=true};
await new GatheringAutomation(silentComplete,silentComplete,(_,_)=>Task.CompletedTask).RunAsync(plan,default);
Check(silentComplete.Starts==1 && silentComplete.Owned==105 && !silentComplete.State.IsGathering && !silentComplete.State.IsAutoTraveling,
    "inventory target completion succeeds even when activity never exposes gathering/travel");

var revivingStartWorld = new FakeWorld { State = revivingField };
await new GatheringAutomation(revivingStartWorld,revivingStartWorld,(_,_)=>Task.CompletedTask).RunAsync(plan,default);
Check(revivingStartWorld.Starts==1 && revivingStartWorld.Owned>=105,
    "Reviving flag does not block gathering start or completion");

var combatBeforeStart = new FakeWorld { PreStartCombatPolls = 2 };
await new GatheringAutomation(combatBeforeStart,combatBeforeStart,(_,_)=>Task.CompletedTask).RunAsync(plan,default);
Check(combatBeforeStart.Starts==1 && combatBeforeStart.Owned>=105,
    "combat before gathering start waits without input and starts after combat ends");

var combatDuringGather = new FakeWorld { PostStartCombatPolls = 2 };
await new GatheringAutomation(combatDuringGather,combatDuringGather,(_,_)=>Task.CompletedTask).RunAsync(plan,default);
Check(combatDuringGather.Starts==1 && combatDuringGather.Stops==1 && combatDuringGather.Owned>=105,
    "combat during gathering waits and resumes the same gathering flow afterward");

// V3.2.34: a field-combat loop cannot silently keep a gather session alive forever.
var v3234CombatLocked = new FakeWorld { PreStartCombatPolls =
    LifeSkillLongRunCombatPolicy.MaximumConsecutivePolls + 1 };
bool v3234CombatStopped = false;
try
{
    await new GatheringAutomation(v3234CombatLocked, v3234CombatLocked,
        (_, _) => Task.CompletedTask).RunAsync(plan, default);
}
catch (InvalidOperationException e)
{
    v3234CombatStopped = e.Message.Contains("장시간 정체", StringComparison.Ordinal);
}
Check(v3234CombatStopped && v3234CombatLocked.Starts == 0 &&
      v3234CombatLocked.Stops == 0,
    "long-lived pre-start combat safely aborts without start or stop input");

// Even with a fast diagnostic-only poller, thousands of unchanged inventory
// samples must not dispatch thousands of WinForms log updates.
var v3234Quiet = new FakeWorld { Gain = 0 };
var v3234QuietLog = new List<string>();
var v3234QuietRun = new GatheringAutomation(v3234Quiet, v3234Quiet,
    (_, _) => Task.CompletedTask, noProgressLimit: 75);
v3234QuietRun.Log += v3234QuietLog.Add;
bool v3234NoProgressStopped = false;
try { await v3234QuietRun.RunAsync(plan, default); }
catch (InvalidOperationException) { v3234NoProgressStopped = true; }
Check(v3234NoProgressStopped && v3234Quiet.Starts == 1 &&
      v3234QuietLog.Count(x => x.Contains("정체 관측", StringComparison.Ordinal)) == 1,
    "unchanged gathering inventory is rate-limited without altering safe-stop threshold");

var staleStopNoIcon = new FakeWorld { State = FakeWorld.Idle with { MainButtonState = "Stop", IsAutoPlaying = true } };
await new GatheringAutomation(staleStopNoIcon,staleStopNoIcon,(_,_)=>Task.CompletedTask).RunAsync(plan,default);
Check(staleStopNoIcon.Starts == 1 && staleStopNoIcon.Owned >= 105,
    "next material starts when CLI Stop lingers but two visual checks show no Stop UI");
var liveStopIcon = new FakeWorld { State = FakeWorld.Idle with { MainButtonState = "Stop", IsAutoPlaying = true }, StopVisible = true };
try { await new GatheringAutomation(liveStopIcon,liveStopIcon,(_,_)=>Task.CompletedTask).RunAsync(plan,default); throw new Exception("live Stop icon incorrectly ignored"); }
catch (InvalidOperationException) { Check(liveStopIcon.Starts == 0, "next material blocked while Stop icon is still shown"); }

var autoPlayingField = new FakeWorld { State = FakeWorld.Idle with { IsAutoPlaying = true } };
await new GatheringAutomation(autoPlayingField,autoPlayingField,(_,_)=>Task.CompletedTask).RunAsync(plan,default);
Check(autoPlayingField.Starts==1 && autoPlayingField.Owned>=105,
    "IsAutoPlaying alone is allowed in safe field gathering state");

var battlefieldFlagField = new FakeWorld { State = FakeWorld.Idle with { IsInBattlefield = true } };
await new GatheringAutomation(battlefieldFlagField,battlefieldFlagField,(_,_)=>Task.CompletedTask).RunAsync(plan,default);
Check(battlefieldFlagField.Starts==1 && battlefieldFlagField.Owned>=105,
    "Battlefield flag alone is allowed when all real hazard flags are clear");
foreach(var world in new[]{new FakeWorld {Tool=false},new FakeWorld{Full=true},new FakeWorld{State=FakeWorld.Idle with {IsDialoguePlaying=true}},new FakeWorld{State=FakeWorld.Idle with {IsAutoTraveling=true}}})
{
    try{await new GatheringAutomation(world,world).RunAsync(plan,default);throw new Exception("unsafe start accepted");}
    catch(InvalidOperationException){Check(world.Starts==0,"unavailable tool/full bag/unsafe state cannot start");}
}
// When the weight limit is already reached, do not issue any screen input.
var nearFull = new FakeWorld { BagWeight = 90m };
try
{
    await new GatheringAutomation(nearFull, nearFull).RunAsync(plan, default);
    throw new Exception("90% bag incorrectly accepted before start");
}
catch (GatheringBagCapacityException e)
{
    Check(nearFull.Starts == 0 && nearFull.Stops == 0 &&
          e.RemainingQuantity == plan.TargetQuantity,
          "90% bag capacity blocks new gather input with remaining target");
}
// While gathering, the same 90% limit takes the existing guarded Stop route.
var duringGather = new FakeWorld { BagWeight = 88m, PerGainWeight = 1m };
var bagMessages = new List<string>();
var weightLimited = new GatheringAutomation(duringGather, duringGather,
    (_, _) => Task.CompletedTask);
weightLimited.Log += bagMessages.Add;
try
{
    await weightLimited.RunAsync(plan, default);
    throw new Exception("bag limit not enforced during gathering");
}
catch (GatheringBagCapacityException e)
{
    Check(duringGather.Starts == 1 && duringGather.Stops == 1 &&
          duringGather.Owned == 102 && e.RemainingQuantity == 3 &&
          bagMessages.Any(x => x.Contains("자동 폐기/추가 채집 금지", StringComparison.Ordinal)),
          "90% reached mid-gather stops safely and reports remaining material");
}
// Hitting target before the weight check must still complete normally.
var targetJustReached = new FakeWorld { BagWeight = 88m, PerGainWeight = 1m };
await new GatheringAutomation(targetJustReached, targetJustReached,
    (_, _) => Task.CompletedTask).RunAsync(new GatheringPlan("철 광석", 2), default);
Check(targetJustReached.Starts == 1 && targetJustReached.Stops == 1 &&
      targetJustReached.Owned == 102,
      "target reached is not falsely marked as a bag-capacity failure");
var warnOnce = new FakeWorld { BagWeight = 81m, Gain = 1 };
var warnMessages = new List<string>();
var warnRun = new GatheringAutomation(warnOnce, warnOnce,
    (_, _) => Task.CompletedTask);
warnRun.Log += warnMessages.Add;
await warnRun.RunAsync(plan, default);
Check(warnMessages.Count(x => x.Contains("[가방 무게] 주의", StringComparison.Ordinal)) == 1,
    "80% bag weight warning is emitted once per gathering run");

var stalled=new FakeWorld{Gain=0};
try{await new GatheringAutomation(stalled,stalled,(_,_)=>Task.CompletedTask,3).RunAsync(plan,default);throw new Exception("stalled run accepted");}
catch(InvalidOperationException){Check(stalled.Starts==1 && stalled.Stops==1,"no progress stops without another start");}
var canceled=new FakeWorld{Gain=0};
using(var cts=new CancellationTokenSource())
{
    try{await new GatheringAutomation(canceled,canceled,(_,token)=>{cts.Cancel();token.ThrowIfCancellationRequested();return Task.CompletedTask;}).RunAsync(plan,cts.Token);throw new Exception("stop ignored");}
    catch(OperationCanceledException){Check(canceled.Stops==1,"F10-style cancellation still uses independent guarded stop token");}
}
var travel=new FakeWorld{Gain=0,TravelOnStart=true};
using(var cts=new CancellationTokenSource())
{
    try{await new GatheringAutomation(travel,travel,(_,token)=>{cts.Cancel();token.ThrowIfCancellationRequested();return Task.CompletedTask;}).RunAsync(plan,cts.Token);throw new Exception("travel stop ignored");}
    catch(OperationCanceledException){Check(travel.Stops==1 && !travel.State.IsAutoTraveling,"cancel during owned travel stops before later auto gathering");}
}
var cannotStop=new FakeWorld{IgnoreStop=true};
try{await new GatheringAutomation(cannotStop,cannotStop,(_,_)=>Task.CompletedTask).RunAsync(plan,default);throw new Exception("unconfirmed stop reported completion");}
catch(InvalidOperationException){Check(cannotStop.Stops==1,"completion requires confirmed stop");}
if(args.Contains("--live"))
{
    var cli=new MabinogiMobileCli(log);
    var data=new GatheringCliData(cli);
    var items=await data.CatalogAsync(default); Check(items.Count>0,"live free gathering catalog parsed");
    var activity=await data.ActivityAsync(default); Check(activity is not null,"live free activity parsed");
    var weight=await data.WeightAsync(default); Check(weight.Maximum>0,"live free bag weight parsed");
    Check(await data.ItemCountAsync("철 광석",default)>=0,"live free inventory quantity parsed");
}
// V3.3.30 standalone multigather: total-stock targets, ordered progression,
// already-satisfied entries, and no subsequent input after an uncertain material.
var stock = new MultiStockFakeWorld(new Dictionary<string, long> {
    ["철 광석"] = 100, ["석탄"] = 25, ["새초롱꽃"] = 10,
    ["통나무"] = 150, ["물"] = 0
});
var multiRun = new MultiGatheringCoordinator(stock, stock, (_, _) => Task.CompletedTask);
var observed = new List<(string Name, long Gain)>();
multiRun.Progress += (item, gained) => observed.Add((item, gained));
await multiRun.RunAsync(new[] {
    new MultiGatheringRequest("철 광석", 100),
    new MultiGatheringRequest("석탄", 80),
    new MultiGatheringRequest("새초롱꽃", 50),
    new MultiGatheringRequest("통나무", 160),
    new MultiGatheringRequest("물", 10)
}, CancellationToken.None);
Check(stock.Starts.SequenceEqual(new[] { "석탄", "새초롱꽃", "통나무", "물" }),
    "V3.3.30 five total-stock targets skip already owned materials in queue order");
Check(stock.Counts["철 광석"] == 100 && stock.Counts["석탄"] == 80 &&
      stock.Counts["새초롱꽃"] == 50 && stock.Counts["통나무"] == 160 &&
      stock.Counts["물"] == 10,
    "V3.3.30 queue requests only each remaining stock difference");
Check(observed.Count > 0 && observed[^1].Gain == 115,
    "V3.3.30 queue reports verified accumulated gained count, not total owned");
var blockedStock = new MultiStockFakeWorld(new Dictionary<string, long> {
    ["석탄"] = 5, ["통나무"] = 5, ["물"] = 5
}) { FailAt = "통나무" };
try {
    await new MultiGatheringCoordinator(blockedStock, blockedStock, (_, _) => Task.CompletedTask)
        .RunAsync(new[] {
            new MultiGatheringRequest("석탄", 10),
            new MultiGatheringRequest("통나무", 10),
            new MultiGatheringRequest("물", 10)
        }, CancellationToken.None);
    throw new Exception("V3.3.30 unsafe gather unexpectedly advanced");
}
catch (InvalidOperationException e) when (e.Message.Contains("테스트 실패")) {}
Check(blockedStock.Starts.SequenceEqual(new[] { "석탄", "통나무" }) &&
      blockedStock.Counts["물"] == 5,
    "V3.3.30 unsafe second item blocks all subsequent gather inputs");
var already = new MultiStockFakeWorld(new Dictionary<string, long> {
    ["석탄"] = 70
});
await new MultiGatheringCoordinator(already, already, (_, _) => Task.CompletedTask)
    .RunAsync(new[] { new MultiGatheringRequest("석탄", 50) }, CancellationToken.None);
Check(already.Starts.Count == 0,
    "V3.3.30 fully satisfied target performs no input");

Console.WriteLine($"PASS {checks} gathering checks");
}
catch(Exception ex){Console.Error.WriteLine(ex.Message);Environment.ExitCode=1;}

internal sealed class FakeWorld : IGatheringData, IGatheringScreen, IGatheringStopVisualProbe
{
    internal static GatheringActivity Idle => new(false,false,false,false,false,false,false,"NotInDungeon",false,false,false,false,false,false,"Compass",false,"None","None");
    internal GatheringActivity State=Idle;
    internal int Starts,Stops,Gain=2;
    internal int ActivityReads, UnsafeOnActivityRead=int.MaxValue;
    internal int PreStartCombatPolls,PostStartCombatPolls;
    internal long Owned=100;
    internal bool Tool=true,Full,IgnoreStop,TravelOnStart,SilentCompleteOnStart,StopVisible;
    internal decimal BagWeight=1m, BagMaximum=100m, PerGainWeight=0m;
    public Task<IReadOnlyList<GatherableItem>> CatalogAsync(CancellationToken ct){ct.ThrowIfCancellationRequested();return Task.FromResult<IReadOnlyList<GatherableItem>>(new[]{new GatherableItem("철 광석",Tool)});}
    public Task<GatheringActivity> ActivityAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ActivityReads++;
        if (Starts == 0 && ActivityReads >= UnsafeOnActivityRead)
            return Task.FromResult(State with { IsAutoTraveling = true });
        if(Starts==0 && PreStartCombatPolls>0)
        {
            PreStartCombatPolls--;
            return Task.FromResult(State with { IsInCombat=true });
        }
        if(Starts>0 && PostStartCombatPolls>0)
        {
            PostStartCombatPolls--;
            return Task.FromResult(State with { IsInCombat=true });
        }
        return Task.FromResult(State);
    }
    public Task<(decimal Current,decimal Maximum)> WeightAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult((Full ? BagMaximum : BagWeight + (Owned - 100) * PerGainWeight, BagMaximum));
    }
    public Task<long> ItemCountAsync(string name,CancellationToken ct){ct.ThrowIfCancellationRequested();if(State.IsGathering)Owned+=Gain;return Task.FromResult(Owned);}
    public Task StartAsync(GatheringPlan plan,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Starts++;
        if(SilentCompleteOnStart)
        {
            Owned+=plan.TargetQuantity;
            State=Idle;
        }
        else
            State=Idle with{MainButtonState="Stop",LastRunningInteractionType="Gathering",IsAutoTraveling=TravelOnStart};
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken ct){ct.ThrowIfCancellationRequested();Stops++;if(!IgnoreStop)State=Idle;return Task.CompletedTask;}
    public Task<bool> IsStopButtonVisibleAsync(CancellationToken ct){ct.ThrowIfCancellationRequested();return Task.FromResult(StopVisible);}
    public void Dispose(){}
}

// Deliberately mimics a no-combat, immediately completed direct 100-action cycle.
// The coordinator must not manufacture movement/Stop inputs of its own.
internal sealed class MultiStockFakeWorld : IGatheringData, IGatheringScreen, IGatheringStopVisualProbe
{
    internal readonly Dictionary<string, long> Counts;
    internal readonly List<string> Starts = new();
    internal string? FailAt;
    internal MultiStockFakeWorld(Dictionary<string, long> counts) => Counts = counts;
    public Task<IReadOnlyList<GatherableItem>> CatalogAsync(CancellationToken ct)
        => Task.FromResult<IReadOnlyList<GatherableItem>>(
            Counts.Keys.Select(name => new GatherableItem(name, true)).ToArray());
    public Task<GatheringActivity> ActivityAsync(CancellationToken ct)
        => Task.FromResult(FakeWorld.Idle);
    public Task<(decimal Current, decimal Maximum)> WeightAsync(CancellationToken ct)
        => Task.FromResult((1m, 100m));
    public Task<long> ItemCountAsync(string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Counts[name]);
    }
    public Task StartAsync(GatheringPlan plan, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Starts.Add(plan.DisplayName);
        if (plan.DisplayName == FailAt)
            throw new InvalidOperationException("테스트 실패: 채집 시작 미확정");
        Counts[plan.DisplayName] += plan.TargetQuantity;
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
    public Task<bool> IsStopButtonVisibleAsync(CancellationToken ct)
        => Task.FromResult(false);
    public void Dispose() { }
}
