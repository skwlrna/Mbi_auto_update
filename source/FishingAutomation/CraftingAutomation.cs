using DungeonVisionBot;

namespace FishingAutomation;

internal sealed class ProductionPriorityYieldException : OperationCanceledException { }

internal sealed record CraftingProgress(
    long ConfirmedQuantity,
    int TargetQuantity,
    int CompletedCrafts,
    int RequiredCrafts,
    string Stage)
{
    internal string Summary(string displayName)
        => $"{displayName} {ConfirmedQuantity:N0}/{TargetQuantity:N0} · 제작 {CompletedCrafts}/{RequiredCrafts} · {Stage}";
}

internal sealed class CraftingAutomation
{
    private readonly CraftingCliData _data;
    private readonly GatheringCliData _gathering;
    private readonly ICraftingScreen _screen;
    private readonly RecursiveAlteringSupplyResolver _alteringResolver;
    private readonly IAlteringData? _altering;
    private readonly LifeSkillManagerState? _managerState;
    private readonly LifeSkillWorkFence _workFence;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    internal event Action<string>? Log;
    internal event Action<CraftingProgress>? Progress;
    internal long Gained { get; private set; }
    internal int CompletedCrafts { get; private set; }

    internal CraftingAutomation(
        CraftingCliData data,
        GatheringCliData gathering,
        ICraftingScreen screen,
        RecursiveAlteringSupplyResolver alteringResolver,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        IAlteringData? altering = null,
        LifeSkillManagerState? managerState = null)
    {
        _data = data;
        _gathering = gathering;
        _screen = screen;
        _alteringResolver = alteringResolver;
        _altering = altering;
        _managerState = managerState;
        _workFence = managerState?.WorkFence ?? new LifeSkillWorkFence();
        if (managerState is null) _workFence.Log += message => Log?.Invoke(message);
        _delay = delay ?? Task.Delay;
    }

    internal async Task RunAsync(
        CraftingPlan plan, CancellationToken ct,
        CraftingRestartSafetyJournal? restartJournal = null, int planIndex = -1,
        CraftingConfirmedPlanCredit? resumedCredit = null, Func<bool>? shouldYield = null)
    {
        plan.Validate();
        if (restartJournal is not null && planIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(planIndex));
        _managerState?.BeginStage(LifeSkillStage.Crafting,
            "제작 퀘스트 시작 · 화면 확인 유지");
        Gained = resumedCredit?.ConfirmedOutput ?? 0;
        CompletedCrafts = resumedCredit?.CraftCount ?? 0;

        var exact = _managerState is null
            ? await _data.ExactAsync(plan.DisplayName, ct)
            : await _managerState.ReadWithRecoveryAsync(
                LifeSkillStage.Crafting, "craft-recipe",
                t => _data.ExactAsync(plan.DisplayName, t), ct);
        plan = plan with { ProducedPerCraft = exact.ProducedPerCraft };
        plan.Validate();

        long lastObserved = await _data.ItemCountAsync(plan.DisplayName, ct);
        long baseline = lastObserved - Gained;
        int requiredCrafts = plan.RequiredCrafts;

        Log?.Invoke(
            $"[제작] 시작 · {(plan.Category == CraftingCategory.Food ? "음식" : "아이템")} · " +
            $"{plan.DisplayName} 추가 {plan.TargetQuantity}개 · 1회 {plan.ProducedPerCraft}개 · 최대 10회 퀘스트");

        while (Gained < plan.TargetQuantity)
        {
            ct.ThrowIfCancellationRequested();

            long currentOutput = await _data.ItemCountAsync(plan.DisplayName, ct);
            if (currentOutput < lastObserved)
                throw new InvalidOperationException(
                    $"{plan.DisplayName} 보유량이 제작 중 감소했습니다: 이전 {lastObserved} / 현재 {currentOutput}. " +
                    "목표 수량을 안전하게 추적할 수 없어 정지합니다.");
            lastObserved = currentOutput;
            Gained = currentOutput - baseline;
            if (Gained >= plan.TargetQuantity)
                break;

            if (shouldYield?.Invoke() == true)
                throw new ProductionPriorityYieldException();

            long remainingOutput = plan.TargetQuantity - Gained;
            int remainingCrafts = CraftingQueries.RequiredCrafts(remainingOutput, plan.ProducedPerCraft);
            int batchCrafts = CraftingQueries.NextBatchCrafts(remainingCrafts);
            if (plan.Category == CraftingCategory.Food &&
                CraftingFoodRecipeCatalog.TryGet(plan.DisplayName, out var recipe))
            {
                var selection = await CraftingFoodBatchPolicy.SelectBatchAsync(recipe, batchCrafts,
                    (names, token) => _data.MaterialCountsWithLoadingRetryAsync(names, token, Log), ct);
                if (selection.Crafts == 0)
                {
                    string reason = $"{plan.DisplayName} 1회도 제작 불가 · " +
                        $"{selection.Blocker?.MaterialName} 가방/보관함 합계 {selection.Blocker?.Owned}개 · " +
                        $"부족 {selection.Blocker?.Required}개 · 완료 {CompletedCrafts}회 유지";
                    Log?.Invoke("[제작][건너뛰기 사유] " + reason);
                    await _screen.RecoverBatchPreparationAsync(plan, ct);
                    throw new CraftingMaterialAcquisitionException(selection.Blocker?.MaterialName, reason);
                }
                if (selection.Crafts < batchCrafts)
                    Log?.Invoke($"[제작][배치 축소] {plan.DisplayName} · {batchCrafts}→{selection.Crafts}회 · " +
                        $"제한 재료={selection.Blocker?.MaterialName} · 합계={selection.Blocker?.Owned} · " +
                        "가방+보관함 합산 · 채집/가공 재료는 필요한 부족량만 확보");
                batchCrafts = selection.Crafts;
            }
            int beforeCompletedCrafts = CompletedCrafts;

            Progress?.Invoke(new(
                Gained, plan.TargetQuantity, CompletedCrafts, requiredCrafts,
                $"다음 {batchCrafts}회 퀘스트 준비"));

            await PrepareBatchWithRecoveryAsync(plan, batchCrafts, requiredCrafts, ct);

            long beforeCraft = await _data.ItemCountAsync(plan.DisplayName, ct);
            long expectedMinimum = checked((long)batchCrafts * plan.ProducedPerCraft);
            // Atomic disk intent BEFORE the first potentially effective craft
            // input. An F10/crash after this point leaves an unresolved attempt
            // that must NEVER silently restart from the original full target.
            restartJournal?.BeginBatch(
                planIndex, plan, batchCrafts, beforeCraft, expectedMinimum);
            var workTicket = _workFence.Begin("craft:" + plan.DisplayName);
            long afterCraft;
            try
            {
                // The screen already requires the actual completion popup.
                // A fresh and stable inventory increase must agree before the
                // next batch can reuse this operation key.
                await _screen.ReturnToStationAndCraftAsync(plan, batchCrafts, ct);
                afterCraft = await WaitForOutputIncreaseAfterCompletionAsync(
                    plan.DisplayName, beforeCraft, expectedMinimum, ct);
                _workFence.ConfirmInventoryIncrease(
                    workTicket, beforeCraft, afterCraft, expectedMinimum);
                // Durable confirmation is required before another batch may
                // reuse this recipe. Persistence failure is fail-closed.
                restartJournal?.ConfirmBatch(planIndex, plan, afterCraft);
            }
            catch (Exception)
            {
                _workFence.MarkUncertain(workTicket, "craft_result_unconfirmed");
                _managerState?.RecordUncertainAction(LifeSkillStage.Crafting, "craft");
                throw; // Never replay an uncertain craft click.
            }

            CompletedCrafts += batchCrafts;
            lastObserved = afterCraft;
            Gained = afterCraft - baseline;
            Log?.Invoke(
                $"[제작] 배치 완료 · {plan.DisplayName} {batchCrafts}회 · " +
                $"이번 +{afterCraft - beforeCraft} · 전체 +{Gained}/{plan.TargetQuantity}");

            Progress?.Invoke(new(
                Math.Min(Gained, plan.TargetQuantity),
                plan.TargetQuantity,
                CompletedCrafts,
                requiredCrafts,
                "배치 완료"));

            if (CompletedCrafts <= beforeCompletedCrafts)
                throw new InvalidOperationException("제작 배치 진행 수량이 증가하지 않아 정지합니다.");
        }

        long final = await _data.ItemCountAsync(plan.DisplayName, ct);
        long finalGain = final - baseline;
        if (finalGain < plan.TargetQuantity)
            throw new InvalidOperationException(
                $"제작 종료 시 실제 재고 증가량이 목표보다 적습니다: +{finalGain}/{plan.TargetQuantity}");

        Gained = finalGain;
        Progress?.Invoke(new(
            plan.TargetQuantity, plan.TargetQuantity, CompletedCrafts, requiredCrafts, "완료"));
        Log?.Invoke($"[제작] 목표 완료 · {plan.DisplayName} +{finalGain}개 · 초과 생산 허용");
    }

    private async Task PrepareBatchWithRecoveryAsync(
        CraftingPlan plan,
        int batchCrafts,
        int requiredCrafts,
        CancellationToken ct)
    {
        const int maxRecoveries = 3;
        int recoveries = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await _screen.CreateQuestAsync(plan, batchCrafts, ct);
                await ResolveQuestMaterialsAsync(plan, ct);
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (
                ex is InvalidOperationException or InvalidDataException or IOException)
            {
                // Row geometry failure is retried in the existing popup by the screen.
                // Recreating the same quest cannot repair it, including after completed batches.
                if (ex is CraftingQuestRowRecognitionException or AlteringQueueUnavailableException) throw;
                if (ex is CraftingMaterialAcquisitionException materialFailure)
                {
                        Log?.Invoke($"[제작][건너뛰기 사유] {plan.DisplayName} · {materialFailure.Message}");
                        try { await _screen.RecordMaterialFailureAsync(materialFailure.Message, ct); }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception diagnosticError)
                        {
                            Log?.Invoke("[제작] 진단 화면 저장 실패 · " + diagnosticError.Message);
                        }
                        // A skip is permitted only after the screen returns to a
                        // neutral, verified state that can start the next recipe.
                        // Failed cleanup is a global stop, NOT a skipped recipe.
                        try
                        {
                            await _screen.RecoverBatchPreparationAsync(plan, ct);
                            // A neutral popup is not enough: a previous
                            // auto-travel/gather operation must also be idle.
                            for (int check = 0; check < 2; check++)
                            {
                                var activity = await _gathering.ActivityAsync(ct);
                                if (!activity.IsSafeField || activity.IsAutoTraveling ||
                                    activity.IsGathering || activity.IsFishing ||
                                    activity.MainButtonState == "Stop")
                                    throw new InvalidOperationException(
                                        "재료 채집/이동이 끝나지 않아 다음 음식으로 안전하게 전환할 수 없습니다.");
                                if (check == 0)
                                    await _delay(TimeSpan.FromMilliseconds(500), ct);
                            }
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception cleanupError)
                        {
                            throw new InvalidOperationException(
                                $"재료 확보 실패 후 {plan.DisplayName} 화면을 안전하게 정리하지 못해 전체 순차 제작을 중지합니다.",
                                cleanupError);
                        }
                        throw new CraftingMaterialAcquisitionException(
                            materialFailure.MaterialName,
                            $"{plan.DisplayName} 재료 확보 실패 · {materialFailure.MaterialName} · " +
                            $"현재 음식은 건너뛰며 이전 제작 {CompletedCrafts}/{requiredCrafts}회는 유지합니다. " +
                            materialFailure.Message,
                            materialFailure);
                }
                if (recoveries >= maxRecoveries)
                {
                    // A known OCR-only preparation failure can be deferred
                    // ONLY before the first craft of this recipe and after
                    // confirmed neutral screen + idle CLI. A partially crafted
                    // recipe needs a durable per-item remaining-quantity
                    // checkpoint and is intentionally NOT retried blindly.
                    bool recognizedOcrFault = ex.Message.Contains(
                            "제작 퀘스트 재료 수량을 읽지 못했습니다",
                            StringComparison.Ordinal) ||
                        ex.Message.Contains(
                            "부족 재료 팝업 연속 2프레임 미확인",
                            StringComparison.Ordinal) ||
                        ex.Message.Contains("음식 재료명 OCR 미확인", StringComparison.Ordinal);
                    if (recognizedOcrFault && CompletedCrafts == 0 && Gained == 0)
                    {
                        try
                        {
                            await _screen.RecoverBatchPreparationAsync(plan, ct);
                            for (int check = 0; check < 2; check++)
                            {
                                ct.ThrowIfCancellationRequested();
                                var activity = await _gathering.ActivityAsync(ct);
                                if (!activity.IsSafeField || activity.IsAutoTraveling ||
                                    activity.IsGathering || activity.IsFishing ||
                                    activity.MainButtonState == "Stop")
                                    throw new InvalidOperationException(
                                        "제작 화면 복구 후 채집/이동 미종료 · 다른 제작 전환 금지");
                                if (check == 0)
                                    await _delay(TimeSpan.FromMilliseconds(500), ct);
                            }
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception cleanupError)
                        {
                            throw new InvalidOperationException(
                                "제작 OCR 오류 후 안전한 기본 화면/CLI 확인 실패 · 전체 작업 보호 정지",
                                cleanupError);
                        }

                        Log?.Invoke($"[제작][OCR 보류] {plan.DisplayName} · " +
                            "제작 입력 전 인식 실패 · 기본 화면/CLI 확인 완료 · " +
                            "다른 정상 제작 1개 후 재시도 대기");
                        throw new CraftingRetryableScreenRecognitionException(
                            $"{plan.DisplayName} OCR 인식 오류 · 제작 미실행 · 재시도 대기",
                            ex);
                    }
                    throw new InvalidOperationException(
                        $"제작 퀘스트 자동복구를 {maxRecoveries}회 시도했지만 현재 배치를 복구하지 못했습니다. " +
                        $"완료 확정된 이전 제작 {CompletedCrafts}/{requiredCrafts}회는 유지합니다.",
                        ex);
                }

                recoveries++;
                Log?.Invoke(
                    $"[제작][자동복구] 현재 {batchCrafts}회 배치 준비 중 오류 · " +
                    $"{recoveries}/{maxRecoveries}차 복구 · 완료 확정 {CompletedCrafts}/{requiredCrafts}회 유지 · " +
                    $"{ex.Message}");
                Progress?.Invoke(new(
                    Gained,
                    plan.TargetQuantity,
                    CompletedCrafts,
                    requiredCrafts,
                    $"현재 {batchCrafts}회 배치 자동복구 {recoveries}/{maxRecoveries}"));

                try
                {
                    await _screen.RecoverBatchPreparationAsync(plan, ct);
                }
                catch (Exception recoveryEx) when (
                    recoveryEx is InvalidOperationException or InvalidDataException or IOException)
                {
                    Log?.Invoke(
                        $"[제작][자동복구] 기준 화면 복귀 실패 · 다음 복구 시도에서 다시 판정 · " +
                        recoveryEx.Message);
                }

                await _delay(TimeSpan.FromMilliseconds(500), ct);
                Log?.Invoke(
                    $"[제작][자동복구] {plan.DisplayName} {batchCrafts}회 퀘스트를 다시 생성해 " +
                    "현재 인벤토리 기준 부족 재료만 다시 확인합니다.");
            }
        }
    }

    private async Task ResolveQuestMaterialsAsync(CraftingPlan plan, CancellationToken ct)
    {
        string? previousSignature = null;
        int unchanged = 0;

        for (int pass = 1; pass <= 30; pass++)
        {
            ct.ThrowIfCancellationRequested();
            var deficits = await _screen.ReadQuestDeficitsAsync(plan, ct);
            if (plan.Category == CraftingCategory.Food && deficits.Count > 0)
            {
                if (deficits.Any(x => string.IsNullOrWhiteSpace(x.DisplayName)))
                    throw new InvalidOperationException(
                        "음식 재료명 OCR 미확인 · 실제 재료 부족으로 건너뛰지 않고 화면 재인식");
                var stock = await _data.MaterialCountsWithLoadingRetryAsync(
                    deficits.Select(x => x.DisplayName), ct, Log);
                foreach (var row in deficits)
                    Log?.Invoke($"[제작][CLI 재료 판정] {row.DisplayName} · " +
                        $"화면/이전값={row.Current}/{row.Required} · CLI={stock[row.DisplayName]}/{row.Required}");
                deficits = deficits.Select(x => x with { Current = stock[x.DisplayName] })
                    .Where(x => x.Current < x.Required).ToArray();
            }
            if (deficits.Count == 0)
            {
                Log?.Invoke(
                    "[제작] 현재 퀘스트의 부족 재료 없음 · 마지막 퀘스트 클릭 완료 · 게임 자동 제작대 복귀 대기 · 추가 입력 없음");
                return;
            }

            if (plan.Category == CraftingCategory.Food)
            {
                // Reserve sufficient direct inputs too: cream processing must not
                // consume sugar/milk already needed by the selected food itself.
                IReadOnlyList<CraftingQuestDeficit> preflightInputs = deficits;
                IReadOnlyDictionary<string, long>? recipeStock = null;
                if (_screen.RegisteredFoodBatch is { } batch)
                {
                    recipeStock = await _data.MaterialCountsWithLoadingRetryAsync(
                        batch.Select(x => x.Name), ct, Log);
                    preflightInputs = batch.Select(x => new CraftingQuestDeficit(
                        x.Name, recipeStock[x.Name], x.Amount, 0)).ToArray();
                }
                var purchaseShortage = await CraftingFoodMaterialPolicy.FindFirstPurchaseShortageAsync(
                    preflightInputs,
                    (name, token) => recipeStock is not null && recipeStock.TryGetValue(name, out long owned)
                        ? Task.FromResult(owned)
                        : _data.MaterialCountWithLoadingRetryAsync(name, token, Log), ct);
                if (purchaseShortage is not null)
                {
                    Log?.Invoke(
                        $"[제작][실제 재료 부족/수급 불가] {plan.DisplayName} · {purchaseShortage.Parent} 하위 재료 " +
                        $"{purchaseShortage.MaterialName} CLI 보유 {purchaseShortage.Owned}개 · 부족 {purchaseShortage.Required}개 · " +
                        "상점/마이홈/던전/낚시 자동 수급 대상 아님 · 현재 음식만 건너뛰기");
                    throw new CraftingMaterialAcquisitionException(
                        purchaseShortage.MaterialName,
                        $"{plan.DisplayName} 자동 수급 불가 재료 부족: " +
                        $"{purchaseShortage.MaterialName} {purchaseShortage.Required}개 " +
                        $"(상위 재료 {purchaseShortage.Parent})");
                }
            }

            string signature = string.Join("|", deficits.Select(x =>
                $"{(string.IsNullOrWhiteSpace(x.DisplayName) ? "[행]" : x.DisplayName)}:{x.Current}/{x.Required}")
                .OrderBy(x => x, StringComparer.Ordinal));
            if (signature == previousSignature) unchanged++;
            else unchanged = 0;
            previousSignature = signature;
            if (unchanged >= 3)
            {
                var activity = await _gathering.ActivityAsync(ct);
                if (activity.IsAutoTraveling || activity.IsGathering)
                {
                    Log?.Invoke("[제작] CLI 재고 변화 대기 · 이동/채집 진행 중 · 건너뛰기 보류");
                    await _delay(TimeSpan.FromSeconds(1), ct);
                    continue;
                }
                throw new CraftingMaterialAcquisitionException(
                    deficits[0].DisplayName,
                    "[CLI 재고 증가 없음] 재료 확보 후 새 재고가 3회 연속 변하지 않음 · " + signature);
            }

            var deficit = deficits[0];
            long shortage = Math.Max(0, deficit.Required - deficit.Current);
            if (shortage == 0)
                continue;

            if (string.IsNullOrWhiteSpace(deficit.DisplayName))
            {
                // Food recipes must not guess whether an unnamed quest row
                // is a purchase-only material. Leave other item crafting's
                // existing OCR-fallback path unchanged.
                if (plan.Category == CraftingCategory.Food)
                    throw new CraftingMaterialAcquisitionException(
                        "재료명 미확인",
                        "음식 재료명을 확인하지 못해 구매/채집 여부를 판정할 수 없습니다.");
                Log?.Invoke(
                    $"[제작] 재료명 OCR 미확인 · 부족 행 {deficit.Current}/{deficit.Required} · " +
                    $"행Y={deficit.RowY} · 이름은 보조정보로만 사용하고 해당 부족 행 자체를 처리");
                _managerState?.BeginStage(LifeSkillStage.Gathering,
                    "제작 이름 미확인 부족 행 채집");
                try { await _screen.GatherQuestDeficitAsync(deficit, ct); }
                finally
                {
                    _managerState?.BeginStage(LifeSkillStage.Crafting,
                        "제작 퀘스트 행 재조회");
                }
                continue;
            }

            var gatherableCatalog = await _gathering.CatalogAsync(ct);
            var gatherable = gatherableCatalog.SingleOrDefault(x =>
                string.Equals(x.DisplayName, deficit.DisplayName, StringComparison.Ordinal));

            bool intermediate =
                (plan.Category == CraftingCategory.Food &&
                 CraftingFoodMaterialPolicy.IsKnownProcessing(deficit.DisplayName)) ||
                await IsKnownAlteringOutputAsync(deficit.DisplayName, ct);

            // Food recipes are fail-closed: a named shortage must be positively
            // confirmed as CLI gatherable, our reviewed living-skill source,
            // a quest-only insect, or a known processing output. Unknown items
            // may be purchased, MyHome-grown, fished or dungeon/raid-only.
            // Do not press the quest's generic recommended first row for them.
            bool supportedDirect =
                gatherable is not null ||
                LivingSkillGatheringCatalog.TryResolveBulk(deficit.DisplayName, out _) ||
                LivingSkillGatheringCatalog.IsQuestOnlyMaterial(deficit.DisplayName);
            if (plan.Category == CraftingCategory.Food &&
                !supportedDirect && !intermediate)
                throw new CraftingMaterialAcquisitionException(
                    deficit.DisplayName,
                    $"[수급 경로 없음] 음식 재료 {deficit.DisplayName} CLI {deficit.Current}/{deficit.Required} · 일반 채집/가공 경로가 검증되지 않았습니다. " +
                    "임의 추천 획득처를 누르지 않고 현재 음식만 건너뜁니다.");

            // Verified direct sources use the existing crafting quest route.
            if (supportedDirect && !intermediate ||
                plan.Category != CraftingCategory.Food && !intermediate)
            {
                if (gatherable is not null && !gatherable.ToolOk)
                    throw new CraftingMaterialAcquisitionException(
                        deficit.DisplayName,
                        $"{deficit.DisplayName} 채집 도구가 없거나 내구도가 부족합니다.");

                Log?.Invoke(
                    $"[제작] 퀘스트 직접 확보 재료 · {deficit.DisplayName} {deficit.Current}/{deficit.Required} · " +
                    (gatherable is null
                        ? "독립 채집 미지원/퀘스트 전용 재료도 추천 획득처로 처리"
                        : "제작 퀘스트 추천 획득처 사용"));
                _managerState?.BeginStage(LifeSkillStage.Gathering,
                    "제작 퀘스트 재료 확보: " + deficit.DisplayName);
                try { await _screen.GatherQuestDeficitAsync(deficit, ct); }
                finally
                {
                    _managerState?.BeginStage(LifeSkillStage.Crafting,
                        "제작 퀘스트 재료 확인 복귀");
                }
                continue;
            }

            // Confirmed intermediate processing output: make only the deficit.
            await _screen.CloseOverlayAsync(ct);
            Log?.Invoke(
                $"[제작] 중간 가공 재료 · {deficit.DisplayName} 부족 {shortage}개 · 자동 가공 연결");
            _managerState?.BeginStage(LifeSkillStage.Altering,
                "제작 중간재료 가공 전환: " + deficit.DisplayName);
            try
            {
                await _alteringResolver.ResolveExternalAsync(
                    deficit.DisplayName, shortage, ct);
            }
            finally
            {
                _managerState?.BeginStage(LifeSkillStage.Crafting,
                    "제작 퀘스트 중간재료 재확인");
            }
            Log?.Invoke($"[제작] 중간 가공 완료 · {deficit.DisplayName} 재확인");
            await _delay(TimeSpan.FromMilliseconds(500), ct);
        }

        throw new CraftingMaterialAcquisitionException(
            previousSignature ?? "미확인 재료",
            "제작 퀘스트 재료 해결 반복 한도를 초과했습니다.");
    }

    private async Task<bool> IsKnownAlteringOutputAsync(
        string displayName,
        CancellationToken ct)
    {
        if (_altering is null)
            return false;

        var recipes = _managerState is null
            ? await _altering.RecipesAsync(ct)
            : await _managerState.ReadWithRecoveryAsync(
                LifeSkillStage.Crafting, "material-recipe",
                _altering.RecipesAsync, ct);
        return recipes.Any(recipe =>
            string.Equals(recipe.DisplayName, displayName, StringComparison.Ordinal) ||
            string.Equals(
                System.Text.RegularExpressions.Regex.Replace(
                    recipe.DisplayName, @"\([^()]*\)$", "").Trim(),
                displayName,
                StringComparison.Ordinal));
    }

    private async Task<long> WaitForOutputIncreaseAfterCompletionAsync(
        string displayName,
        long before,
        long expectedMinimum,
        CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(60);
        long last = before;
        int stable = 0;

        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            long current;
            try { current = await _data.ItemCountAsync(displayName, ct); }
            catch (InvalidDataException ex)
            {
                Log?.Invoke($"[제작] 완료창 확인 후 재고 조회 재시도 · 제작 재입력 없음 · {ex.Message}");
                await _delay(TimeSpan.FromMilliseconds(500), ct);
                continue;
            }
            if (current < before)
                throw new InvalidOperationException(
                    $"{displayName} 제작 완료창 확인 후 보유량이 감소해 결과를 확정할 수 없습니다.");

            if (current != last)
            {
                last = current;
                stable = 0;
            }

            // This check runs only AFTER CraftingScreen has confirmed the real
            // completion popup. It is a post-completion consistency check, never
            // an authority for deciding that crafting has finished.
            if (current - before >= expectedMinimum)
            {
                stable++;
                if (stable >= 2)
                {
                    Log?.Invoke(
                        $"[제작] 실제 완료창 이후 재고 검증 · {before}->{current} · " +
                        $"최소 +{expectedMinimum} 충족 · 완료 판정은 완료창 기준");
                    return current;
                }
            }
            else
            {
                stable = 0;
            }

            await _delay(TimeSpan.FromMilliseconds(500), ct);
        }

        long final = await _data.ItemCountAsync(displayName, ct);
        throw new InvalidOperationException(
            $"{displayName} 실제 제작 완료창 이후 재고 증가를 확인하지 못했습니다: " +
            $"+{final - before} / 최소 +{expectedMinimum}");
    }
}
