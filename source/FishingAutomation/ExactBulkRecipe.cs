namespace FishingAutomation;

internal static class ExactBulkRecipe
{
    internal static AlteringPlan Select(AlteringPlan plan, IReadOnlyList<AlteringRecipe> catalog)
    {
        int size = plan.OutputName switch
        {
            "강철괴" or "철괴" or "목재" or "목재+" or "가죽" or "가죽+" or "옷감" or "옷감+" => 50,
            "실크" => 34,
            _ => 0
        };
        if (size == 0 || plan.ProducedPerWork <= 0 || plan.ProducedPerWork >= size ||
            plan.TargetQuantity <= 0 || plan.TargetQuantity % size != 0 || plan.AllowPaidButton)
            return plan;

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
}
