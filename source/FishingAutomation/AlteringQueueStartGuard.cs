namespace FishingAutomation;

// Queue configuration is read-only. Revalidate the latest CLI capability at
// F9 BEFORE any game-window inputs, while preserving a deferred queue entry.
internal static class AlteringQueueStartGuard
{
    // Retry only a contradictory, unconfirmed queue_full snapshot, never an
    // actual full facility or a general recipe/material failure. All observations
    // are read-only and occur before a game action or batch manifest is opened.
    internal static async Task<(IReadOnlyList<AlteringRecipe> Recipes,
        IReadOnlyList<AlteringWork> Works)> EnsureStartableWithRefreshAsync(
        IReadOnlyList<AlteringPlan> plans,
        Func<CancellationToken, Task<IReadOnlyList<AlteringRecipe>>> readRecipes,
        Func<CancellationToken, Task<IReadOnlyList<AlteringWork>>> readWorks,
        Func<TimeSpan, CancellationToken, Task> delay,
        CancellationToken ct,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(readRecipes);
        ArgumentNullException.ThrowIfNull(readWorks);
        ArgumentNullException.ThrowIfNull(delay);

        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var recipes = await readRecipes(ct);
            var works = await readWorks(ct);
            // Diagnostic only: a 200-item target must not be interpreted as
            // requiring 200 items of raw stock before its FIRST work ticket.
            // Expose the current single-work CLI gate even when preflight stops
            // before the durable batch/onsite screen actions can begin.
            foreach (var plan in plans)
            {
                var recipe = recipes.Where(x =>
                    string.Equals(x.DisplayName, plan.DisplayName, StringComparison.Ordinal))
                    .ElementAtOrDefault(plan.RecipeOrdinal - 1);
                string singleWorkStatus = recipe is null ? "제법 확인 실패" :
                    recipe.Alterable ? "1회 제작 가능" :
                    recipe.MissingIngredients.Count > 0
                        ? "1회 제작 재료 부족 · " + string.Join(", ",
                            recipe.MissingIngredients.Take(8).Select(x =>
                                $"{x.DisplayName} {x.Owned}/{x.Required}"))
                        : "1회 제작 불가 · CLI Reason=" + (recipe.Reason ?? "unknown");
                log?.Invoke(
                    $"[CLI][가공 시작 품목별 진단] {plan.FacilityName} · {plan.DisplayName} · " +
                    $"목표 {plan.TargetQuantity}개 / 총 {plan.RequiredWorks}회 · " +
                    $"현재 시설 {works.Count(x => x.FacilityName == plan.FacilityName)}/8칸 · " +
                    singleWorkStatus + " · 신규 게임 입력 없음");
            }
            try
            {
                EnsureStartable(plans, recipes, works);
                return (recipes, works);
            }
            catch (InvalidOperationException) when (
                attempt < 2 && IsUnverifiedQueueFullConflict(plans, recipes, works))
            {
                string slots = string.Join("; ", plans.Select(x => x.FacilityName)
                    .Distinct(StringComparer.Ordinal).Select(f =>
                        $"{f} {works.Count(w => w.FacilityName == f)}/8"));
                log?.Invoke(
                    $"[CLI][가공 시작 재검증] queue_full/시설별 슬롯 불일치 · " +
                    $"추가 읽기 전용 확인 {attempt + 1}/2 · {slots} · 입력 없음");
                await delay(TimeSpan.FromMilliseconds(300 * (attempt + 1)), ct);
            }
        }
    }

    private static bool IsUnverifiedQueueFullConflict(
        IReadOnlyList<AlteringPlan> plans,
        IReadOnlyList<AlteringRecipe> recipes,
        IReadOnlyList<AlteringWork> works)
    {
        // No authoritative full lane among the user's selected facilities.
        // A full lane (or real shortage) takes the existing guarded path.
        if (plans.Select(p => p.FacilityName).Distinct(StringComparer.Ordinal)
            .Any(f => works.Count(w => w.FacilityName == f) == 8))
            return false;

        bool sawQueueMask = false;
        foreach (var plan in plans)
        {
            var matching = recipes.Where(x => x.DisplayName == plan.DisplayName).ToArray();
            if (matching.Length < plan.RecipeOrdinal ||
                matching[plan.RecipeOrdinal - 1].ProducedPerWork != plan.ProducedPerWork)
                return false;

            var recipe = matching[plan.RecipeOrdinal - 1];
            if (recipe.Alterable || recipe.MissingIngredients.Count > 0) continue;
            if (!string.Equals(recipe.Reason, "queue_full", StringComparison.Ordinal))
                return false;
            if (works.Count(w => w.FacilityName == plan.FacilityName) > 6)
                return false;
            sawQueueMask = true;
        }
        return sawQueueMask;
    }

    internal static void EnsureStartable(
        IReadOnlyList<AlteringPlan> plans,
        IReadOnlyList<AlteringRecipe> recipes,
        IReadOnlyList<AlteringWork>? liveWorks = null)
    {
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(recipes);
        if (liveWorks is not null && plans.Any(p =>
            liveWorks.Count(w => w.FacilityName == p.FacilityName) > 8))
            throw new InvalidOperationException("선택한 가공소의 대기열이 8칸을 초과했습니다. 다시 조회하세요.");
        foreach (var plan in plans)
        {
            plan.Validate();
            var matching = recipes.Where(x => x.DisplayName == plan.DisplayName).ToArray();
            if (matching.Length < plan.RecipeOrdinal ||
                matching[plan.RecipeOrdinal - 1].ProducedPerWork != plan.ProducedPerWork)
                throw new InvalidOperationException(
                    $"{plan.DisplayName}: 제법 조회 결과가 등록 당시와 달라져 가공 시작을 중단합니다. 목록을 새로고침하세요.");

            var recipe = matching[plan.RecipeOrdinal - 1];
            if (!recipe.Alterable && recipe.MissingIngredients.Count == 0)
            {
                // queue_full describes occupied *existing* game slots, not a
                // broken recipe. Let the established supervisor manage/await
                // those works only when a fresh read-only CLI work snapshot
                // proves that the exact target facility is fully occupied.
                // A missing/partial/contradictory snapshot remains fail-closed.
                if (string.Equals(recipe.Reason, "queue_full", StringComparison.Ordinal))
                {
                    int occupied = liveWorks?.Count(x =>
                        string.Equals(x.FacilityName, plan.FacilityName, StringComparison.Ordinal)) ?? -1;
                    bool fullSelectedLane = liveWorks is not null &&
                        plans.Select(p => p.FacilityName)
                            .Distinct(StringComparer.Ordinal)
                            .Any(f => liveWorks.Count(w =>
                                string.Equals(w.FacilityName, f, StringComparison.Ordinal)) == 8);
                    if (occupied == 8 || fullSelectedLane)
                        continue; // A full selected lane must drain before another lane registers.
                    throw new InvalidOperationException(
                        $"{plan.DisplayName}: CLI Reason=queue_full 이지만 {plan.FacilityName} " +
                        $"실제 대기열은 {(occupied < 0 ? "조회되지 않음" : $"{occupied}/8칸")}입니다. " +
                        "선택한 시설에 8칸 가득 찬 대기열 증거가 없어 입력 없이 안전 정지합니다.");
                }
                throw new InvalidOperationException(
                    $"{plan.DisplayName}: CLI가 현재 가공 불가로 응답하여 F9 시작을 보류합니다. " +
                    $"Reason={recipe.Reason ?? "unknown"} · Missing=없음 · 작업 목록을 유지하고 가공 조건을 다시 조회하세요.");
            }
            // Concrete shortages remain eligible for the existing recursive
            // material resolver, not an unsafe unconditional game input.
        }
    }
}
