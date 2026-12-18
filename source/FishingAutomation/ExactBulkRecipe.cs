namespace FishingAutomation;

internal static class ExactBulkRecipe
{
    internal static AlteringPlan Select(AlteringPlan plan, IReadOnlyList<AlteringRecipe> catalog)
    {
        int size = Size(plan.OutputName);
        if (size == 0 || plan.ProducedPerWork <= 0 || plan.ProducedPerWork >= size ||
            plan.TargetQuantity <= 0 || plan.TargetQuantity % size != 0 || plan.AllowPaidButton)
            return plan;

        return Candidate(plan, catalog, size);
    }

    private static int Size(string output) => output switch
        {
            "강철괴" or "철괴" or "목재" or "목재+" or "가죽" or "가죽+" or "옷감" or "옷감+" => 50,
            "실크" => 34,
            _ => 0
        };
    private static AlteringPlan Candidate(AlteringPlan plan, IReadOnlyList<AlteringRecipe> catalog, int size)
    {
        var original = catalog.Where(r => r.DisplayName == plan.DisplayName).ToArray();
        if (plan.RecipeOrdinal < 1 || plan.RecipeOrdinal > original.Length ||
            original[plan.RecipeOrdinal - 1].ProducedPerWork != plan.ProducedPerWork ||
            original.Count(r => r.ProducedPerWork == plan.ProducedPerWork) != 1)
            return plan;

        var candidates = catalog.Where(r => r.ProducedPerWork == size &&
            (r.DisplayName == plan.DisplayName || r.DisplayName == plan.OutputName ||
             r.DisplayName == plan.OutputName + "(대량 가공)" ||
             r.DisplayName == plan.OutputName + " (대량 가공)")).ToArray();
        if (candidates.Length != 1) return plan;
        var bulk = candidates[0];
        if (!bulk.Alterable || bulk.MissingIngredients.Count != 0 ||
            AlteringFacilityResolver.Resolve(bulk) != plan.FacilityName)
            return plan;

        int ordinal = catalog.TakeWhile(r => !ReferenceEquals(r, bulk))
            .Count(r => r.DisplayName == bulk.DisplayName) + 1;
        return new AlteringPlan(plan.FacilityName, bulk.DisplayName, plan.TargetQuantity, size, false, ordinal);
    }

    internal static (AlteringPlan First, AlteringPlan? Tail) Split(
        AlteringPlan plan, IReadOnlyList<AlteringRecipe> catalog)
    {
        int size = Size(plan.OutputName);
        if (size > 0 && plan.ProducedPerWork == size && plan.TargetQuantity > size &&
            plan.TargetQuantity % size != 0 && !plan.AllowPaidButton)
        {
            var same = catalog.Where(x => x.DisplayName == plan.DisplayName).ToArray();
            var smaller = same.Where(x => x.ProducedPerWork > 0 && x.ProducedPerWork < size &&
                x.Alterable && x.MissingIngredients.Count == 0 &&
                AlteringFacilityResolver.Resolve(x) == plan.FacilityName).ToArray();
            if (smaller.Length != 1 || same.ElementAtOrDefault(plan.RecipeOrdinal - 1)?.ProducedPerWork != size)
                return (plan, null);
            var normalPlan = plan with { ProducedPerWork = smaller[0].ProducedPerWork,
                RecipeOrdinal = Array.IndexOf(same, smaller[0]) + 1 };
            var result = Split(normalPlan, catalog);
            return result.Tail is null ? (plan, null) : result;
        }
        if (size == 0 || plan.TargetQuantity <= size || plan.TargetQuantity % size == 0 ||
            plan.ProducedPerWork <= 0 || plan.ProducedPerWork >= size || plan.AllowPaidButton)
            return (Select(plan, catalog), null);
        var bulk = Candidate(plan, catalog, size);
        var original = catalog.Where(x => x.DisplayName == plan.DisplayName).ElementAtOrDefault(plan.RecipeOrdinal - 1);
        if (bulk == plan || original is not { Alterable: true } || original.MissingIngredients.Count != 0)
            return (plan, null);

        // One residue cycle covers all possible excesses. Prefer exact output, then fewer tickets.
        long bestExcess = plan.ExpectedQuantity - plan.TargetQuantity;
        int bestWorks = plan.RequiredWorks;
        int best = 0;
        int maximum = plan.TargetQuantity / size;
        for (int n = maximum; n > Math.Max(0, maximum - plan.ProducedPerWork); n--)
        {
            int remaining = plan.TargetQuantity - n * size;
            int normal = (remaining + plan.ProducedPerWork - 1) / plan.ProducedPerWork;
            int excess = normal * plan.ProducedPerWork - remaining;
            if (excess < bestExcess || (excess == bestExcess && n + normal < bestWorks))
                (bestExcess, bestWorks, best) = (excess, n + normal, n);
        }
        if (best == 0) return (plan, null);
        return (bulk with { TargetQuantity = best * size },
            plan with { TargetQuantity = plan.TargetQuantity - best * size });
    }
}
