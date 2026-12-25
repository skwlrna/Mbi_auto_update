using System.Drawing;
using FishingAutomation;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.IO.Compression;

try
{
    // This assembly is built from the actual application project. Do not link a
    // simplified screen file or replace screen implementation with FakeWorld.
    Assembly production = Assembly.Load("FishingAutomation");
    Type screen = production.GetType("DungeonVisionBot.AlteringScreen", throwOnError: true)!;
    Type directiveType = production.GetType("FishingAutomation.AlteringFacilityEntryDirective", true)!;
    Type entryPolicy = production.GetType("FishingAutomation.AlteringFacilityEntryPolicy", true)!;
    Type receiptPolicy = production.GetType("FishingAutomation.AlteringReceiptPolicy", true)!;
    Type cachePolicy = production.GetType("FishingAutomation.AlteringScreenOnsiteCachePolicy", true)!;
    Type remotePolicy = production.GetType("FishingAutomation.AlteringRemoteProcessGuard", true)!;
    Type identityPolicy = production.GetType("FishingAutomation.AlteringRecipeIdentityPolicy", true)!;
    Type travelPolicy = production.GetType("FishingAutomation.AlteringFacilityTravelConfirmPolicy", true)!;
    const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic |
                             BindingFlags.Instance | BindingFlags.Static;
    object automatic = Enum.Parse(directiveType, "Automatic");
    object fresh = Enum.Parse(directiveType, "FreshMoveRequired");
    object reuse = Enum.Parse(directiveType, "ReuseCoordinatorConfirmedOnsite");

    int checks = 0;
    void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("L2 FAILED: " + label);
        checks++;
        Console.WriteLine("PASS L2: " + label);
    }

    // New 35-case compiled F9 scene/action regression suite.
    SceneArbiterRegression.Run(Check);

    MethodInfo Method(Type owner, string name, int parameters)
    {
        var matches = owner.GetMethods(all).Where(m =>
            m.Name == name && m.GetParameters().Length == parameters).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException(
                $"Missing/ambiguous real method {owner.Name}.{name}/{parameters}: {matches.Length}");
        return matches[0];
    }

    bool CallBoolean(Type owner, string name, params object?[] parameters) =>
        (bool)(Method(owner, name, parameters.Length).Invoke(null, parameters)
            ?? throw new InvalidOperationException("Unexpected null boolean"));

    string? CallCache(string name, params object?[] parameters) =>
        (string?)Method(cachePolicy, name, parameters.Length).Invoke(null, parameters);

    // 2026-11-03 missing-bottle incident: water and milk must pause
    // before entering life-skill navigation, and their holds persist for
    // independent non-food facilities without a fabricated completion.
    {
        var catalog = production.GetType("FishingAutomation.LivingSkillGatheringCatalog", true)!;
        bool NeedsBottle(string name)
        {
            object?[] args = { name, null };
            bool mapped = (bool)Method(catalog, "TryResolveBulk", 2).Invoke(null, args)!;
            return mapped && (bool)args[1]!.GetType()
                .GetProperty("RequiresEmptyBottle")!.GetValue(args[1])!;
        }
        Check(NeedsBottle("우유") && NeedsBottle("물이 든 병") &&
              !NeedsBottle("달걀") && !NeedsBottle("동 광석"),
            "empty bottle requirement is limited to verified milk/well-water paths");

        var holdType = production.GetType("FishingAutomation.MaterialSupplyHold", true)!;
        var store = production.GetType("FishingAutomation.MultiAlteringBatchStore", true)!;
        bool Persist(string item, long needed, long owned, string category)
        {
            var evidence = Activator.CreateInstance(holdType, item, needed, owned, category)!;
            return (bool)Method(store, "CanPersistMaterialHold", 2)
                .Invoke(null, new object[] { "금속 가공 시설", evidence })!;
        }
        Check(Persist("빈 병", 1, 0, "missing_empty_bottle") &&
              !Persist("빈 병", 1, 1, "missing_empty_bottle") &&
              !Persist("동 광석", 1, 0, "missing_empty_bottle") &&
              !Persist("빈 병", 1, 0, "unverified_popup"),
            "only exact zero-stock empty-bottle hold can be persisted in other lanes");
    }

    {
        Type bulkScreen = production.GetType(
            "DungeonVisionBot.InventoryBulkGatheringScreen", true)!;
        Check(CallBoolean(bulkScreen, "CanExitEmptyBottlePopup",
                true, true, true) &&
              !CallBoolean(bulkScreen, "CanExitEmptyBottlePopup",
                true, false, true) &&
              !CallBoolean(bulkScreen, "CanExitEmptyBottlePopup",
                false, true, true) &&
              !CallBoolean(bulkScreen, "CanExitEmptyBottlePopup",
                true, true, false),
            "empty-bottle ESC is forbidden without two positive popup frames and outside idle CLI");

        Check(Method(bulkScreen, "HasEmptyBottleShortagePopupAsync", 2) is not null &&
              Method(bulkScreen, "IsLifeSkillOrProfileOpenAsync", 2) is not null &&
              Method(bulkScreen, "IsEmptyBottleRecoveryFieldAsync", 2) is not null &&
              Method(bulkScreen, "TryRecoverEmptyBottleShortageAsync", 1) is not null,
            "actual life-skill popup ESC recovery and world HUD confirmation compile into app");
    }

    // Inspect compiled IL of the REAL async state machines. Merely recording a
    // manager directive in a fake screen does not prove it reaches the actual
    // fixed-card, medicine, cached recipe, detail or receipt implementations.
    static IReadOnlyList<string> Calls(MethodInfo method)
    {
        MethodInfo bodyMethod = method.GetCustomAttribute<AsyncStateMachineAttribute>()?
            .StateMachineType.GetMethod("MoveNext",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? method;
        byte[] il = bodyMethod.GetMethodBody()?.GetILAsByteArray()
            ?? throw new InvalidOperationException("No IL for " + method.Name);
        var operations = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(OpCode))
            .Select(f => (OpCode)f.GetValue(null)!)
            .GroupBy(op => unchecked((ushort)op.Value))
            .ToDictionary(g => g.Key, g => g.First());
        var calls = new List<string>();
        int offset = 0;
        while (offset < il.Length)
        {
            ushort code = il[offset++];
            if (code == 0xfe) code = (ushort)(0xfe00 | il[offset++]);
            if (!operations.TryGetValue(code, out OpCode op))
                throw new InvalidOperationException($"Unknown IL opcode 0x{code:X4}");
            int operand = offset;
            int bytes = op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or
                    OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineBrTarget or OperandType.InlineField or
                    OperandType.InlineI or OperandType.InlineMethod or
                    OperandType.InlineSig or OperandType.InlineString or
                    OperandType.InlineTok or OperandType.InlineType or
                    OperandType.ShortInlineR => 4,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, offset),
                _ => throw new InvalidOperationException("Unhandled operand " + op.OperandType)
            };
            if (offset + bytes > il.Length)
                throw new InvalidOperationException("Truncated production IL");
            if (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj)
            {
                try
                {
                    int token = BitConverter.ToInt32(il, operand);
                    var target = bodyMethod.Module.ResolveMethod(token,
                        bodyMethod.DeclaringType?.GetGenericArguments(), bodyMethod.GetGenericArguments());
                    if (target != null)
                        calls.Add((target.DeclaringType?.Name ?? "") + "." + target.Name);
                }
                catch (ArgumentException)
                {
                    // Generic framework method tokens need not be resolved by
                    // this guard; all required production call targets are non-generic.
                }
            }
            offset += bytes;
        }
        return calls;
    }

    IReadOnlyList<string> ScreenCalls(string name, int parameters) =>
        Calls(Method(screen, name, parameters));

    bool Has(IReadOnlyList<string> calls, string target) =>
        calls.Any(s => s.EndsWith("." + target, StringComparison.Ordinal));
    int Count(IReadOnlyList<string> calls, string target) =>
        calls.Count(s => s.EndsWith("." + target, StringComparison.Ordinal));

    Check(screen.GetInterfaces().Any(t =>
        t.FullName == "FishingAutomation.IAlteringCoordinatorQueueScreen") &&
        screen.GetInterfaces().Any(t =>
            t.FullName == "FishingAutomation.IAlteringCoordinatorReceiptScreen"),
        "real application screen implements both manager-directed interfaces");

    // V3.1.70: inspect the real compiled bulk life-skill screen. The stable
    // row search must independently verify OCR + icon on TWO captures and
    // only then let StartLifeSkillHundredAsync click the second OCR center.
    // No separate third OCR run and never a guessed/fixed "굵은 나무" row.
    Type bulkLifeScreen = production.GetType(
        "DungeonVisionBot.InventoryBulkGatheringScreen", throwOnError: true)!;
    var bulkStart = Calls(Method(bulkLifeScreen, "StartLifeSkillHundredAsync", 2));
    var bulkFindStable = Calls(Method(bulkLifeScreen, "FindStableLifeSkillRowAsync", 2));
    Check(Has(bulkStart, "FindStableLifeSkillRowAsync") &&
          Has(bulkStart, "ClickFresh") &&
          !Has(bulkStart, "FindLifeSkillLabelAsync") &&
          !Has(bulkStart, "IsSameLifeSkillRow") &&
          !Has(bulkStart, "HasRowIconVisual"),
        "V3.1.70 actual bulk Start trusts two verified OCR/icon captures and has no third pass");
    Check(Count(bulkFindStable, "FindLifeSkillLabelAsync") == 2 &&
          Count(bulkFindStable, "HasRowIconVisual") >= 2 &&
          Has(bulkFindStable, "IsStableFirstRow"),
        "V3.1.70 actual bulk finder requires exact text, matched icon and stable OCR row in both frames");
    var bulkStartCalls = bulkStart.ToList();
    Check(bulkStartCalls.FindIndex(x => x.EndsWith(".FindStableLifeSkillRowAsync")) <
          bulkStartCalls.FindLastIndex(x => x.EndsWith(".ClickFresh")) &&
          bulkStartCalls.FindIndex(x => x.EndsWith(".FindStableLifeSkillRowAsync")) >= 0,
        "V3.1.70 real compiled second OCR row verification precedes dynamic ClickFresh");

    var selection = ScreenCalls("SelectRecipeAsync", 3);
    Check(Has(selection, "TrySelectFixedRecipeAsync") &&
          Has(selection, "TrySelectMedicineRecipeBySearchAsync") &&
          Has(selection, "ShouldVetoRecipeMoveButton"),
        "real recipe dispatcher reaches fixed cards, medicine search, cached visual veto");
    Check(!Has(selection, "TravelToFacilityAsync"),
        "recipe dispatcher cannot autonomously issue facility travel");

    var fixedRecipe = ScreenCalls("TrySelectFixedRecipeAsync", 3);
    Check(Count(fixedRecipe, "ShouldVetoRecipeMoveButton") >= 2 &&
          Has(fixedRecipe, "ShouldRetry") &&
          Has(fixedRecipe, "HasBottomConfirmationModal"),
        "real fixed recipe applies directive at first click and bounded retry");
    Check(!Has(fixedRecipe, "TravelToFacilityAsync"),
        "real fixed-card retry cannot authorize its own facility movement");

    // 2026-11-06 00:42 KST real screenshot: medicine first result is the
    // upper-left x=162..275/y=330..493 card, not the crafting y=613 card.
    Type recipeLayout = production.GetType("FishingAutomation.AlteringRecipeLayout", true)!;
    Type craftingLayout = production.GetType("FishingAutomation.CraftingHubLayout", true)!;
    Point medicineFirstResult = (Point)recipeLayout.GetField(
        "ProcessingSearchFirstResultPoint", all)!.GetValue(null)!;
    Point craftingFirstResult = (Point)craftingLayout.GetProperty(
        "ProductFirstResultPoint", all)!.GetValue(null)!;
    Check(medicineFirstResult == new Point(218, 412) &&
          craftingFirstResult == new Point(218, 613) &&
          medicineFirstResult != craftingFirstResult &&
          CallBoolean(recipeLayout, "IsSafeMedicineSearchGeometry"),
        "2026-11-06 medicine first search result uses observed card center; crafting unchanged");

    // 2026-11-07 13:42 live medicine incident: a recent-search chip
    // consumed the former text-input click and an unfiltered 4-card row
    // was treated as a successful search. OCR is not the authority here.
    using (var single = new Bitmap(800, 1000))
    using (var multi = new Bitmap(800, 1000))
    using (var openPopup = new Bitmap(800, 1000))
    {
        using (var g = Graphics.FromImage(single))
        {
            g.Clear(Color.Black);
            g.FillRectangle(Brushes.Orange, 196, 376, 30, 25);
            g.FillRectangle(Brushes.White, 195, 452, 49, 12);
        }
        using (var g = Graphics.FromImage(multi))
        {
            g.Clear(Color.Black);
            g.FillRectangle(Brushes.Orange, 196, 376, 30, 25);
            g.FillRectangle(Brushes.White, 195, 452, 49, 12);
            g.FillRectangle(Brushes.Cyan, 321, 376, 30, 25);
            g.FillRectangle(Brushes.White, 318, 452, 49, 12);
        }
        using (var g = Graphics.FromImage(openPopup))
        {
            g.Clear(Color.Black);
            g.FillRectangle(Brushes.LimeGreen, 500, 936, 130, 32);
        }

        bool SingleResult(Bitmap bitmap)
        {
            object?[] args = { bitmap, 0, 0 };
            return (bool)Method(screen, "HasSingleMedicineSearchResultVisual", 3)
                .Invoke(null, args)!;
        }
        Check(SingleResult(single) && !SingleResult(multi),
            "2026-11-07 medicine recent-query visual gate accepts one card and vetoes unfiltered multi-card list");
        Check(CallBoolean(screen, "IsMedicineSearchApplyPopupVisible", openPopup) &&
              !CallBoolean(screen, "IsMedicineSearchApplyPopupVisible", single),
            "medicine cannot click results while green Apply popup remains visible");
    }

    // V3.3.00: test the actual compiled crafting station pixel detector,
    // including false-positive rejection before any Space input is authorized.
    Type craftingScreen = production.GetType("DungeonVisionBot.CraftingScreen", true)!;
    Check(Has(Calls(Method(craftingScreen, "ReadQuestDeficitsAsync", 2)), "ReadQuestDeficitsOnceAsync"),
        "Food OCR retry wrapper reads same-batch quest before failing recognition");
    Check(Has(Calls(Method(craftingScreen, "ReadQuestDeficitsAsync", 2)), "ReadRegisteredFoodDeficitsAsync"),
        "Registered foods bypass the legacy OCR name retry wrapper");
    var registeredCalls = Calls(Method(craftingScreen, "ReadRegisteredFoodDeficitsAsync", 2)).ToList();
    Check(Has(registeredCalls, "ReadMaterialCountsAsync") &&
          Has(registeredCalls, "Deficits") && !Has(registeredCalls, "ReadLinesAsync") &&
          !Has(registeredCalls, "ReadDimLinesAsync"),
        "Production registered-food shortages and completion use full recipe CLI stock without material OCR");
    // Replay the real registered-food entry that failed at 14:35 on V3.3.10.
    // Cancel at the stock boundary: no game input or live CLI is necessary.
    {
        object probe = RuntimeHelpers.GetUninitializedObject(craftingScreen);
        var stages = new ProductionStageMachine("incident");
        craftingScreen.GetField("_stage", all)!.SetValue(probe, stages);
        craftingScreen.GetField("_data", all)!.SetValue(probe, new CraftingCliData(null!));
        craftingScreen.GetField("_materialCategory", all)!.SetValue(probe, CraftingCategory.Food);
        var plan = new CraftingPlan(CraftingCategory.Food, "가든 샐러드", 30, 1);
        craftingScreen.GetField("_registeredFoodPlan", all)!.SetValue(probe, plan);
        craftingScreen.GetField("_registeredFoodBatch", all)!.SetValue(probe,
            new[] { new CraftingFoodIngredient("양배추", 80) });
        stages.Move(ProductionStage.OpenHub, "hub");
        stages.Move(ProductionStage.Detail, "detail");
        stages.Move(ProductionStage.CreateQuest, "quest");
        async Task ReadCancelled()
        {
            try
            {
                await (Task)Method(craftingScreen, "ReadQuestDeficitsAsync", 2)
                    .Invoke(probe, new object[] { plan, new CancellationToken(true) })!;
                throw new InvalidOperationException("Expected cancelled stock read");
            }
            catch (OperationCanceledException) { }
        }
        await ReadCancelled();
        Check(stages.Current == ProductionStage.ReadQuest,
            "Registered food CLI entry records ReadQuest after quest creation before querying stock");
        stages.Move(ProductionStage.AcquireMaterial, "양배추");
        stages.Move(ProductionStage.Travel, "gather");
        stages.Move(ProductionStage.VerifyInventory, "stock");
        await ReadCancelled();
        Check(stages.Current == ProductionStage.ReadQuest,
            "Registered food rereads stock through ReadQuest after gathering");
        stages.Move(ProductionStage.ResolveIntermediate, "processing");
        await ReadCancelled();
        Check(stages.Current == ProductionStage.ReadQuest,
            "Registered food rereads stock through ReadQuest after intermediate processing");
        stages.Move(ProductionStage.Travel, "station");
        Check(stages.Current == ProductionStage.Travel,
            "Registered food completed shortage check allows station travel");
        stages.Reset();
        stages.Move(ProductionStage.OpenHub, "hub");
        stages.Move(ProductionStage.Detail, "detail");
        stages.Move(ProductionStage.Travel, "direct");
        craftingScreen.GetField("_directCraftPendingName", all)!.SetValue(probe, plan.DisplayName);
        await (Task)Method(craftingScreen, "ReadQuestDeficitsAsync", 2)
            .Invoke(probe, new object[] { plan, CancellationToken.None })!;
        Check(stages.Current == ProductionStage.Travel,
            "Direct food craft preserves Travel and does not enter quest material stages");
    }
    var readQuestCalls = Calls(Method(craftingScreen, "ReadQuestDeficitsOnceAsync", 2)).ToList();
    int inventoryGate = readQuestCalls.FindIndex(x => x.Contains("ReadMaterialCountAsync", StringComparison.Ordinal));
    int shortagePopup = readQuestCalls.FindIndex(x => x.Contains("OpenQuestPopupAsync", StringComparison.Ordinal));
    Check(inventoryGate >= 0 && shortagePopup > inventoryGate &&
          Has(readQuestCalls, "HasCraftActionLabelAsync") &&
          Has(readQuestCalls, "ClearQuestDeficits"),
          "Completed quest checks remaining inventory/ready detail before requiring shortage popup");
    Check(Has(Calls(Method(craftingScreen, "HasTwoFreshCraftReadyFramesAsync", 2)), "HasCraftActionLabelAsync") &&
          Has(Calls(Method(craftingScreen, "HasCraftActionLabelAsync", 2)), "FindCompactLabelAsync"),
          "Station arrival requires 제작하기 label as well as active button pixels");

    using var craftButtonVisible = new Bitmap(800, 1000);
    using (var g = Graphics.FromImage(craftButtonVisible))
        g.FillRectangle(new SolidBrush(Color.FromArgb(34, 155, 130)),
            new Rectangle(399, 927, 216, 46));
    using var craftButtonAbsent = new Bitmap(800, 1000);
    using var craftButtonTiny = new Bitmap(800, 1000);
    using (var g = Graphics.FromImage(craftButtonTiny))
        g.FillRectangle(new SolidBrush(Color.FromArgb(34, 155, 130)),
            new Rectangle(490, 939, 20, 10));
    using var craftWrongSize = new Bitmap(500, 700);
    Check(CallBoolean(craftingScreen, "HasCraftReadyActionVisual", craftButtonVisible) &&
          !CallBoolean(craftingScreen, "HasCraftReadyActionVisual", craftButtonAbsent) &&
          !CallBoolean(craftingScreen, "HasCraftReadyActionVisual", craftButtonTiny) &&
          !CallBoolean(craftingScreen, "HasCraftReadyActionVisual", craftWrongSize) &&
          Has(Calls(Method(craftingScreen, "HasTwoFreshCraftReadyFramesAsync", 2)), "HasCraftReadyWithStationTransition") &&
          Has(Calls(Method(craftingScreen, "FinishDirectCraftAsync", 3)), "HasTwoFreshCraftReadyFramesAsync") &&
          Has(Calls(Method(craftingScreen, "ReturnToStationAndCraftAsync", 3)), "HasTwoFreshCraftReadyFramesAsync"),
        "V3.3.00 food/item action uses fresh pixel proof without mandatory 제작하기 OCR");

    var medicine = ScreenCalls("TrySelectMedicineRecipeBySearchAsync", 3);
    Check(Has(medicine, "ShouldVetoRecipeMoveButton") &&
          Has(medicine, "HasBottomConfirmationModal") &&
          Has(medicine, "IsRecipeDetailStructureAsync"),
        "real medicine search guards directive, modal and detail before accepting selection");
    Check(!Has(medicine, "TravelToFacilityAsync"),
        "real medicine search cannot autonomously issue facility movement");
    Check(!Has(medicine, "IsNearMedicineFirstResult") &&
          Has(medicine, "MeasureVisualChangeRatio") &&
          Has(medicine, "HasSingleMedicineSearchResultVisual") &&
          Has(medicine, "IsMedicineSearchApplyPopupVisible") &&
          !Has(medicine, "FindAlteringLabelsAsync"),
        "medicine now rejects recent-tag unfiltered results using two visual frames without OCR search authority");

    var filterReuse = Method(screen, "CanReuseMedicineFilter", 3);
    var filterDirectiveType = filterReuse.GetParameters()[0].ParameterType;
    bool Reuse(string directive, string? oldKey, string newKey) =>
        (bool)filterReuse.Invoke(null, new object?[] { Enum.Parse(filterDirectiveType, directive), oldKey, newKey })!;
    Check(Reuse("ReuseCoordinatorConfirmedOnsite", "medicine:item:1", "medicine:item:1") &&
          !Reuse("FreshMoveRequired", "medicine:item:1", "medicine:item:1") &&
          !Reuse("Automatic", "medicine:item:1", "medicine:item:1") &&
          !Reuse("ReuseCoordinatorConfirmedOnsite", "medicine:item:1", "medicine:other:1") &&
          !Reuse("ReuseCoordinatorConfirmedOnsite", null, "medicine:item:1"),
        "medicine filter reuse requires consecutive manager-confirmed exact facility/recipe identity");
    Check(screen.GetField("_selectedMedicineSearchKey", all) is not null,
        "V3.3.00 compiled F07 persists only current exact medicine search selection evidence");

    var queue = ScreenCalls("QueueAsync", 4);
    Check(Has(queue, "SelectRecipeAsync") && Has(queue, "TravelToFacilityAsync") &&
          Has(queue, "MustReportToCoordinator") &&
          Has(queue, "RecoverRemoteDetailToOnsiteAsync"),
        "real queue retains manager entry and typed remote-detail conflict path");
    Check(Has(queue, "RequireManagedIdleAsync") &&
          Has(fixedRecipe, "RequireManagedIdleAsync") &&
          Has(medicine, "RequireManagedIdleAsync") &&
          Has(selection, "RequireManagedIdleAsync"),
        "managed registration paths require a fresh CLI-safe activity guard before input");
    Check((Has(queue, "VerifyTwoFreshObservationsAsync") ||
           Has(queue, "VerifyTwoFreshObservationsWithRetriesAsync")) &&
          Has(queue, "RequireManagedIdleAsync"),
        "managed real QueueAsync wires independent title verification before UI input");
    var n01Calls = queue.ToList();
    int n01FreshTarget = n01Calls.FindLastIndex(x =>
        x.EndsWith(".IsStableFreshFreeActionTarget", StringComparison.Ordinal));
    int n01FinalClick = n01Calls.FindLastIndex(x =>
        x.EndsWith(".ClickFresh", StringComparison.Ordinal));
    Check(n01FreshTarget >= 0 && n01FinalClick > n01FreshTarget &&
          Has(queue, "TryFindFreeProcessButtonVisual") &&
          Has(queue, "FindRecipeAsync") &&
          Has(queue, "DetectRemoteProcessStateAsync"),
        "N01 compiled QueueAsync reacquires final button from fresh frame after recipe/remote checks");
    var f07Title = ScreenCalls("FindRecipeAsync", 3);
    Check(Has(f07Title, "FindAsync"),
        "F07 real recipe title check remains on managed final action path");
    Check(queue.ToList().FindIndex(s => s.EndsWith(".MustReportToCoordinator")) <
          queue.ToList().FindIndex(s => s.EndsWith(".RecoverRemoteDetailToOnsiteAsync")),
        "real queue checks manager conflict BEFORE Automatic-only remote-detail recovery");

    // V3.1.76 real compiled F9 travel stays in an elapsed-time-bounded
    // loop. Automatic single-altering still uses the legacy 120-poll cap.
    Check(AlteringFacilityTravelConfirmPolicyMarker(),
        "V3.1.76 F9 managed travel timeout is five minutes");
    bool AlteringFacilityTravelConfirmPolicyMarker()
    {
        TimeSpan timeout = (TimeSpan)(travelPolicy.GetField(
            "ManagedTravelTimeout", all)?.GetValue(null)
            ?? throw new InvalidOperationException("Missing five-minute travel timeout"));
        return timeout == TimeSpan.FromMinutes(5) &&
            CallBoolean(travelPolicy, "IsManagedTravelWithinLimit", TimeSpan.Zero) &&
            CallBoolean(travelPolicy, "IsManagedTravelWithinLimit", TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59)) &&
            !CallBoolean(travelPolicy, "IsManagedTravelWithinLimit", TimeSpan.FromMinutes(5));
    }

    int Ready(int previous, bool valid) => (int)Method(screen,
        "AdvanceFacilityReadyFrames", 2).Invoke(null, new object[] { previous, valid })!;
    int ready = 0;
    foreach (bool frameReady in new[] { false, true, false, true })
        ready = Ready(ready, frameReady);
    Check(ready == 1 && Ready(ready, true) == 2 && Ready(2, false) == 0,
        "facility transition needs two consecutive full-panel frames; partial/field frame resets proof");
    Check(Has(ScreenCalls("WaitForStableFacilityMoveScreenAsync", 1), "HasVerifiedFacilityMoveClickScreen") &&
          Has(ScreenCalls("WaitForStableFacilityMoveScreenAsync", 1), "AdvanceFacilityReadyFrames") &&
          Has(ScreenCalls("TravelToFacilityAsync", 5), "WaitForStableFacilityMoveScreenAsync"),
        "real travel waits for stable full facility UI before its fresh click guard");

    var travel = ScreenCalls("TravelToFacilityAsync", 5);
    Check(Has(travel, "IsManagedTravelWithinLimit") &&
          Has(travel, "StartNew") &&
          Has(travel, "HasStableOnsiteEvidence"),
        "V3.1.76 actual travel async IL uses monotonic clock + fixed five-minute manager deadline and retains onsite proof");
    Check(Has(travel, "HasVerifiedFacilityMoveClickScreen") &&
          Count(travel, "ClickVerifiedFreshAsync") >= 2 &&
          !Has(travel, "ClickFresh"),
        "real compiled travel gates BOTH fixed-coordinate clicks on a freshly verified facility UI");
    Check(Has(travel, "IsManagedFreshArrivalObservation") &&
          Has(travel, "HasVerifiedManagedMoveTransition") &&
          Has(travel, "HasVerifiedFixedMovePixelDisappearance") &&
          Has(travel, "ShouldRetryUnchangedFixedMove") &&
          Has(travel, "MeasureVisualChangeRatio") &&
          Has(travel, "HasOnsiteCloseButtonVisual") &&
          Has(travel, "HasFacilityMoveButtonPositiveEvidenceAsync"),
        "V3.1.65 real Fresh travel compares post-click fixed pixels and checks safety gates");
    // V3.1.64: V3.1.56 instant-arrival proof must run on managed
    // receipt travel as well as first registration. The 13:41 failure had
    // pre-click remote proof, no post-click remote button, and idle CLI, but
    // receiptMode=true disabled the candidate before pixel evidence was read.
    Check(CallBoolean(travelPolicy, "CanUseManagedInstantArrival", true, true) &&
          CallBoolean(travelPolicy, "CanUseManagedInstantArrival", true, false) &&
          !CallBoolean(travelPolicy, "CanUseManagedInstantArrival", false, true) &&
          !CallBoolean(travelPolicy, "CanUseManagedInstantArrival", false, false),
        "V3.1.64 V3.1.56 instant arrival is eligible for both managed receipt and registration");
    Check(Has(travel, "HasVerifiedFixedMovePixelDisappearance") &&
          Has(travel, "ShouldRetryUnchangedFixedMove") &&
          Count(travel, "ClickVerifiedFreshAsync") >= 2 &&
          Has(travel, "HasStableOnsiteEvidence"),
        "V3.1.65 compiled receipt/registration travel proves pixel loss and bounded retry");
    Check(CallBoolean(travelPolicy, "IsManagedFreshArrivalObservation",
            true, false, true,
            CallBoolean(travelPolicy, "HasVerifiedManagedInstantArrival",
                true, true, true, true, false, false, false)) &&
          !CallBoolean(travelPolicy, "IsManagedFreshArrivalObservation",
            true, null, true, true),
        "V3.1.64 fast arrival requires fresh non-travel CLI; unresolved status blocks receipt");

    // V3.1.65: OCR false before click does not matter. Pixels must differ
    // after the fixed click; retry is permitted once if identical for 3s.
    Check(CallBoolean(travelPolicy, "HasVerifiedFixedMovePixelDisappearance",
            true, .45, true, true, false, false, false) &&
          !CallBoolean(travelPolicy, "HasVerifiedFixedMovePixelDisappearance",
            true, .00, true, true, false, false, false) &&
          !CallBoolean(travelPolicy, "HasVerifiedFixedMovePixelDisappearance",
            true, .45, true, true, true, false, false) &&
          !CallBoolean(travelPolicy, "HasVerifiedFixedMovePixelDisappearance",
            true, .45, true, true, false, null, false) &&
          !CallBoolean(travelPolicy, "HasVerifiedFixedMovePixelDisappearance",
            true, .45, true, true, false, false, true),
        "V3.1.65 pixel disappearance requires real change and no popup or movement");
    Check(CallBoolean(travelPolicy, "ShouldRetryUnchangedFixedMove",
            true, false, false, 0.0, 4, TimeSpan.FromSeconds(4),
            true, false, false) &&
          !CallBoolean(travelPolicy, "ShouldRetryUnchangedFixedMove",
            true, true, false, 0.0, 4, TimeSpan.FromSeconds(4),
            true, false, false) &&
          !CallBoolean(travelPolicy, "ShouldRetryUnchangedFixedMove",
            true, false, false, 0.5, 4, TimeSpan.FromSeconds(4),
            true, false, false) &&
          !CallBoolean(travelPolicy, "ShouldRetryUnchangedFixedMove",
            true, false, false, 0.0, 4, TimeSpan.FromSeconds(1),
            true, false, false) &&
          !CallBoolean(travelPolicy, "ShouldRetryUnchangedFixedMove",
            true, false, true, 0.0, 4, TimeSpan.FromSeconds(4),
            true, false, false) &&
          !CallBoolean(travelPolicy, "ShouldRetryUnchangedFixedMove",
            true, false, false, 0.0, 4, TimeSpan.FromSeconds(4),
            true, null, false),
        "V3.1.65 unchanged pixels: only one retry, never if travel/unknown/modal");
    Check(CallBoolean(travelPolicy, "HasVerifiedManagedInstantArrival",
            true, true, true, true, false, false, false) &&
          !CallBoolean(travelPolicy, "HasVerifiedManagedInstantArrival",
            true, false, true, true, false, false, false) &&
          !CallBoolean(travelPolicy, "HasVerifiedManagedInstantArrival",
            true, true, true, true, true, false, false) &&
          !CallBoolean(travelPolicy, "HasVerifiedManagedInstantArrival",
            true, true, true, true, false, null, false) &&
          !CallBoolean(travelPolicy, "HasVerifiedManagedInstantArrival",
            true, true, true, true, false, false, true),
        "L2 compiled real policy refuses missing pre-click button, remote UI, unknown CLI or modal");
    Check(!CallBoolean(travelPolicy, "HasVerifiedManagedMoveTransition", true, false, 0) &&
          !CallBoolean(travelPolicy, "HasVerifiedManagedMoveTransition", true, false, 1) &&
          !CallBoolean(travelPolicy, "HasVerifiedManagedMoveTransition", false, true, 2) &&
          CallBoolean(travelPolicy, "HasVerifiedManagedMoveTransition", true, true, 0) &&
          CallBoolean(travelPolicy, "HasVerifiedManagedMoveTransition", true, false, 2),
        "F01 compiled policy rejects uncorrelated OCR title misses, CLI-only loading and missing move input");
    // V3.1.77 live 21:09:58 regression: immediate 2/4 then 3/4 after
    // Esc must NOT fail immediately. A subsequent 3/4 within three seconds
    // may authorize one K, always after fresh CLI idle and no modal/menu.
    Check(CallBoolean(screen, "IsManagedKReentryWithinLimit", TimeSpan.Zero) &&
          CallBoolean(screen, "IsManagedKReentryWithinLimit", TimeSpan.FromMilliseconds(2999)) &&
          !CallBoolean(screen, "IsManagedKReentryWithinLimit", TimeSpan.FromSeconds(3)) &&
          !CallBoolean(screen, "IsManagedKReentryWithinLimit", TimeSpan.FromSeconds(-1)) &&
          !CallBoolean(screen, "CanAuthorizeManagedKEntry", false, 2, 3, false, false) &&
          CallBoolean(screen, "CanAuthorizeManagedKEntry", false, 3, 3, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKEntry", false, 3, 3, true, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKEntry", false, 3, 3, false, true),
        "V3.1.77 F9 K re-entry 2/4->3/4 waits, 3/4->3/4 passes within 3s only without modal/menu");

    // V3.2.0 14:16:48 production capture: Home/End fail while K/I are
    // stable. 2/4 alone remains vetoed; two frames of K+I PLUS separately
    // verified upper/lower shortcut layout may authorize the field path.
    Check(CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
            true, true, true, true, true, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
            true, true, true, true, false, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
            true, true, true, true, true, false, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
            false, true, true, true, true, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
            true, false, true, true, true, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
            true, true, false, true, true, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
            true, true, true, false, true, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
            true, true, true, true, true, true, true, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
            true, true, true, true, true, true, false, true),
        "V3.2.0 K/I + independent gold/teal field requires BOTH consecutive frames; modal/menu veto");
    // 2026-10-20 23:45 V3.2.48 live screenshot/log: Home=0.942,
    // End=0.941, K=0.406, I=0.606. Two stable world frames had
    // independent gold minimap + teal life-skill HUD proof. Preserve the
    // strict K/I route AND allow this distinct, equally corroborated pair.
    Check(CallBoolean(screen, "CanAuthorizeManagedKHomeEndFieldFallback",
            true, true, true, true, true, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKHomeEndFieldFallback",
            false, true, true, true, true, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKHomeEndFieldFallback",
            true, false, true, true, true, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKHomeEndFieldFallback",
            true, true, false, true, true, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKHomeEndFieldFallback",
            true, true, true, false, true, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKHomeEndFieldFallback",
            true, true, true, true, false, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKHomeEndFieldFallback",
            true, true, true, true, true, false, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKHomeEndFieldFallback",
            true, true, true, true, true, true, true, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKHomeEndFieldFallback",
            true, true, true, true, true, true, false, true),
        "V3.2.50 Home+End world fallback needs both icons and independent field on 2 frames; popup/menu veto");
    // 2026-11-03 17:13 recurrence: old 3/4 HUD route passed 2 frames,
    // yet the last input-boundary frame refused K. The active F9 route must
    // use ONLY K/I key glyphs + exact Space in both the first two frames
    // and the last fresh scene classification. Legacy methods may remain
    // as non-input diagnostic/safety helpers but cannot grant F9 field entry.
    var enter = ScreenCalls("EnterFacilityCoreAsync", 3);
    var scene = ScreenCalls("ClassifyManagedProductionSceneAsync", 2);
    var finalK = ScreenCalls("VerifyManagedKFrameAsync", 2);
    var independentSpace = ScreenCalls("HasManagedKISpaceFieldHudAsync", 2);
    var glyphs = ScreenCalls("HasManagedKIShortcutGlyphs", 1);
    Check(CallBoolean(screen, "CanAuthorizeManagedKSpaceFallback",
              true, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKSpaceFallback",
              true, false, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKSpaceFallback",
              false, true, false, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKSpaceFallback",
              true, true, true, false) &&
          !CallBoolean(screen, "CanAuthorizeManagedKSpaceFallback",
              true, true, false, true),
        "F9 K/I/Space requires two positive frames and forbids popup/menu authorization");
    Check(Has(enter, "HasManagedKISpaceFieldHudAsync") &&
          Has(enter, "CanAuthorizeManagedKSpaceFallback") &&
          Has(enter, "HasManagedKEntryBlockingModal") &&
          Has(enter, "HasVisibleFacilityPanelWithoutEntryProof") &&
          Has(enter, "RequireManagedIdleAsync") &&
          Has(enter, "TapVerifiedFreshAsync") &&
          Has(enter, "Capture") &&
          !Has(enter, "DetectManagedWorldHudTemplates") &&
          !Has(enter, "CanAuthorizeManagedKEntry") &&
          !Has(enter, "CanAuthorizeManagedKFieldFallback") &&
          !Has(enter, "CanAuthorizeManagedKHomeEndFieldFallback") &&
          !Has(enter, "FindManagedWorldHudKeysAsync") &&
          !Has(enter, "HasManagedKEntryFieldHudVisual"),
        "managed K preflight uses only K/I/Space, no Home/End/ESC or old HUD 3/4 input route");
    Check(Has(scene, "HasManagedKISpaceFieldHudAsync") &&
          Has(scene, "HasFixedProcessingHubVisual") &&
          Has(scene, "HasVisibleFacilityPanelWithoutEntryProof") &&
          Has(scene, "HasManagedKEntryBlockingModal") &&
          !Has(scene, "DetectManagedWorldHudTemplates") &&
          !Has(scene, "DetectManagedWorldHudKeys") &&
          !Has(scene, "HasManagedKEntryFieldHudVisual"),
        "F9 scene WorldHud proof is K/I/Space only with real menu/popup vetoes");
    Check(Has(independentSpace, "DetectManagedKIShortcutGlyphs") &&
          Has(independentSpace, "FindCompactAsync") &&
          !Has(independentSpace, "DetectManagedWorldHudTemplates") &&
          !Has(independentSpace, "HasManagedKEntryFieldHudVisual") &&
          !Has(independentSpace, "DetectManagedWorldHudKeys") &&
          Has(glyphs, "get_Width") &&
          Has(glyphs, "get_Height"),
        "K/I/Space uses independent lower fixed key glyphs, exact-position Space OCR and 800x1000");
    Check(Has(finalK, "ClassifyManagedProductionSceneAsync") &&
          Has(finalK, "HasManagedKEntryBlockingModal") &&
          Has(finalK, "HasFixedProcessingHubVisual") &&
          Has(finalK, "HasVisibleFacilityPanelWithoutEntryProof") &&
          Has(finalK, "HasManagedSceneReceiptResultVisual") &&
          !Has(finalK, "DetectManagedWorldHudTemplates") &&
          !Has(finalK, "HasManagedKEntryFieldHudVisual") &&
          !Has(finalK, "HasManagedKISpaceFieldHudAsync"),
        "final K guard reuses SAME classified K/I/Space proof exactly once, without stale route");
    Check(Has(enter, "TrySelectManagedFoodCraftingTabAsync") &&
          Has(enter, "WaitForManagedFacilityExitAsync") &&
          Has(enter, "RequireManagedIdleAsync"),
        "existing food-menu and post-Esc managed safety transitions remain intact");
    var managedTab = ScreenCalls("TrySelectManagedProcessingTabAsync", 4);
    Check(Has(enter, "TrySelectManagedProcessingTabAsync") &&
          Has(enter, "WaitForManagedProcessingNavigationReadyAsync") &&
          Has(managedTab, "HasManagedProcessingBottomTabVisual") &&
          Has(managedTab, "RequireManagedIdleAsync") &&
          Has(managedTab, "HasManagedKEntryBlockingModal") &&
          Has(managedTab, "ClickVerifiedFreshAsync") &&
          !Has(managedTab, "ClickFresh"),
        "F9 tab uses stable nav and final fresh-frame verified click");
    // F9 latency: the ONLY deliberate delay inside this compiled tab method
    // is the first/second independent capture separation (160ms). After its
    // final verified click, positive hub polling in EnterFacilityCoreAsync
    // replaces the former unconditional 550ms nap. Do not relax two frames,
    // fresh-input proof, modal veto, cancellation or idle CLI authorization.
    Check(Count(managedTab, "Delay") == 1 &&
          Has(enter, "WaitForProcessingHubAsync") &&
          Has(enter, "WaitForScreenStateAsync") &&
          Has(enter, "ClickVerifiedFreshAsync"),
        "F9 tab/card transitions poll verified scenes without a 550ms tab sleep");
    Check(!Has(ScreenCalls("WaitForManagedProcessingNavigationReadyAsync", 2),
                   "FindFacilityHeaderAsync") &&
          !Has(ScreenCalls("WaitForManagedProcessingNavigationReadyAsync", 2),
                   "FindAsync"),
        "V3.1.72 managed menu wait never loops Korean OCR");

    Check(Has(travel, "RequireManagedIdleAsync") &&
          Has(travel, "IsFacilityTravelDialogAsync") &&
          Has(travel, "CanConfirmManagedTravelPopupAfterMoveClick") &&
          Has(travel, "TryAutoTravelingAsync") &&
          Has(travel, "HasFacilityTravelConfirmationVisual") &&
          Has(travel, "HasManagedFacilityTravelConfirmationVisual") &&
          Count(travel, "TryAutoTravelingAsync") >= 3,
        "V3.1.69 compiled F9 travel uses distinct managed modal and checks CLI again after Space before retry");
    Check(CallBoolean(travelPolicy, "CanConfirmManagedTravelPopupAfterMoveClick",
            true, true, 0, false, false) &&
          !CallBoolean(travelPolicy, "CanConfirmManagedTravelPopupAfterMoveClick",
            false, true, 0, false, false) &&
          !CallBoolean(travelPolicy, "CanConfirmManagedTravelPopupAfterMoveClick",
            true, false, 0, false, false) &&
          !CallBoolean(travelPolicy, "CanConfirmManagedTravelPopupAfterMoveClick",
            true, true, 0, false, null) &&
          !CallBoolean(travelPolicy, "CanConfirmManagedTravelPopupAfterMoveClick",
            true, true, 0, false, true) &&
          !CallBoolean(travelPolicy, "CanConfirmManagedTravelPopupAfterMoveClick",
            true, true, 2, false, false),
        "V3.1.68 real compiled manager visual-only travel authorization stays click-bound and idle");
    var prompt = ScreenCalls("HasCollectPromptAsync", 4);
    Check(Has(prompt, "GetManagedCollectReadyCountAsync") &&
          Has(prompt, "ShouldBlockReceiptForMoveButton") &&
          Has(prompt, "HasCollectButtonVisual"),
        "V3.1.74 production prompt dispatches F9 to CLI+onsite while single-altering keeps its blue button detector");
    Check(!Has(prompt, "TravelToFacilityAsync"),
        "receive prompt cannot make an independent travel decision");

    // V3.1.74 real compiled F9 receive gate must not read any blue pixels.
    // Only a fresh matching facility UI, no modal or movement, and ALL jobs
    // complete in the exact facility may authorize the receipt Space.
    var managedPrompt = ScreenCalls("GetManagedCollectReadyCountAsync", 3);
    Check(Has(managedPrompt, "FindFacilityHeaderAsync") &&
          Has(managedPrompt, "HasBottomConfirmationModal") &&
          Has(managedPrompt, "HasManagedFacilityTravelConfirmationVisual") &&
          Has(managedPrompt, "IsFacilityTravelDialogAsync") &&
          Has(managedPrompt, "TryAutoTravelingAsync") &&
          Count(managedPrompt, "GetAlteringWorksAsync") == 1 &&
          Has(managedPrompt, "CanCollectManagedFacility") &&
          !Has(managedPrompt, "HasCollectButtonVisual"),
        "V3.1.74 compiled F9 gate requires fresh facility + modal-free idle CLI + all completed, never blue pixels");

    // N02: inspect actual compiled managed receipt body, not a fake screen.
    var collect = ScreenCalls("CollectAsyncAtBoundary", 4);
    Check(Has(ScreenCalls("CollectAsync", 3), "CollectAsyncAtBoundary") &&
          Count(collect, "WaitForCollectPromptAsync") == 2 &&
          Has(collect, "CanRetryManagedFacilityReceipt") &&
          Count(collect, "TapFresh") == 1 &&
          Count(collect, "TapVerifiedFreshAsync") == 2 &&
          Has(collect, "TravelToFacilityAsync") &&
          Has(collect, "ConfirmCompletionResultAsync") &&
          Has(collect, "AfterVerifiedFacilityEntry") &&
          Has(collect, "Invoke") && Has(collect, "TapVerifiedFreshAsync"),
        "Managed receipt retains coordinator travel, durable boundary and verified final input frames");
    Check(Count(collect, "GetManagedCollectReadyCountAsync") == 1 &&
          Has(collect, "HasCollectPromptAsync") &&
          !Has(collect, "HasCollectButtonVisual"),
        "F02 compiled receipt rechecks full lane after durable marker, without any direct blue-pixel veto");

    var f02CompiledCalls = collect.ToList();
    int f02ReceiveSpace = f02CompiledCalls.FindIndex(
        x => x.EndsWith(".TapFresh", StringComparison.Ordinal));
    int f02FinalGate = f02ReceiveSpace > 0
        ? f02CompiledCalls.FindLastIndex(f02ReceiveSpace - 1,
            x => x.EndsWith(".HasCollectPromptAsync", StringComparison.Ordinal))
        : -1;
    int f02DurableBoundary = f02FinalGate > 0
        ? f02CompiledCalls.FindLastIndex(f02FinalGate - 1,
            x => x.EndsWith(".Invoke", StringComparison.Ordinal))
        : -1;
    Check(f02DurableBoundary >= 0 && f02DurableBoundary < f02FinalGate &&
          f02FinalGate < f02ReceiveSpace &&
          Count(collect, "TapFresh") == 1 &&
          Count(collect, "TapVerifiedFreshAsync") == 2,
        "F02 compiled ordering: durable marker -> whole-lane gate -> final-frame verified Space, one verified retry");
    Check(Has(collect, "RequireManagedIdleAsync"),
        "F03 actual managed receipt Space still has fresh CLI idle gate");
    Check(Has(collect, "CanRetryManagedFacilityReceipt") &&
          Count(collect, "ConfirmCompletionResultAsync") == 2 &&
          Count(collect, "TapFresh") == 1 &&
          Count(collect, "TapVerifiedFreshAsync") == 2 &&
          Has(collect, "TryFacilityWorkCountAsync") &&
          !Has(collect, "HasCollectButtonVisual"),
        "Manager retry still needs unchanged full lane, and both managed Space boundaries are verified");

    Check(CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              true, 7, 7, true, true, true, false, false, false) &&
          !CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              true, 7, 0, true, true, true, false, false, false) &&
          !CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              true, 7, 6, true, true, true, false, false, false) &&
          !CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              true, 7, null, true, true, true, false, false, false) &&
          !CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              true, 7, 7, false, true, true, false, false, false) &&
          !CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              true, 7, 7, true, false, true, false, false, false) &&
          !CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              true, 7, 7, true, true, false, false, false, false) &&
          !CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              true, 7, 7, true, true, true, true, false, false) &&
          !CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              true, 7, 7, true, true, true, false, null, false) &&
          !CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              true, 7, 7, true, true, true, false, true, false) &&
          !CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              true, 7, 7, true, true, true, false, false, true) &&
          !CallBoolean(receiptPolicy, "CanRetryManagedFacilityReceipt",
              false, 7, 7, true, true, true, false, false, false),
        "V3.1.74 manager retry blocks partial/empty/unknown CLI, modal, movement, offsite and second retry");

    var completion = ScreenCalls("ConfirmCompletionResultAsync", 5);
    Check(Has(completion, "CanConfirmCompletion") &&
          Has(completion, "CloseCompletionResultAndWaitForFacilityAsync"),
        "real completion requires modal approval and guarded close");
    var close = ScreenCalls("CloseCompletionResultAndWaitForFacilityAsync", 6);
    Check(Has(completion, "CanSendCompletionCloseSpace") &&
          Has(close, "CanSendCompletionCloseSpace"),
        "compiled completion and close paths use managed tri-state CLI guard");
    Check(Has(close, "CanConfirmCliReceiptCompletion") &&
          Has(close, "CanRetryCliReceiptCompletionClose") &&
          Has(close, "WaitForReceiptFacilityReturnAsync"),
        "real completion-close path rechecks modal and awaits facility return");
    var completionClose = ScreenCalls("RequireManagedCompletionCloseAsync", 3);
    Check(Has(close, "RequireManagedCompletionCloseAsync") &&
          Has(completionClose, "CanCloseManagedCompletionResult") &&
          Has(completionClose, "HasManagedCompletionResultVisual") &&
          Has(completionClose, "TryFacilityWorkCountAsync") &&
          Has(completionClose, "IsManagedFacilityReceiptConfirmed") &&
          Has(completionClose, "RequireManagedIdleAsync") &&
          Has(completionClose, "FindAsync"),
        "F04 REAL close guard accepts fixed result layout with fresh all-facility CLI receipt, OCR secondary and idle activity");
    Check(CallBoolean(receiptPolicy, "CanCloseManagedCompletionResult",
              true, true, false, false, false) &&
          !CallBoolean(receiptPolicy, "CanCloseManagedCompletionResult",
              true, false, false, false, false) &&
          !CallBoolean(receiptPolicy, "CanCloseManagedCompletionResult",
              true, true, true, false, false) &&
          !CallBoolean(receiptPolicy, "CanCloseManagedCompletionResult",
              true, true, false, true, false) &&
          !CallBoolean(receiptPolicy, "CanCloseManagedCompletionResult",
              true, true, false, false, true) &&
          !CallBoolean(receiptPolicy, "CanCloseManagedCompletionResult",
              true, true, false, false, null),
        "F04 rejects unrelated green, facility, travel popup, moving or unknown CLI");
    // The live 07:00 result uses cyan cards, but 18:13 genuine completed
    // rewards are neutral gray with no cyan cards and title OCR also misses.
    // Allow manager-only completed whole-lane CLI receipt + green + idle even
    // with both color layout and OCR false. Unproven queues / active travel
    // still block, and legacy single-altering predicates are not changed.
    Check(CallBoolean(receiptPolicy, "CanCloseManagedCompletionResult",
              true, false, true, true, false, false, false) &&
          !CallBoolean(receiptPolicy, "CanCloseManagedCompletionResult",
              true, false, true, false, false, false, false) &&
          CallBoolean(receiptPolicy, "CanCloseManagedCompletionResult",
              true, false, false, true, false, false, false) &&
          !CallBoolean(receiptPolicy, "CanCloseManagedCompletionResult",
              true, false, true, true, false, true, false) &&
          !CallBoolean(receiptPolicy, "CanCloseManagedCompletionResult",
              true, false, true, true, false, false, null),
        "F04 7-arg manager accepts actual gray rewards after 7->0 with no OCR; blocks no-receipt green/travel/unknown");

    var returning = ScreenCalls("WaitForReceiptFacilityReturnAsync", 4);
    Check(Has(returning, "CanConfirmReceiptFacilityReturn") &&
          Has(returning, "CanRecoverFieldAfterCompletion") &&
          Has(returning, "AfterVerifiedReceiptReturn"),
        "real receipt return distinguishes verified bench from legacy FIELD recovery");

    // Exercise the policy methods used by these exact compiled screen call
    // sites, with the always-visible move button and contradictory UI evidence.
    Check(CallBoolean(entryPolicy, "ShouldVetoRecipeMoveButton", automatic, true) &&
          !CallBoolean(entryPolicy, "ShouldVetoRecipeMoveButton", fresh, true) &&
          !CallBoolean(entryPolicy, "ShouldVetoRecipeMoveButton", reuse, true),
        "real recipe policy preserves manager Fresh/Reuse despite teal move button");
    Check(CallBoolean(travelPolicy, "IsManagedFreshArrivalObservation", true, false, true, true) &&
          !CallBoolean(travelPolicy, "IsManagedFreshArrivalObservation", true, false, true, false) &&
          !CallBoolean(travelPolicy, "IsManagedFreshArrivalObservation", true, null, true, true) &&
          !CallBoolean(travelPolicy, "IsManagedFreshArrivalObservation", true, true, true, true) &&
          !CallBoolean(travelPolicy, "IsManagedFreshArrivalObservation", false, false, true, true),
        "managed Fresh arrival requires title, explicit idle, click and transition");
    Check(!CallBoolean(remotePolicy, "MustReportToCoordinator", automatic, true) &&
          CallBoolean(remotePolicy, "MustReportToCoordinator", fresh, true) &&
          CallBoolean(remotePolicy, "MustReportToCoordinator", reuse, true),
        "real detail conflict reports managed OCR discrepancy without child recovery");
    Check(!CallBoolean(receiptPolicy, "ShouldBlockReceiptForMoveButton",
            fresh, false, true, true) &&
          !CallBoolean(receiptPolicy, "ShouldBlockReceiptForMoveButton",
            reuse, false, true, true) &&
          CallBoolean(receiptPolicy, "ShouldBlockReceiptForMoveButton",
            automatic, false, true, true),
        "real receive move-button veto remains Automatic-only");
    Check(!CallBoolean(receiptPolicy, "CanConfirmReceiptFacilityReturn",
            true, true, false, false) &&
          !CallBoolean(receiptPolicy, "CanConfirmReceiptFacilityReturn",
            true, false, true, false) &&
          !CallBoolean(receiptPolicy, "CanConfirmReceiptFacilityReturn",
            true, false, false, null) &&
          CallBoolean(receiptPolicy, "CanConfirmReceiptFacilityReturn",
            true, false, false, false),
        "real result-return policy rejects popup, travel and unknown CLI");
    Check(CallBoolean(receiptPolicy, "CanSendCompletionCloseSpace", true, false) &&
          !CallBoolean(receiptPolicy, "CanSendCompletionCloseSpace", true, true) &&
          !CallBoolean(receiptPolicy, "CanSendCompletionCloseSpace", true, null) &&
          CallBoolean(receiptPolicy, "CanSendCompletionCloseSpace", false, null) &&
          CallBoolean(receiptPolicy, "CanSendCompletionCloseSpace", false, true),
        "manager blocks unknown/traveling completion Space; single policy is unchanged");
    Check(CallCache("AfterVerifiedFacilityEntry", automatic, "금속 가공 시설") ==
          "금속 가공 시설" &&
          CallCache("AfterVerifiedFacilityEntry", fresh, "금속 가공 시설") == null &&
          CallCache("AfterVerifiedFacilityEntry", reuse, "금속 가공 시설") == null &&
          CallCache("AfterVerifiedReceiptReturn", true, "금속 가공 시설") == null,
        "real screen cache policy cannot store manager-owned onsite proof");


    // F08: invoke the ACTUAL compiled async identity policy, not a duplicate
    // implementation or an IL-only token. Deterministic scripted observations
    // model a correct/wrong/late detail across a real awaited boundary.
    async Task<bool> VerifiedSequenceAsync(
        Func<CancellationToken, Task<bool>> reader,
        Func<TimeSpan, CancellationToken, Task> pause,
        CancellationToken token = default)
    {
        var invoked = Method(identityPolicy, "VerifyTwoFreshObservationsAsync", 3)
            .Invoke(null, new object[] { reader, pause, token });
        return await (Task<bool>)(invoked ?? throw new InvalidOperationException(
            "Real identity-policy task missing"));
    }
    int readCount = 0, waitCount = 0, authorizedInputs = 0;
    bool accepted = await VerifiedSequenceAsync(
        async token => { await Task.Yield(); token.ThrowIfCancellationRequested(); readCount++; return true; },
        (duration, token) => { token.ThrowIfCancellationRequested(); waitCount++; return Task.CompletedTask; });
    if (accepted) authorizedInputs++;
    Check(accepted && readCount == 2 && waitCount == 1 && authorizedInputs == 1,
        "F08 actual async gate grants action only after two correct fresh observations");
    readCount = 0; waitCount = 0; authorizedInputs = 0;
    accepted = await VerifiedSequenceAsync(
        async token => { await Task.Yield(); token.ThrowIfCancellationRequested(); return ++readCount == 1; },
        (duration, token) => { waitCount++; return Task.CompletedTask; });
    if (accepted) authorizedInputs++;
    Check(!accepted && readCount == 2 && waitCount == 1 && authorizedInputs == 0,
        "F08 changed/wrong second detail rejects action after await");
    readCount = 0; waitCount = 0;
    accepted = await VerifiedSequenceAsync(
        token => { readCount++; return Task.FromResult(false); },
        (duration, token) => { waitCount++; return Task.CompletedTask; });
    Check(!accepted && readCount == 1 && waitCount == 0,
        "F08 missing first title prevents redundant capture and input");
    using (var stop = new CancellationTokenSource())
    {
        int observations = 0;
        bool canceledBeforeAction = false;
        try
        {
            await VerifiedSequenceAsync(
                token => { observations++; return Task.FromResult(true); },
                (duration, token) => { stop.Cancel(); return Task.CompletedTask; },
                stop.Token);
        }
        catch (OperationCanceledException) { canceledBeforeAction = true; }
        Check(canceledBeforeAction && observations == 1,
            "F08 F10-style cancel between fresh observations stops before input");
    }
    // This MUST invoke the production compiled policy methods. Qualifier
    // collisions are real (iron recipes share the display output "철괴").
    bool UniqueOutput(string selected, string output, string[] names) =>
        (bool)(Method(identityPolicy, "MayUseBaseOutputTitle", 3).Invoke(
            null, new object[] { selected, output, names }) ?? false);
    Check(!UniqueOutput("철괴(광석)", "철괴",
              new[] { "철괴(광석)", "철괴(철 광석)" }) &&
          UniqueOutput("밀가루(곡물)", "밀가루",
              new[] { "밀가루(곡물)", "목재", "강철괴" }) &&
          !UniqueOutput("철괴", "철괴", new[] { "철괴" }),
        "F07 qualified output-only title never proves which duplicate CLI recipe was clicked");
    bool StableFree(Point earlier, Point latest) =>
        (bool)(Method(identityPolicy, "IsStableFreshFreeActionTarget", 3).Invoke(
            null, new object[] { earlier, latest,
                new Rectangle(180, 895, 470, 95) }) ?? false);
    Check(StableFree(new Point(420, 944), new Point(444, 950)) &&
          !StableFree(new Point(420, 944), new Point(490, 950)) &&
          !StableFree(new Point(420, 944), new Point(440, 980)) &&
          !StableFree(new Point(420, 944), new Point(440, 770)),
        "N01 stale, displaced or off-button target cannot authorize last-frame ClickFresh");
    Check(CallBoolean(identityPolicy, "IsNearMedicineFirstResult", 210, 410, 219, 412) &&
          !CallBoolean(identityPolicy, "IsNearMedicineFirstResult", 210, 580, 219, 412),
        "F07 medicine result must be near exact first-result row");

    // F09: compare the old 3.1.52 title-only return with the new safe
    // guard. Unknown/true activity still blocks onsite ownership in both
    // managed and Automatic modes. A live CLI-staleness reproduction is
    // needed before relaxing that requirement.
    Check(!CallBoolean(receiptPolicy, "CanConfirmReceiptFacilityReturn",
            true, false, false, null) &&
          !CallBoolean(receiptPolicy, "CanConfirmReceiptFacilityReturn",
            true, false, false, true),
        "F09 stale activity stays unresolved; do not silently grant single-mode onsite proof");

    // Exercise private pixel detectors from production's actual screen type.
    // Synthetic 800x1000 bitmaps are intentionally isolated: no game window,
    // driver injection, Space, ClickFresh or paid interaction occurs.
    bool PixelGate(string name, Bitmap image) =>
        (bool)(Method(screen, name, 1).Invoke(null, new object[] { image }) ?? false);

    // 27 dated runtime incidents: read-only policy + approved real PNG fixtures.
    // These are safety regression assertions, NOT private-image/live replay.
    HistoricalIncidentRegression.Run(Check, PixelGate);

    // Replay approved, already-public real full-frame fixtures against the
    // SAME production pixel gates and the new scene arbiter. The incident
    // private PNGs remain outside this public repository; these are offline
    // single frames and do not imply a two-frame or real-CLI input permit.
    using (var realHub = new Bitmap(Path.Combine(AppContext.BaseDirectory,
               "facility-hub-fixtures", "hub-wood-20261026-161326.png")))
    using (var realRemote = new Bitmap(Path.Combine("tests",
               "altering-screen-integration", "facility-move-fixtures",
               "remote-wood-20261007-172137.png")))
    using (var realCave = new Bitmap(Path.Combine(AppContext.BaseDirectory,
               "managed-field-fixtures", "cave-20261026-190933.png")))
    {
        bool hubProof = PixelGate("HasFixedProcessingHubVisual", realHub);
        bool remotePanelProof = PixelGate("HasVisibleFacilityPanelWithoutEntryProof", realRemote);
        bool caveWorldProof = PixelGate("HasManagedKEntryFieldHudVisual", realCave);
        var sceneHub = ManagedProductionSceneArbiter.Classify(
            new ManagedProductionSceneSignals(ProcessingHub: hubProof));
        var sceneRemote = ManagedProductionSceneArbiter.Classify(
            new ManagedProductionSceneSignals(FacilityPanel: remotePanelProof));
        var sceneCave = ManagedProductionSceneArbiter.Classify(
            new ManagedProductionSceneSignals(WorldHud: caveWorldProof));
        Check(hubProof && sceneHub == ManagedProductionSceneKind.ProcessingHub,
            "scene L4-public: actual processing hub 6-card pixels classify only as hub");
        Check(remotePanelProof && sceneRemote == ManagedProductionSceneKind.FacilityPanel &&
              sceneRemote != ManagedProductionSceneKind.WorldHud,
            "scene L4-public: actual remote wood panel does not become field or onsite authority");
        Check(caveWorldProof && sceneCave == ManagedProductionSceneKind.WorldHud &&
              !ManagedProductionSceneArbiter.Allows(ManagedProductionAction.EnterKMenu,
                  new ManagedProductionActionEvidence(sceneCave)),
            "scene L4-public: actual cave world pixels alone never authorize K without CLI and 2 fresh frames");
    }
    Check(Has(ScreenCalls("QueueAsync", 4), "ClickVerifiedFreshAsync") &&
          Has(ScreenCalls("CollectAsyncAtBoundary", 4), "TapVerifiedFreshAsync"),
        "compiled managed F9 registration and receipt now revalidate at final input boundary");

    // Only tiny generic shortcut labels are retained from the incident corpus.
    // No player, chat, recipe inventory or complete gameplay screenshot is in
    // this public repository. Baseline/field booleans are offline observations,
    // not fresh CLI or permission to press a key.
    string hudFixtures = Path.Combine(Path.GetTempPath(), "MabiAuto-hud-" + Guid.NewGuid().ToString("N"));
    ZipFile.ExtractToDirectory(Path.Combine("tests", "altering-screen-integration", "hud-fixtures.zip"), hudFixtures);
    using (var fixtures = JsonDocument.Parse(File.ReadAllText(Path.Combine(hudFixtures, "manifest.json"))))
    {
        Type keysType = production.GetType("DungeonVisionBot.ManagedWorldHudKeys", true)!;
        object DetectKeys(Bitmap image) => Method(screen, "DetectManagedWorldHudKeys", 1)
            .Invoke(null, new object[] { image })!;
        bool Found(object keys) => (bool)keysType.GetProperty("Found", all)!.GetValue(keys)!;
        int corpusCount = 0, otherCount = 0, targetCount = 0, foodCount = 0;
        foreach (var item in fixtures.RootElement.EnumerateArray())
        {
            int id = item.GetProperty("id").GetInt32();
            using var frame = new Bitmap(800, 1000);
            using (var g = Graphics.FromImage(frame))
            using (var strip = new Bitmap(Path.Combine(hudFixtures, item.GetProperty("file").GetString()!)))
            {
                g.Clear(Color.Black);
                g.DrawImageUnscaled(strip, 550, 70);
            }
            bool found = Found(DetectKeys(frame));
            bool world = item.GetProperty("worldHudVisible").GetBoolean();
            bool target = item.GetProperty("targetField").GetBoolean();
            bool combined = item.GetProperty("baselineEvidence").GetBoolean() ||
                found && item.GetProperty("independentField").GetBoolean();
            if (!world)
            {
                Check(!found && !combined, $"incident {id}: menu/modal/result must not acquire world-key evidence");
                otherCount++;
            }
            if (target)
            {
                Check(combined, $"incident {id}: known normal field retains an existing or new visual route");
                targetCount++;
            }
            if (id == 212)
                Check(found, "06:08 Y-button layout is recognized by compiled production glyph matcher");
            if (item.TryGetProperty("foodFile", out var foodFile))
            {
                using var food = new Bitmap(Path.Combine(hudFixtures, foodFile.GetString()!));
                Check(PixelGate("HasManagedFoodCraftingNavigationVisual", food),
                    $"incident {id}: food quick-crafting navigation is positively classified");
                using var dim = new Bitmap(800, 1000);
                using (var g = Graphics.FromImage(dim))
                using (var attributes = new System.Drawing.Imaging.ImageAttributes())
                {
                    attributes.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix00 = .4f, Matrix11 = .4f, Matrix22 = .4f });
                    g.DrawImage(food, new Rectangle(0, 0, 800, 1000), 0, 0, 800, 1000, GraphicsUnit.Pixel, attributes);
                }
                Check(!PixelGate("HasManagedFoodCraftingNavigationVisual", dim),
                    $"incident {id}: darkened menu is not an actionable food navigation screen");
                foodCount++;
            }
            corpusCount++;
        }
        Check(corpusCount == 209 && otherCount == 140 && targetCount == 5 && foodCount == 5,
            "compiled glyph corpus includes 209 real strips, 140 other screens, 5 target fields and 5 food menus");

        object Keys(string method, Rectangle home) => Activator.CreateInstance(keysType, all, null,
            new object[] { method, home, new Rectangle(693, 79, 31, 10), new Rectangle(762, 79, 25, 10), "test" }, null)!;
        var regular = Keys("glyph", new(642, 79, 31, 10));
        var shifted = Keys("glyph", new(593, 79, 29, 10));
        bool Consecutive(object a, object b) => (bool)Method(keysType, "IsConsecutiveWith", 1).Invoke(a, new[] { b })!;
        Check(Found(regular) && Found(shifted) && Consecutive(regular, Keys("glyph", new(643, 79, 31, 10))) &&
              !Consecutive(regular, shifted) && !Consecutive(regular, Keys("ocr", new(642, 79, 31, 10))) &&
              !Consecutive(regular, Keys("glyph", Rectangle.Empty)),
            "two frames must retain the same method and layout; route mixing, vanished keys and shifted layouts are refused");
    }
    Directory.Delete(hudFixtures, recursive: true);
    static Bitmap BlackFrame()
    {
        var bitmap = new Bitmap(800, 1000);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Black);
        return bitmap;
    }
    static void Paint(Bitmap frame, Rectangle bounds, Color color)
    {
        using var graphics = Graphics.FromImage(frame);
        using var brush = new SolidBrush(color);
        graphics.FillRectangle(brush, bounds);
    }

    // Use the real production pixel diff with the canonical 155x65 ROI.
    Type uiRuntime = production.GetType("DungeonVisionBot.ProductionUiRuntime", true)!;
    using (var beforeMove = BlackFrame())
    using (var afterMove = BlackFrame())
    {
        Paint(beforeMove, new Rectangle(20, 214, 135, 43),
            Color.FromArgb(0, 116, 134));
        MethodInfo measure = Method(uiRuntime, "MeasureVisualChangeRatio", 5);
        double vanishedRatio = (double)measure.Invoke(null, new object[] {
            beforeMove, afterMove, new Rectangle(15, 205, 155, 65), 3, 24 })!;
        Check(vanishedRatio > .12,
            "V3.1.65 vanished fixed pill changes substantial pixel fraction");
        double unchanged = (double)measure.Invoke(null, new object[] {
            beforeMove, beforeMove, new Rectangle(15, 205, 155, 65), 3, 24 })!;
        Check(unchanged == 0.0,
            "V3.1.65 unchanged pill is NOT mistaken for disappearance");
        Paint(afterMove, new Rectangle(20, 214, 135, 43),
            Color.FromArgb(0, 116, 134));
        Paint(afterMove, new Rectangle(20, 214, 12, 8),
            Color.FromArgb(0, 120, 138));
        double flicker = (double)measure.Invoke(null, new object[] {
            beforeMove, afterMove, new Rectangle(15, 205, 155, 65), 3, 24 })!;
        Check(flicker <= .012,
            "V3.1.65 minor pixel flicker is not false button disappearance");
    }

    // Reproduces the 19:35 actual travel popup's fixed green Space button.
    // OCR is intentionally unavailable in this screen-pixel test.
    using (var moveDialog = BlackFrame())
    {
        Paint(moveDialog, new Rectangle(405, 889, 189, 55),
            Color.FromArgb(0, 185, 90));
        Check(PixelGate("HasFacilityTravelConfirmationVisual", moveDialog) &&
              CallBoolean(travelPolicy, "CanConfirmManagedTravelPopupAfterMoveClick",
                  true, true, 0, false, false),
            "V3.1.68 19:35 green travel confirmation is visible and manager-policy-authorized");
        using var missing = BlackFrame();
        Check(!PixelGate("HasFacilityTravelConfirmationVisual", missing),
            "V3.1.68 no travel modal means no manager Space");
    }

    // V3.1.69 reproduces 19:35's wide green button + slate modal,
    // versus 20:03's riding STOP/skill HUD after Space. These are distinct.
    using (var realModal = BlackFrame())
    using (var travelHud = BlackFrame())
    using (var plainGreen = BlackFrame())
    {
        Paint(realModal, new Rectangle(175, 754, 450, 218),
            Color.FromArgb(37, 44, 59));
        Paint(realModal, new Rectangle(405, 889, 189, 55),
            Color.FromArgb(0, 185, 90));
        Check(PixelGate("HasManagedFacilityTravelConfirmationVisual", realModal),
            "V3.1.69 manager travel detector accepts slate-panel + wide right confirm on 800x1000");

        // Actual riding screenshot: bottom centered STOP circle plus green
        // skill circle on the right, neither a travel dialog.
        Paint(travelHud, new Rectangle(355, 830, 90, 83),
            Color.FromArgb(15, 205, 93));
        Paint(travelHud, new Rectangle(555, 844, 58, 61),
            Color.FromArgb(13, 190, 86));
        Check(!PixelGate("HasFacilityTravelConfirmationVisual", travelHud) &&
              !PixelGate("HasManagedFacilityTravelConfirmationVisual", travelHud),
            "V3.1.69 20:03 after-Space green STOP + skill HUD is NOT a managed travel popup");

        Paint(plainGreen, new Rectangle(405, 889, 189, 55),
            Color.FromArgb(0, 185, 90));
        Check(!PixelGate("HasManagedFacilityTravelConfirmationVisual", plainGreen),
            "V3.1.69 generic wide green confirmation without slate travel panel is blocked");
        using var missingConfirm = BlackFrame();
        Paint(missingConfirm, new Rectangle(175, 754, 450, 218),
            Color.FromArgb(37, 44, 59));
        Check(!PixelGate("HasManagedFacilityTravelConfirmationVisual", missingConfirm),
            "V3.1.69 slate dialog without positive green confirm stays blocked");
    }

    // Synthetic gold/teal field evidence now supplements (never replaces)
    // the two-frame K+I image template check on a managed K re-entry.
    // V3.1.71 manager F9 K menu: actual 06:15 field is green foliage
    // with a gold upper-right minimap and teal bottom-left K skill HUD.
    // The legacy generic green detector may see the foliage as a modal;
    // new F9-K detector may NEVER do so without a slate panel+confirm.
    using (var grassyField = BlackFrame())
    using (var realKModal = BlackFrame())
    using (var unknownTransition = BlackFrame())
    {
        Paint(grassyField, new Rectangle(300, 340, 480, 560),
            Color.FromArgb(104, 184, 67));
        Paint(grassyField, new Rectangle(680, 116, 104, 13),
            Color.FromArgb(215, 174, 56));
        Paint(grassyField, new Rectangle(21, 880, 48, 46),
            Color.FromArgb(0, 190, 145));
        Check(!PixelGate("HasBottomConfirmationModal", grassyField) &&
              !PixelGate("HasManagedKEntryBlockingModal", grassyField) &&
              !PixelGate("HasManagedKEntryFieldHudVisual", grassyField),
            "foliage/coloured blobs alone are neither a popup nor positive shortcut evidence");

        // The 16:43 field was positively recognized, but a separately
        // sampled facility/header-like bright region can coexist in a
        // foliage/world frame. It must not cancel the authorized K press.
        Paint(grassyField, new Rectangle(14, 42, 155, 46), Color.White);
        Paint(grassyField, new Rectangle(15, 144, 230, 48), Color.White);
        Check(PixelGate("HasFixedFacilityHeaderVisual", grassyField) &&
              !PixelGate("HasManagedKEntryFieldHudVisual", grassyField) &&
              !PixelGate("HasManagedKEntryBlockingModal", grassyField),
            "misleading facility anchors and coloured blobs cannot establish field authority");

        Paint(realKModal, new Rectangle(175, 754, 450, 218),
            Color.FromArgb(37, 44, 59));
        Paint(realKModal, new Rectangle(405, 889, 189, 55),
            Color.FromArgb(0, 185, 90));
        Check(PixelGate("HasManagedKEntryBlockingModal", realKModal) &&
              !PixelGate("HasManagedKEntryFieldHudVisual", realKModal),
            "V3.1.71 19:35 authentic slate popup plus wide confirm blocks managed K");

        Check(!PixelGate("HasManagedKEntryBlockingModal", unknownTransition) &&
              !PixelGate("HasManagedKEntryFieldHudVisual", unknownTransition),
            "V3.1.71 unknown/blank UI cannot authorize K without positive field HUD");
        // Real modal over a still-visible field HUD must stay blocked.
        Paint(grassyField, new Rectangle(175, 754, 450, 218),
            Color.FromArgb(37, 44, 59));
        Paint(grassyField, new Rectangle(405, 889, 189, 55),
            Color.FromArgb(0, 185, 90));
        Check(PixelGate("HasManagedKEntryBlockingModal", grassyField),
            "V3.1.71 actual popup takes precedence over field minimap and K icon");
    }

    // V3.1.72: F9 manager-only K navigation pixels. The 13:20 actual
    // six-card processing screenshot contains 3 independent low-saturation
    // caption regions across the bottom K tabs. OCR of the static "가공"
    // caption is avoided ONLY when this nav structure is stable twice.
    // Historical F9 HUD incidents: compare actual snapshots and masked
    // minimaps. Shortcut geometry must work across day/night HUD layouts.
    // These detectors alone never issue keys: managed K requires TWO frames,
    // positive K/I or stable Home/End/ESC, explicit menu/modal veto and fresh CLI idle.
    {
        string corpus = Path.Combine(AppContext.BaseDirectory, "managed-field-fixtures");
        string[] historical =
        {
            "field-grass-20261013-141648.png",
            "field-town-20261020-234501.png",
            "field-workshop-20261023-060800.png"
        };
        foreach (var file in historical)
        {
            using var field = new Bitmap(Path.Combine(corpus, file));
            Check(PixelGate("HasManagedKEntryFieldHudVisual", field) &&
                  !PixelGate("HasManagedKEntryBlockingModal", field) &&
                  !PixelGate("HasFixedProcessingHubVisual", field),
                "older F9 ordinary world remains positively detected: " + file);
        }

        // Re-run the CURRENT compiled shortcut glyph detector on the old
        // FULL screenshots, not only their logged 2/4 template scores.
        // Earlier builds had no flexible Home/End/ESC route. If the glyph
        // recognizer also fails, these frames remain safe-stop candidates.
        Type stableKeysType = production.GetType("DungeonVisionBot.ManagedWorldHudKeys", true)!;
        bool HomeEndPair(Rectangle home, Rectangle end) =>
            (bool)Method(stableKeysType, "HasHomeEndLayout", 2)
                .Invoke(null, new object[] { home, end })!;
        Check(HomeEndPair(new Rectangle(640, 78, 30, 12), new Rectangle(698, 78, 22, 12)),
            "known Home End pair remains evidence without ESC");
        Check(HomeEndPair(new Rectangle(590, 78, 30, 12), new Rectangle(698, 78, 22, 12)),
            "alternate Home End spacing remains evidence without ESC");
        Check(!HomeEndPair(Rectangle.Empty, new Rectangle(698, 78, 22, 12)) &&
              !HomeEndPair(new Rectangle(640, 78, 30, 12), Rectangle.Empty) &&
              !HomeEndPair(new Rectangle(640, 110, 30, 12), new Rectangle(698, 78, 22, 12)) &&
              !HomeEndPair(new Rectangle(640, 78, 30, 12), new Rectangle(740, 78, 22, 12)),
            "missing or misplaced shortcut labels cannot satisfy the Home End fallback");
        bool CurrentGlyphRoute(Bitmap image)
        {
            object keys = Method(screen, "DetectManagedWorldHudKeys", 1)
                .Invoke(null, new object[] { image })!;
            return (bool)stableKeysType.GetProperty("Found", all)!.GetValue(keys)!;
        }
        foreach (var filename in historical)
        {
            using var image = new Bitmap(Path.Combine(corpus, filename));
            bool shortcutGlyphs = CurrentGlyphRoute(image);
            Console.WriteLine("PAST F9 CURRENT GLYPH ROUTE: " +
                filename + "=" + shortcutGlyphs);
        }

        using var cave = new Bitmap(Path.Combine(corpus, "cave-20261026-174515.png"));
        bool caveIsWorld = PixelGate("HasManagedKEntryFieldHudVisual", cave);
        Check(CurrentGlyphRoute(cave),
            "17:45 actual cave world also has three stable Home/End/ESC glyph anchors");
        Check(caveIsWorld &&
              !PixelGate("HasManagedKEntryBlockingModal", cave) &&
              !PixelGate("HasFixedProcessingHubVisual", cave),
            "17:45 cave screenshot becomes independent field proof, not a processing hub or confirmation popup");
        Check(Has(ScreenCalls("HasManagedKEntryFieldHudVisual", 1),
                "DetectManagedWorldHudKeys") &&
              Has(ScreenCalls("EnterFacilityCoreAsync", 3), "WaitForManagedFacilityExitAsync") &&
              Has(ScreenCalls("EnterFacilityCoreAsync", 3), "RequireManagedIdleAsync") &&
              Has(ScreenCalls("VerifyManagedKFrameAsync", 2), "ClassifyManagedProductionSceneAsync"),
            "shortcut proof reaches exit observation, CLI and final input guards");
        Check(screen.GetMethod("HasManagedBlueMinimapRingVisual", all) is null &&
              screen.GetMethod("HasManagedKEntryNonGoldFieldHudVisual", all) is null,
            "minimap rim detectors are completely removed, not retained as fallback");
        using var caveNight = new Bitmap(Path.Combine(corpus, "cave-20261026-190933.png"));
        Check(PixelGate("HasManagedKEntryFieldHudVisual", caveNight),
            "historical night cave uses shortcut layout without a minimap condition");
        string[] incidents = {
            "field-workshop-20261031-022454.png",
            "field-workshop-20261031-070147.png"
        };
        foreach (string file in historical.Concat(incidents).Concat(new[] {
            "cave-20261026-174515.png", "cave-20261026-190933.png" }))
        {
            using var original = new Bitmap(Path.Combine(corpus, file));
            using var masked = new Bitmap(original);
            Paint(masked, new Rectangle(640, 94, 160, 145), Color.Black);
            Check(PixelGate("HasManagedKEntryFieldHudVisual", original) &&
                  PixelGate("HasManagedKEntryFieldHudVisual", masked),
                "field proof is independent of the entire minimap: " + file);
            using var noK = new Bitmap(masked);
            using var noI = new Bitmap(masked);
            using var noUpper = new Bitmap(masked);
            Paint(noK, new Rectangle(50, 905, 40, 40), Color.Black);
            Paint(noI, new Rectangle(755, 905, 45, 40), Color.Black);
            Paint(noUpper, new Rectangle(550, 70, 250, 30), Color.Black);
            Check(!PixelGate("HasManagedKEntryFieldHudVisual", noK) &&
                  !PixelGate("HasManagedKEntryFieldHudVisual", noI) &&
                  !PixelGate("HasManagedKEntryFieldHudVisual", noUpper),
                "missing independent shortcut anchors remain blocked: " + file);
            Check(PixelGate("HasManagedKIShortcutGlyphs", original) &&
                  PixelGate("HasManagedKIShortcutGlyphs", noUpper) &&
                  !PixelGate("HasManagedKIShortcutGlyphs", noK) &&
                  !PixelGate("HasManagedKIShortcutGlyphs", noI),
                "F9 K/I exact lower glyphs survive Home/End/ESC removal, but never missing K/I: " + file);
        }
        using (var workshopKeys = BlackFrame())
        using (var workshopK = new Bitmap(Path.Combine(AppContext.BaseDirectory, "abyss", "templates", "managed_k_key_workshop.png")))
        using (var shortcutI = new Bitmap(Path.Combine(AppContext.BaseDirectory, "abyss", "templates", "managed_i_key.png")))
        {
            using (var graphics = Graphics.FromImage(workshopKeys))
            {
                graphics.DrawImageUnscaled(workshopK, 61, 916);
                graphics.DrawImageUnscaled(shortcutI, 770, 916);
            }
            Check(PixelGate("HasManagedKIShortcutGlyphs", workshopKeys),
                "workshop K glyph and existing I glyph pass in their fixed HUD areas");
            Paint(workshopKeys, new Rectangle(755, 905, 45, 40), Color.Black);
            Check(!PixelGate("HasManagedKIShortcutGlyphs", workshopKeys),
                "workshop K glyph alone never establishes K/I");
        }
        using var wrongSize = new Bitmap(799, 1000);
        using var empty = BlackFrame();
        Check(!PixelGate("HasManagedKEntryFieldHudVisual", wrongSize) &&
              !PixelGate("HasManagedKEntryFieldHudVisual", empty),
            "wrong viewport and empty frame cannot authorize K");
        using var hub = new Bitmap(Path.Combine(AppContext.BaseDirectory,
            "facility-hub-fixtures", "hub-wood-20261026-161326.png"));
        Check(!PixelGate("HasManagedKEntryFieldHudVisual", hub),
            "actual processing hub cannot impersonate upper/lower shortcuts");
        using var blockedModal = new Bitmap(caveNight);
        Paint(blockedModal, new Rectangle(175, 754, 450, 218), Color.FromArgb(37, 44, 59));
        Paint(blockedModal, new Rectangle(405, 889, 189, 55), Color.FromArgb(0, 185, 90));
        Check(PixelGate("HasManagedKEntryBlockingModal", blockedModal),
            "night cave with a positive travel confirmation is blocked before any K");
        Check(CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
                true, true, true, true, true, true, false, false) &&
              !CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
                true, true, true, true, true, false, false, false) &&
              !CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
                true, true, true, true, true, true, true, false) &&
              !CallBoolean(screen, "CanAuthorizeManagedKFieldFallback",
                true, true, true, true, true, true, false, true),
            "night field still needs 2 K/I + field frames and rejects modal/menu");
    }

    using (var kBar = BlackFrame())
    using (var world = BlackFrame())
    using (var hub = BlackFrame())
    {
        Paint(kBar, new Rectangle(231, 955, 60, 21), Color.FromArgb(165, 165, 165));
        Paint(kBar, new Rectangle(427, 955, 50, 21), Color.FromArgb(165, 165, 165));
        Paint(kBar, new Rectangle(509, 955, 57, 21), Color.FromArgb(165, 165, 165));
        Check(PixelGate("HasManagedProcessingBottomTabVisual", kBar),
            "V3.1.72 K bottom nav uses three independent neutral labels without OCR");

        Paint(world, new Rectangle(0, 100, 800, 800),
            Color.FromArgb(96, 179, 59));
        Paint(world, new Rectangle(680, 116, 104, 13),
            Color.FromArgb(215, 174, 56));
        Paint(world, new Rectangle(21, 880, 48, 46),
            Color.FromArgb(0, 190, 145));
        Check(!PixelGate("HasManagedProcessingBottomTabVisual", world) &&
              !PixelGate("HasManagedKEntryFieldHudVisual", world),
            "vegetation and coloured blobs cannot impersonate navigation tabs or shortcut glyphs");

        Paint(hub, new Rectangle(0, 0, 800, 1000),
            Color.FromArgb(75, 66, 55));
        Paint(hub, new Rectangle(65, 52, 48, 22), Color.White);
        for (int row = 0; row < 2; row++)
        for (int column = 0; column < 3; column++)
        {
            Paint(hub, new Rectangle(40 + column * 242, 140 + row * 345,
                236, 290), Color.FromArgb(24, 23, 29));
        }
        for (int column = 0; column < 3; column++)
        {
            Paint(hub, new Rectangle(119 + column * 242, 252, 94, 20), Color.White);
            Paint(hub, new Rectangle(119 + column * 242, 597, 94, 20), Color.White);
        }
        Paint(hub, new Rectangle(231, 955, 60, 21), Color.FromArgb(165, 165, 165));
        Paint(hub, new Rectangle(427, 955, 50, 21), Color.FromArgb(165, 165, 165));
        Paint(hub, new Rectangle(509, 955, 57, 21), Color.FromArgb(165, 165, 165));
        Paint(hub, new Rectangle(347, 936, 38, 32), Color.FromArgb(28, 189, 211));
        Check(PixelGate("HasFixedProcessingHubVisual", hub) &&
              !PixelGate("HasManagedProcessingBottomTabVisual", hub),
            "V3.1.72 real six-card hub must win over persistent bottom K bar");
        using var modal = BlackFrame();
        Paint(modal, new Rectangle(175, 754, 450, 218),
            Color.FromArgb(37, 44, 59));
        Paint(modal, new Rectangle(405, 889, 189, 55),
            Color.FromArgb(0, 185, 90));
        Check(PixelGate("HasManagedKEntryBlockingModal", modal) &&
              !PixelGate("HasManagedProcessingBottomTabVisual", modal),
            "V3.1.72 panel+confirm blocks tab even without OCR");
        using var wrongSize = new Bitmap(799, 1000);
        Check(!PixelGate("HasManagedProcessingBottomTabVisual", wrongSize),
            "V3.1.72 unknown client size can never authorize a fixed K tab");
    }

    using (var receive = BlackFrame())
    {
        // Actual V3.1.65 failure screenshot: blue capsule at y~260, not y~330.
        Paint(receive, new Rectangle(25, 258, 80, 28), Color.FromArgb(25, 108, 175));
        Check(PixelGate("HasCollectButtonVisual", receive),
            "V3.1.66 actual live 800x1000 blue collect button row is in recognition ROI");
        using var missing = BlackFrame();
        Check(!PixelGate("HasCollectButtonVisual", missing),
            "V3.1.66 ROI stays negative when blue collect control absent");
    }

    using (var empty = BlackFrame())
    {
        Check(!PixelGate("HasFacilityMoveButtonVisual", empty) &&
              !PixelGate("HasCollectButtonVisual", empty) &&
              !PixelGate("HasBottomConfirmationModal", empty),
            "real visual detectors reject an empty transition frame");
    }
    using (var move = BlackFrame())
    {
        Paint(move, new Rectangle(20, 214, 135, 43), Color.FromArgb(0, 116, 134));
        Check(PixelGate("HasFacilityMoveButtonVisual", move),
            "real move detector recognizes the fixed teal pill and click anchor");
        Check(!PixelGate("HasBottomConfirmationModal", move),
            "real teal move screen is not a completion confirmation popup");
    }
    // Both 2026-10-23 incident screenshots used to yield move=true from
    // background colour alone. Invoke the actual compiled screen detector,
    // and retain a real remote-button positive from the 17:21 incident.
    string moveFixtures = Path.Combine("tests", "altering-screen-integration",
        "facility-move-fixtures");
    // Actual V3.2.58 incident: gray underground minimap, name/currency at
    // the header anchors. No CLI activity or work counts are inferred here.
    using (var field = new Bitmap(Path.Combine(moveFixtures,
        "field-metal-20261024-033339.png")))
    {
        Check(PixelGate("HasWorldHudForFacilityVeto", field) &&
              !PixelGate("HasFixedFacilityHeaderVisual", field) &&
              !PixelGate("HasFacilityPanelStructureVisual", field) &&
              !PixelGate("HasFacilityQueueSlotStructureVisual", field) &&
              !PixelGate("HasVerifiedFacilityMoveClickScreen", field),
            "03:33 real underground field cannot prove a facility from name/currency");
        foreach (string cache in new[] { "_repeatOcrFreeFacilityTitle", "_postTravelProvenFacilityTitle" })
        {
            object probe = RuntimeHelpers.GetUninitializedObject(screen);
            screen.GetField(cache, all)!.SetValue(probe, "금속 가공");
            var pending = (Task)Method(screen, "FindFacilityHeaderAsync", 3)
                .Invoke(probe, new object[] { field, "금속 가공", CancellationToken.None })!;
            await pending;
            Check(pending.GetType().GetProperty("Result")!.GetValue(pending) is null,
                "real field rejects stale " + cache + " before OCR or movement");
        }
        // A gray minimap can lose its Home/End/ESC glyphs or change HUD
        // layout. No HUD veto on its own must ever turn a bright world label
        // into the facility UI required by a fixed-coordinate input.
        using (var hiddenHud = new Bitmap(field))
        {
            using (var graphics = Graphics.FromImage(hiddenHud))
                graphics.FillRectangle(Brushes.Black, new Rectangle(550, 65, 250, 42));
            Check(!PixelGate("HasFacilityPanelStructureVisual", hiddenHud) &&
                  !PixelGate("HasVerifiedFacilityMoveClickScreen", hiddenHud),
                "03:33 world frame with missing shortcut glyphs still cannot authorize move click");
        }
        object uncached = RuntimeHelpers.GetUninitializedObject(screen);
        var noOcr = (Task)Method(screen, "FindFacilityHeaderAsync", 3)
            .Invoke(uncached, new object[] { field, "금속 가공", CancellationToken.None })!;
        await noOcr;
        Check(noOcr.GetType().GetProperty("Result")!.GetValue(noOcr) is null,
            "uncached real field also rejects header without accessing uninitialized OCR");
    }
    foreach (var (file, expectedMove, recordedChange) in new[] {
        ("onsite-leather-20261023-150720.png", false, .629),
        ("onsite-metal-20261023-153131.png", false, .681),
        ("remote-wood-20261007-172137.png", true, 0.0),
        ("remote-wood-20261024-153253.png", true, 0.0) })
    {
        using var actual = new Bitmap(Path.Combine(moveFixtures, file));
        bool actualMove = PixelGate("HasFacilityMoveButtonVisual", actual);
        Check(PixelGate("HasFacilityPanelStructureVisual", actual),
            $"real {file}: category pill and three product cards independently prove facility panel");
        Check(PixelGate("HasVerifiedFacilityMoveClickScreen", actual),
            $"real {file}: facility layout plus independent control permits safe move-entry verification");
        Check(actualMove == expectedMove,
            $"incident {file}: production move detector distinguishes background from remote pill");
        if (expectedMove)
        {
            // A real remote pill must win even if an X-like overlay is seen.
            using var closeFrame = new Bitmap(Path.Combine(moveFixtures,
                "onsite-metal-20261023-153131.png"));
            using var remoteWithClose = new Bitmap(actual);
            using (var graphics = Graphics.FromImage(remoteWithClose))
                graphics.DrawImage(closeFrame, new Rectangle(744, 42, 44, 44),
                    new Rectangle(744, 42, 44, 44), GraphicsUnit.Pixel);
            Check(PixelGate("HasOnsiteCloseButtonVisual", remoteWithClose) &&
                  PixelGate("HasFacilityMoveButtonVisual", remoteWithClose),
                "real remote pill is never canceled by an unrelated close-X signal");
            continue;
        }

        bool header = PixelGate("HasFixedFacilityHeaderVisual", actual);
        bool onsiteClose = PixelGate("HasOnsiteCloseButtonVisual", actual);
        bool popup = PixelGate("HasFacilityTravelConfirmationVisual", actual) ||
            PixelGate("HasBottomConfirmationModal", actual);
        Check(header && onsiteClose && !popup,
            $"incident {file}: independent facility/close/modal anchors remain intact");
        // Recorded change is an observed log scalar; the baseline frame is
        // unavailable. CLI idle below is INJECTED, never claimed as image data.
        bool PixelArrival(bool click, double change, bool visible, bool x,
            bool? moving, bool modal) => CallBoolean(travelPolicy,
                "HasVerifiedFixedMovePixelDisappearance", click, change,
                visible, x, actualMove, moving, modal);
        Check(PixelArrival(true, recordedChange, header, onsiteClose, false, popup) &&
              !PixelArrival(false, recordedChange, header, onsiteClose, false, popup) &&
              !PixelArrival(true, 0.0, header, onsiteClose, false, popup) &&
              !PixelArrival(true, recordedChange, false, onsiteClose, false, popup) &&
              !PixelArrival(true, recordedChange, header, false, false, popup) &&
              !PixelArrival(true, recordedChange, header, onsiteClose, null, popup) &&
              !PixelArrival(true, recordedChange, header, onsiteClose, true, popup) &&
              !PixelArrival(true, recordedChange, header, onsiteClose, false, true),
            $"incident {file}: pixel-arrival path opens only with independent evidence and known idle CLI");
    }
    // Regression for the historical remote teal-pill false negative:
    // the seven-slot lane, header, category pill and three card panels remain
    // structurally present even after deliberately masking the pill.
    using (var remote = new Bitmap(Path.Combine(moveFixtures,
        "remote-wood-20261007-172137.png")))
    using (var pillMiss = new Bitmap(remote))
    {
        using (var g = Graphics.FromImage(pillMiss))
        using (var b = new SolidBrush(remote.GetPixel(180, 230)))
            g.FillRectangle(b, new Rectangle(15, 205, 155, 65));
        Check(!PixelGate("HasFacilityMoveButtonVisual", pillMiss) &&
              !PixelGate("HasOnsiteCloseButtonVisual", pillMiss) &&
              PixelGate("HasFacilityPanelStructureVisual", pillMiss) &&
              PixelGate("HasFacilityQueueSlotStructureVisual", pillMiss) &&
              PixelGate("HasVerifiedFacilityMoveClickScreen", pillMiss),
            "remote facility remains input-eligible when teal pill pixels are missed but work-ring structure is intact");
    }
    // 2026-11-09 18:13: a normal metal facility's green backdrop was
    // counted as a confirmation popup. Keep a public reviewed facility
    // fixture and reproduce ONLY that background; no private log image.
    using (var greenFacility = new Bitmap(Path.Combine(moveFixtures,
        "remote-wood-20261007-172137.png")))
    {
        Paint(greenFacility, new Rectangle(100, 875, 600, 125),
            Color.FromArgb(35, 92, 25));
        Check(!PixelGate("HasFacilityTravelConfirmationVisual", greenFacility) &&
              !PixelGate("HasBottomConfirmationModal", greenFacility) &&
              PixelGate("HasVerifiedFacilityEntryScreen", greenFacility) &&
              PixelGate("HasVerifiedFacilityMoveClickScreen", greenFacility),
            "18:13 full facility plus green scenery is eligible without a false confirmation veto");
        // A real rectangular control remains blocking on the same facility.
        Paint(greenFacility, new Rectangle(175, 754, 450, 218),
            Color.FromArgb(37, 44, 59));
        Paint(greenFacility, new Rectangle(405, 889, 189, 55),
            Color.FromArgb(0, 185, 90));
        Check(PixelGate("HasFacilityTravelConfirmationVisual", greenFacility) &&
              PixelGate("HasBottomConfirmationModal", greenFacility) &&
              !PixelGate("HasVerifiedFacilityEntryScreen", greenFacility),
            "18:13 fix still blocks an actual travel confirmation over the facility");
    }
    // 2026-10-28 14:38 muted metal move button incident. The private log
    // screenshot is intentionally NOT committed to this public repository.
    // Recreate its gray-blue bounded pill and low-contrast/absent work rings
    // on an existing, reviewed facility layout. Do not relax the world veto.
    using (var mutedMetalStyle = new Bitmap(Path.Combine(moveFixtures,
        "remote-wood-20261007-172137.png")))
    {
        // Preserve the header, category pill and three product-card interiors.
        // Hide all historical teal/queue proofs to force the new evidence path.
        Paint(mutedMetalStyle, new Rectangle(15, 205, 690, 150),
            Color.FromArgb(28, 29, 36));
        Paint(mutedMetalStyle, new Rectangle(23, 217, 126, 37),
            Color.FromArgb(82, 108, 125));
        // Neutral text strokes inside the fixed bounded pill; pixel proof
        // deliberately does not depend on machine-specific Korean fonts/OCR.
        for (int x = 50; x <= 120; x += 14)
            Paint(mutedMetalStyle, new Rectangle(x, 226, 6, 15),
                Color.FromArgb(225, 225, 225));

        Check(PixelGate("HasFixedFacilityHeaderVisual", mutedMetalStyle) &&
              PixelGate("HasFacilityPanelStructureVisual", mutedMetalStyle) &&
              !PixelGate("HasFacilityMoveButtonVisual", mutedMetalStyle) &&
              !PixelGate("HasFacilityQueueSlotStructureVisual", mutedMetalStyle) &&
              !PixelGate("HasOnsiteCloseButtonVisual", mutedMetalStyle),
            "14:38 synthetic gray move pill retains facility anchors but loses legacy teal/X/ring proof");
        Check(PixelGate("HasMutedFacilityMovePillVisual", mutedMetalStyle) &&
              PixelGate("HasVerifiedFacilityEntryScreen", mutedMetalStyle) &&
              PixelGate("HasVerifiedFacilityMoveClickScreen", mutedMetalStyle),
            "14:38 gray move pill allows facility entry and verified move boundary only with full-panel proof");
        Check(!PixelGate("HasBottomConfirmationModal", mutedMetalStyle) &&
              !PixelGate("HasFacilityTravelConfirmationVisual", mutedMetalStyle),
            "14:38 muted move pill never impersonates a travel/confirm modal");
        object mutedProbe = RuntimeHelpers.GetUninitializedObject(screen);
        var mutedPositive = (Task<bool>)Method(screen,
            "HasFacilityMoveButtonPositiveEvidenceAsync", 2).Invoke(mutedProbe,
            new object[] { mutedMetalStyle, CancellationToken.None })!;
        Check(await mutedPositive,
            "14:38 existing receipt/non-forced path accepts independently bounded gray move control without OCR");
        Check(Has(ScreenCalls("EnterFacilityCoreAsync", 3),
                  "HasVerifiedFacilityEntryScreen") &&
              Has(ScreenCalls("TravelToFacilityAsync", 5),
                  "HasVerifiedFacilityMoveClickScreen"),
            "real compiled navigation and input boundary both use independently verified full facility proof");

        using var noText = new Bitmap(mutedMetalStyle);
        Paint(noText, new Rectangle(46, 220, 90, 30),
            Color.FromArgb(82, 108, 125));
        Check(!PixelGate("HasMutedFacilityMovePillVisual", noText) &&
              !PixelGate("HasVerifiedFacilityMoveClickScreen", noText),
            "gray background fill without independent bright pill label cannot authorize an input");
    }
    using (var falseMutedField = BlackFrame())
    {
        Paint(falseMutedField, new Rectangle(23, 217, 126, 37),
            Color.FromArgb(82, 108, 125));
        for (int x = 50; x <= 120; x += 14)
            Paint(falseMutedField, new Rectangle(x, 226, 6, 15),
                Color.White);
        Check(!PixelGate("HasVerifiedFacilityEntryScreen", falseMutedField) &&
              !PixelGate("HasVerifiedFacilityMoveClickScreen", falseMutedField),
            "world/transition frame cannot use a lone gray pill for a facility or a fixed-coordinate click");
    }
    // Bright fake facility anchors on an ordinary field are insufficient,
    // even when HUD templates are absent. No real pill/X -> no coordinate.
    using (var fakeFacility = BlackFrame())
    {
        Paint(fakeFacility, new Rectangle(14, 42, 155, 46), Color.White);
        Paint(fakeFacility, new Rectangle(15, 144, 230, 48), Color.White);
        Check(!PixelGate("HasVerifiedFacilityMoveClickScreen", fakeFacility),
            "white world name/currency at both header anchors cannot authorize move without facility UI");
    }
    foreach (var colour in new[] {
        Color.FromArgb(25, 108, 175), Color.FromArgb(28, 166, 230) })
    {
        using var blueAtAnchor = BlackFrame();
        Paint(blueAtAnchor, new Rectangle(20, 214, 135, 43), colour);
        Check(!PixelGate("HasFacilityMoveButtonVisual", blueAtAnchor),
            "blue receive fill at move anchor cannot become remote-move proof");
    }
    using (var flatTeal = BlackFrame())
    {
        Paint(flatTeal, new Rectangle(15, 205, 155, 65), Color.FromArgb(0, 58, 67));
        Check(!PixelGate("HasFacilityMoveButtonVisual", flatTeal),
            "flat teal background has no bounded pill even when shape and anchor colours match");
    }
    using (var gradient = BlackFrame())
    {
        for (int y = 205; y < 270; y++)
            Paint(gradient, new Rectangle(15, y, 155, 1),
                Color.FromArgb(0, 35 + (y - 205) / 2, 40 + (y - 205) / 2));
        Check(!PixelGate("HasFacilityMoveButtonVisual", gradient),
            "monotonic teal gradient cannot supply upper and lower pill edges");
    }
    using (var dimMove = BlackFrame())
    {
        Paint(dimMove, new Rectangle(20, 214, 135, 43), Color.FromArgb(0, 58, 67));
        Check(PixelGate("HasFacilityMoveButtonVisual", dimMove) &&
              !CallBoolean(travelPolicy, "HasVerifiedFixedMovePixelDisappearance",
                  true, .629, true, true, true, false, false),
            "dim bounded remote pill remains positive and blocks pixel-arrival proof");
    }
    using (var wrongSize = new Bitmap(799, 1000))
    {
        Paint(wrongSize, new Rectangle(20, 214, 135, 43), Color.FromArgb(0, 116, 134));
        Check(!PixelGate("HasFacilityMoveButtonVisual", wrongSize),
            "unknown client geometry cannot prove the fixed remote control");
    }
    using (var blue = BlackFrame())
    {
        Paint(blue, new Rectangle(20, 285, 80, 45), Color.FromArgb(28, 166, 230));
        Check(PixelGate("HasCollectButtonVisual", blue),
            "real blue receive detector sees a stabilized receive-button shape");
        Check(!PixelGate("HasBottomConfirmationModal", blue),
            "real blue receive prompt does not masquerade as completion result");
    }
    using (var completionFrame = BlackFrame())
    {
        Paint(completionFrame, new Rectangle(400, 865, 205, 80), Color.FromArgb(0, 185, 25));
        Check(PixelGate("HasBottomConfirmationModal", completionFrame),
            "real completion modal detector sees green result confirmation");
        Check(!PixelGate("HasCollectButtonVisual", completionFrame),
            "real completion modal cannot be mistaken for another blue receipt");
    }

    // F04 synthetic 800x1000 representation of the actual 07:00 result.
    // Test one anchor at a time; green-only/travel panels must NEVER
    // accidentally look like a complete processing reward screen.
    using (var result = BlackFrame())
    {
        Paint(result, new Rectangle(180, 921, 440, 56), Color.FromArgb(0, 185, 90));
        Check(!PixelGate("HasManagedCompletionResultVisual", result),
            "generic green result popup is not a processing reward layout");
        Paint(result, new Rectangle(340, 78, 135, 105), Color.FromArgb(22, 103, 226));
        Check(!PixelGate("HasManagedCompletionResultVisual", result),
            "blue glow plus generic green popup without title/cards cannot authorize Space");
        Paint(result, new Rectangle(340, 217, 112, 23), Color.White);
        Check(!PixelGate("HasManagedCompletionResultVisual", result),
            "blue chest glow plus white heading alone is insufficient without reward cards");
        Paint(result, new Rectangle(102, 405, 53, 58), Color.FromArgb(24, 154, 215));
        Paint(result, new Rectangle(372, 405, 53, 58), Color.FromArgb(24, 154, 215));
        Paint(result, new Rectangle(640, 405, 53, 58), Color.FromArgb(24, 154, 215));
        Check(!PixelGate("HasManagedCompletionResultVisual", result),
            "blue halo, heading and rewards without the wooden processing chest are not sufficient");
        Paint(result, new Rectangle(360, 108, 84, 77), Color.FromArgb(154, 101, 45));
        Check(PixelGate("HasManagedCompletionResultVisual", result) &&
              PixelGate("HasBottomConfirmationModal", result),
            "verified fixed blue halo + wooden chest + heading + reward cards + green confirms real result without OCR");
        Check(PixelGate("HasManagedSceneReceiptResultVisual", result),
            "scene classifier accepts the full reward layout with confirmation");
        Paint(result, new Rectangle(180, 921, 440, 56), Color.Black);
        Check(PixelGate("HasManagedCompletionResultVisual", result) &&
              !PixelGate("HasManagedSceneReceiptResultVisual", result),
            "reward colors without a confirmation control cannot override field as ReceiptResult");
        // A wrong client size must not be trusted even with painted anchors.
        using var badSize = new Bitmap(799, 1000);
        Check(!PixelGate("HasManagedCompletionResultVisual", badSize),
            "reward pixel shortcut never operates on an unknown client size");
    }

    // V3.1.63: synthetic 800x1000 regression for the actual 13:20
    // six-card hub screenshot. The bottom '가공' tab is ALSO present in this
    // view, so it must never be mistaken for the preceding K navigation menu.
    using (var hub = BlackFrame())
    {
        Paint(hub, new Rectangle(0, 0, 800, 1000), Color.FromArgb(75, 66, 55));
        Paint(hub, new Rectangle(342, 926, 61, 35), Color.White);
        Check(!PixelGate("HasFixedProcessingHubVisual", hub),
            "V3.1.63 persistent bottom K tab alone is not a processing hub");

        Paint(hub, new Rectangle(65, 52, 48, 22), Color.White);
        for (int row = 0; row < 2; row++)
        for (int column = 0; column < 3; column++)
        {
            int x = 40 + column * 242, y = 140 + row * 345;
            Paint(hub, new Rectangle(x, y, 236, 290), Color.FromArgb(24, 23, 29));
        }
        Check(!PixelGate("HasFixedProcessingHubVisual", hub),
            "V3.1.63 dark card shapes without independent titles cannot prove hub");

        for (int column = 0; column < 3; column++)
            Paint(hub, new Rectangle(119 + column * 242, 252, 94, 20), Color.White);
        Check(!PixelGate("HasFixedProcessingHubVisual", hub),
            "V3.1.63 header plus first card row alone cannot prove full six-card hub");

        for (int column = 0; column < 3; column++)
            Paint(hub, new Rectangle(119 + column * 242, 597, 94, 20), Color.White);
        // 10/28 real incident showed '방어구' crafting on a four-column
        // product grid, but the old hub heuristic could approve its bright
        // heading + card shapes. Even ALL six mock card anchors must NOT
        // authorize a card click without the three K footer labels.
        Check(!PixelGate("HasFixedProcessingHubVisual", hub),
            "10:41 armour-like item grid without processing footer cannot impersonate six-card hub");
        Paint(hub, new Rectangle(231, 955, 60, 21), Color.FromArgb(165, 165, 165));
        Paint(hub, new Rectangle(427, 955, 50, 21), Color.FromArgb(165, 165, 165));
        Paint(hub, new Rectangle(509, 955, 57, 21), Color.FromArgb(165, 165, 165));
        Check(!PixelGate("HasFixedProcessingHubVisual", hub),
            "10:41 six-card lookalike with neutral K tabs but no active cyan 가공 remains blocked");
        Paint(hub, new Rectangle(347, 936, 38, 32), Color.FromArgb(28, 189, 211));
        Check(PixelGate("HasFixedProcessingHubVisual", hub),
            "V3.1.63 real-style six-card hub with active cyan 가공 and 3-label footer is recognized");
        using (var wrongActiveTab = new Bitmap(hub))
        {
            Paint(wrongActiveTab, new Rectangle(328, 929, 76, 62), Color.FromArgb(24, 23, 29));
            Paint(wrongActiveTab, new Rectangle(428, 936, 38, 32), Color.FromArgb(28, 189, 211));
            Check(!PixelGate("HasFixedProcessingHubVisual", wrongActiveTab),
                "10:41 other K-page active tab cannot impersonate processing hub");
        }
        using (var armourLookalike = new Bitmap(hub))
        {
            Paint(armourLookalike, new Rectangle(200, 934, 405, 66),
                Color.FromArgb(24, 23, 29));
            Check(!PixelGate("HasFixedProcessingHubVisual", armourLookalike),
                "10:41 full card-grid lookalike loses hub proof when K footer is absent");
        }
        Check(!PixelGate("HasFixedFacilityHeaderVisual", hub),
            "V3.1.63 six-card hub is not the selected single-facility screen");

        object hubProbe = RuntimeHelpers.GetUninitializedObject(screen);
        var hubTask = (Task<bool>)Method(screen, "IsProcessingHubAsync", 2)
            .Invoke(hubProbe, new object[] { hub, CancellationToken.None })!;
        Check(await hubTask,
            "V3.1.63 real hub screen state resolves visually without OCR runtime");
        Check(Has(ScreenCalls("EnterFacilityCoreAsync", 3), "IsProcessingHubAsync"),
            "V3.1.63 real facility entry checks hub before K-menu selection");
        // The navigation predicate is compiled as a nested async lambda;
        // its IsProcessingHubAsync call does NOT live in the outer method IL.
        Check(Has(ScreenCalls("WaitForProcessingNavigationReadyAsync", 3), "WaitForScreenStateAsync") &&
              Has(ScreenCalls("IsProcessingHubAsync", 2), "HasFixedProcessingHubVisual"),
            "V3.1.63 navigation polling and real visual hub detector remain connected");

        using var wrongSize = new Bitmap(799, 1000);
        Check(!PixelGate("HasFixedProcessingHubVisual", wrongSize),
            "V3.1.63 fixed hub shortcut rejects unknown client dimensions");
    }

    // Real 2026-10-26 16:13:26 incident: after K recovery the application
    // was back on the six-card hub, but the ordinary three navigation passes
    // were exhausted. The fourth pass is only authorized for THIS proven hub;
    // it may click the same verified facility card at a distinct body point.
    {
        Type layout = production.GetType("FishingAutomation.AlteringFacilityLayout", true)!;
        var titleMethod = Method(layout, "TitleArea", 1);
        var alternateMethod = Method(layout, "AlternateCardClickPoint", 1);
        var safeMethod = Method(layout, "IsSafeAlternateCardClick", 3);
        var policyMethod = Method(layout, "CanRecoverFinalHubSelection", 4);
        string fixture = Path.Combine(AppContext.BaseDirectory,
            "facility-hub-fixtures", "hub-wood-20261026-161326.png");
        using var recordedHub = new Bitmap(fixture);
        Check(PixelGate("HasFixedProcessingHubVisual", recordedHub) &&
              !PixelGate("HasFixedFacilityHeaderVisual", recordedHub),
            "16:13 real incident ends on a positive six-card processing hub, not the target facility");
        bool CanRecover(bool kIssued, int priorClicks, bool fixedHub, bool modal) =>
            (bool)policyMethod.Invoke(null, new object[] { kIssued, priorClicks, fixedHub, modal })!;
        Check(CanRecover(true, 1, true, false) &&
              !CanRecover(false, 1, true, false) &&
              !CanRecover(true, 0, true, false) &&
              !CanRecover(true, 2, true, false) &&
              !CanRecover(true, 1, false, false) &&
              !CanRecover(true, 1, true, true),
            "last navigation pass is allowed only for one previous card click, issued K and verified popup-free hub");
        foreach (string facility in new[]
                 { "금속 가공", "목재 가공", "가죽 가공", "옷감 가공", "약품 가공", "식재료 가공" })
        {
            var title = (Rectangle)titleMethod.Invoke(null, new object[] { facility })!;
            Point original = new(title.Left + title.Width / 2,
                title.Top + title.Height / 2);
            Point alternate = (Point)alternateMethod.Invoke(null,
                new object[] { facility })!;
            bool Safe(Point next) => (bool)safeMethod.Invoke(null,
                new object[] { facility, original, next })!;
            Check(Safe(alternate) && !title.Contains(alternate) &&
                  !Safe(original) && !Safe(new Point(30, 950)) &&
                  !Safe(new Point(original.X, original.Y + 4)),
                "facility retry uses a distinct bounded body point, never original title or off-card click: " + facility);
        }
        // V3.3.31 21:32 real failure: first hub selection was not yet issued.
        // The old one-card recovery guard correctly rejects zero previous clicks,
        // but a NEW positive six-card hub after verified Esc->WorldHud->K
        // is permitted ONE FIRST card selection, without a second K.
        var firstCardMethod = Method(layout, "CanSelectFirstCardAfterVerifiedKReturn", 4);
        bool MaySelectFirst(bool kAfterForeignExit, int previousClicks,
            bool exactHub, bool blocked) =>
            (bool)firstCardMethod.Invoke(null,
                new object[] { kAfterForeignExit, previousClicks, exactHub, blocked })!;
        Check(MaySelectFirst(true, 0, true, false) &&
              !CanRecover(true, 0, true, false) &&
              !MaySelectFirst(false, 0, true, false) &&
              !MaySelectFirst(true, 1, true, false) &&
              !MaySelectFirst(true, 2, true, false) &&
              !MaySelectFirst(true, 0, false, false) &&
              !MaySelectFirst(true, 0, true, true),
            "V3.3.31 21:32 Esc-WorldHud-final-K positive hub permits ONLY the first verified facility card");
        foreach (int previousClicks in new[] { 0, 1, 2 })
        foreach (bool K in new[] { false, true })
        foreach (bool hub in new[] { false, true })
        foreach (bool modal in new[] { false, true })
            Check(MaySelectFirst(K, previousClicks, hub, modal) ==
                  (K && previousClicks == 0 && hub && !modal),
                "V3.3.31 first-card recovery preserves zero-click/modal/hub authority");
        // Compiled IL contains method calls, not source-local variable names.
        // Provenance of the two local flags and scene enums is checked by
        // test_v3331_f9_verified_k_first_hub.py against the actual source.
        var firstRecoveryCalls = ScreenCalls("EnterFacilityCoreAsync", 3);
        Check(Has(firstRecoveryCalls, "CanSelectFirstCardAfterVerifiedKReturn") &&
              Has(firstRecoveryCalls, "CanRecoverFinalHubSelection") &&
              Has(firstRecoveryCalls, "WaitForManagedFacilityExitAsync") &&
              Has(firstRecoveryCalls, "TapVerifiedFreshAsync") &&
              Has(firstRecoveryCalls, "HasFixedProcessingHubVisual") &&
              Has(firstRecoveryCalls, "IsFacilityTravelDialogAsync"),
            "V3.3.31 compiled first-card recovery uses verified Esc, guarded K and exact-hub calls");
        var retryMethod = Method(layout, "CanRetryFixedHubSelection", 4);
        for (int clicks = 0; clicks <= 3; clicks++)
        foreach (bool previous in new[] { false, true })
        foreach (bool retryFreshHub in new[] { false, true })
        foreach (bool modal in new[] { false, true })
            Check((bool)retryMethod.Invoke(null, new object[] { clicks, previous, retryFreshHub, modal })! ==
                  (clicks == 1 && previous && retryFreshHub && !modal),
                $"fixed retry requires one prior click, two positive hub frames, no modal: {clicks}/{previous}/{retryFreshHub}/{modal}");
        Check(Has(ScreenCalls("EnterFacilityCoreAsync", 3), "CanRecoverFinalHubSelection") &&
              Has(ScreenCalls("EnterFacilityCoreAsync", 3), "CanRetryFixedHubSelection") &&
              !Has(ScreenCalls("EnterFacilityCoreAsync", 3), "AlternateCardClickPoint"),
            "compiled production navigation retries the unchanged fixed point only on a fresh verified hub");
    }

    // V3.1.62: metal -> wood must discard the old OCR-free title/arrival
    // authority; otherwise a generic fixed title/level shape could be
    // mistaken for the old facility and trigger a second Esc after K.
    {
        object cacheProbe = RuntimeHelpers.GetUninitializedObject(screen);
        FieldInfo repeatTitle = screen.GetField("_repeatOcrFreeFacilityTitle", all)!;
        FieldInfo travelTitle = screen.GetField("_postTravelProvenFacilityTitle", all)!;
        repeatTitle.SetValue(cacheProbe, "금속 가공");
        travelTitle.SetValue(cacheProbe, "금속 가공");
        Method(screen, "InvalidateForeignFacilityProof", 1)
            .Invoke(cacheProbe, new object[] { "목재 가공" });
        Check(repeatTitle.GetValue(cacheProbe) is null &&
              travelTitle.GetValue(cacheProbe) is null,
            "V3.1.62 metal -> wood clears both stale fixed visual proofs");

        repeatTitle.SetValue(cacheProbe, "목재 가공");
        travelTitle.SetValue(cacheProbe, "목재 가공");
        Method(screen, "InvalidateForeignFacilityProof", 1)
            .Invoke(cacheProbe, new object[] { "목재 가공" });
        Check((string?)repeatTitle.GetValue(cacheProbe) == "목재 가공" &&
              (string?)travelTitle.GetValue(cacheProbe) == "목재 가공",
            "V3.1.62 confirmed same-facility repeat keeps OCR-free fast path");

        Method(screen, "InvalidateForeignFacilityProof", 1)
            .Invoke(cacheProbe, new object[] { "금속 가공" });
        Check(repeatTitle.GetValue(cacheProbe) is null &&
              travelTitle.GetValue(cacheProbe) is null,
            "V3.1.62 wood -> metal also drops stale visual proof");

        Check(Has(ScreenCalls("EnterFacilityCoreAsync", 3), "InvalidateForeignFacilityProof"),
            "real compiled facility entry clears foreign cache BEFORE title recognition");
    }

    // V3.1.59: the original capture shows the facility title at (20,50),
    // with a second facility-level label at (20,155). Detect both independent
    // fixed anchors without running Korean OCR or accessing a game window.
    using (var fixedFrame = BlackFrame())
    {
        Check(!PixelGate("HasFixedFacilityHeaderVisual", fixedFrame),
            "empty frame cannot prove the fixed facility UI");
        Paint(fixedFrame, new Rectangle(20, 50, 75, 24), Color.White);
        Check(!PixelGate("HasFixedFacilityHeaderVisual", fixedFrame),
            "one top-left heading alone cannot prove facility UI");
        Paint(fixedFrame, new Rectangle(20, 154, 150, 19), Color.White);
        Check(PixelGate("HasFixedFacilityHeaderVisual", fixedFrame),
            "fixed title and facility-level anchors prove the actual facility layout");

        // No UI runtime/OCR engine is initialized. Any accidental OCR
        // invocation in the repeated path will throw instead of passing.
        object probe = RuntimeHelpers.GetUninitializedObject(screen);
        screen.GetField("_repeatOcrFreeFacilityTitle", all)!
            .SetValue(probe, "목재 가공");
        screen.GetField("_repeatOcrFreeRecipe", all)!
            .SetValue(probe, true);
        async Task<object?> ProbeAsync(string method, params object?[] parameters)
        {
            var task = (Task)Method(screen, method, parameters.Length)
                .Invoke(probe, parameters)!;
            await task;
            return task.GetType().GetProperty("Result")?.GetValue(task);
        }
        Check(await ProbeAsync("FindFacilityHeaderAsync",
                  fixedFrame, "목재 가공", CancellationToken.None) is not null,
            "verified fixed facility title skips OCR entirely");
        Paint(fixedFrame, new Rectangle(20, 154, 150, 19), Color.Black);
        Check(await ProbeAsync("FindFacilityHeaderAsync",
                  fixedFrame, "목재 가공", CancellationToken.None) is null,
            "repeat visual structure missing must not silently authorize a click");
        Check(await ProbeAsync("IsRecipeDetailStructureAsync",
                  fixedFrame, CancellationToken.None) is bool initialDetail && !initialDetail,
            "repeat detail does not fall back to OCR on an absent free button");
        Paint(fixedFrame, new Rectangle(220, 915, 390, 50), Color.FromArgb(10, 165, 160));
        Check(await ProbeAsync("IsRecipeDetailStructureAsync",
                  fixedFrame, CancellationToken.None) is bool fixedDetail && fixedDetail,
            "verified repeat detail uses fixed free-button shape without OCR");
        screen.GetField("_repeatOcrFreeRecipe", all)!.SetValue(probe, false);
        screen.GetField("_selectedFixedRecipeKey", all)!
            .SetValue(probe, "목재 가공 시설\u001f목재+\u001f1\u001f3");
        Check(await ProbeAsync("IsRecipeDetailStructureAsync",
                  fixedFrame, CancellationToken.None) is bool firstFixedDetail && firstFixedDetail,
            "first fixed-card detail accepts confirmed free-button geometry without OCR");
        Type planType = production.GetType("FishingAutomation.AlteringPlan", true)!;
        object firstFixedPlan = Activator.CreateInstance(planType,
            new object[] { "목재 가공 시설", "목재+", 100, 3, false, 1 })!;
        Check(await ProbeAsync("FindRecipeAsync",
                  fixedFrame, firstFixedPlan, CancellationToken.None) is not null,
            "first selected fixed recipe identity does not require title OCR");
        Check((await ProbeAsync("DetectRemoteProcessStateAsync",
                  fixedFrame, CancellationToken.None))?.ToString()?.StartsWith("(False") == true,
            "fixed free-button confirmation avoids remote-label OCR and false stops");
    }


    // 2026-10-17 real GitHub error screenshot: optional storage material
    // transfer follows the original free-process click. No remote UI input
    // is sent by this synthetic test. The weekly checkbox is initially OFF.
    Check(Has(queue, "HandleOptionalMaterialTransferPromptAsync"),
        "real QueueAsync handles optional material transfer only after registration click");
    Check(Has(ScreenCalls("HandleOptionalMaterialTransferPromptAsync", 1),
              "RunMaterialTransferPromptAsync"),
        "production transfer adapter runs the behavior-tested control flow");
    var transferCalls = ScreenCalls("RunMaterialTransferPromptAsync", 8);
    Check(Has(transferCalls, "MaterialTransferCheckboxChanged") &&
          Count(transferCalls, "MaterialTransferCheckboxLooksSelected") >= 4 &&
          Has(transferCalls, "HasMaterialTransferModalVisual"),
        "transfer prompt uses two stable green checkbox frames and verifies green after any click and before confirm");
    var transferOcrCalls = ScreenCalls("IsExactMaterialTransferPromptAsync", 2);
    Check(Has(transferOcrCalls, "FindAsync") &&
          Has(transferOcrCalls, "FindTextAsync") &&
          Has(transferOcrCalls, "HasMaterialTransferModalVisual"),
        "transfer prompt checks three independent text ROIs with bounded OCR fallback and the modal pixel gate");

    using (var modal = BlackFrame())
    using (var afterCheckbox = BlackFrame())
    using (var otherDialog = BlackFrame())
    {
        static void PaintTransferShell(Bitmap frame)
        {
            Paint(frame, new Rectangle(175, 640, 450, 334),
                Color.FromArgb(31, 37, 53));
            Paint(frame, new Rectangle(404, 889, 191, 54),
                Color.FromArgb(6, 178, 114));
            Paint(frame, new Rectangle(300, 837, 29, 27),
                Color.FromArgb(66, 75, 89));
        }

        PaintTransferShell(modal);
        PaintTransferShell(afterCheckbox);
        PaintTransferShell(otherDialog);
        Check(!PixelGate("HasMaterialTransferModalVisual", modal),
            "green travel/confirm button and slate panel cannot prove a material transfer prompt");
        Paint(modal, new Rectangle(280, 679, 285, 22), Color.White);
        Paint(modal, new Rectangle(344, 844, 195, 18), Color.White);
        Check(PixelGate("HasMaterialTransferModalVisual", modal),
            "material transfer requires independent white heading and weekly label in modal");
        Check(!PixelGate("MaterialTransferCheckboxLooksSelected", modal),
            "muted grey weekly checkbox in supplied failure screenshot means unchecked");
        Paint(afterCheckbox, new Rectangle(280, 679, 285, 22), Color.White);
        Paint(afterCheckbox, new Rectangle(344, 844, 195, 18), Color.White);
        Paint(afterCheckbox, new Rectangle(305, 839, 23, 23),
            Color.FromArgb(10, 177, 155));
        Check(PixelGate("MaterialTransferCheckboxLooksSelected", afterCheckbox),
            "bright selected weekly checkbox is never clicked off a second time");
        Check(CallBoolean(screen, "MaterialTransferCheckboxChanged", modal, afterCheckbox),
            "one checkbox click must produce observable local pixel state change");
        Check(!CallBoolean(screen, "MaterialTransferCheckboxChanged", modal, modal),
            "unchanged unchecked checkbox never authorizes modal confirmation");
        Check(PixelGate("MaterialTransferCheckboxLooksSelected", afterCheckbox) &&
              !PixelGate("MaterialTransferCheckboxLooksSelected", modal) &&
              CallBoolean(screen, "MaterialTransferCheckboxChanged", afterCheckbox, modal),
            "changing green back to grey is a toggle OFF and never enough to authorize confirm");
        Check(PixelGate("MaterialTransferCheckboxLooksSelected", afterCheckbox),
            "already green weekly checkbox remains selected; never click it again");
        Paint(otherDialog, new Rectangle(280, 679, 285, 22), Color.White);
        Check(!PixelGate("HasMaterialTransferModalVisual", otherDialog),
            "unrelated confirmation dialog without weekly label must stay untouched");
        using var wrongSize = new Bitmap(799, 1000);
        Check(!PixelGate("HasMaterialTransferModalVisual", wrongSize),
            "transfer popup input blocked on unknown capture dimensions");
    }

    checks += await MaterialTransferRegression.RunAsync(production);
    Console.WriteLine($"PASS L2: {checks} real-screen integration checks (no injected input)");
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    Environment.ExitCode = 1;
}

