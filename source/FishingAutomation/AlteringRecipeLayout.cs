using System.Drawing;

namespace FishingAutomation;

internal static class AlteringRecipeLayout
{
    // 검색창/입력칸/결과 검증 영역은 음식 제작 UI와 공유한다.
    // 단, 검색 후 첫 품목 카드의 위치는 약품 가공 실화면에서 별도 확인했다.
    internal static readonly Point ProcessingSearchIconPoint = CraftingHubLayout.ProductSearchIconPoint;
    internal static readonly Rectangle ProcessingSearchDialogArea = CraftingHubLayout.ProductSearchDialogArea;
    internal static readonly Point ProcessingSearchInputPoint = CraftingHubLayout.ProductSearchInputPoint;
    internal static readonly Rectangle ProcessingSearchResultArea = CraftingHubLayout.ProductSearchResultArea;
    // 2026-11-06 00:42 KST 오류 화면: 산뜻 버섯 진액 첫 카드 x=162..275, y=330..493.
    // 음식 제작 좌표 (218,613)는 이 카드 아래 빈 영역이므로 공유하지 않는다.
    internal static readonly Point ProcessingSearchFirstResultPoint = new(218, 412);
    internal const double ProcessingSearchOpenChangeRatio = CraftingHubLayout.SearchDialogOpenChangeRatio;
    internal const double ProcessingSearchResultChangeRatio = CraftingHubLayout.SearchResultChangeRatio;

    private static readonly HashSet<string> FixedFacilities = new(StringComparer.Ordinal)
    {
        "식재료 가공 시설",
        "금속 가공 시설",
        "목재 가공 시설",
        "가죽 가공 시설",
        "옷감 가공 시설"
    };

    private static readonly IReadOnlyDictionary<(string Facility, string Name, int Ordinal), Point> FixedCenters =
        new Dictionary<(string Facility, string Name, int Ordinal), Point>
        {
            // 식재료 · 사용자 현장 스크린샷 기준 4열 고정.
            [("식재료 가공 시설", "마요네즈", 1)] = new(219, 382),
            [("식재료 가공 시설", "밀가루", 1)] = new(340, 382),
            [("식재료 가공 시설", "치즈", 1)] = new(461, 382),
            [("식재료 가공 시설", "면", 1)] = new(582, 382),
            [("식재료 가공 시설", "생크림", 1)] = new(219, 553),
            [("식재료 가공 시설", "물에 불린 콩", 1)] = new(340, 553),
            [("식재료 가공 시설", "두부", 1)] = new(461, 553),
            [("식재료 가공 시설", "두유", 1)] = new(582, 553),
            [("식재료 가공 시설", "숙성된 커다란 고기", 1)] = new(219, 724),
            [("식재료 가공 시설", "물에 불린 쌀", 1)] = new(340, 724),
            [("식재료 가공 시설", "밥", 1)] = new(461, 724),
            [("식재료 가공 시설", "말린 찻잎", 1)] = new(582, 724),
            [("식재료 가공 시설", "발효된 찻잎", 1)] = new(219, 724),
            [("식재료 가공 시설", "헤이즐넛 오일", 1)] = new(340, 724),
            [("식재료 가공 시설", "오트밀", 1)] = new(461, 724),

            [("식재료 가공 시설", "물에 불린 보리", 1)] = new(582, 724),
            [("식재료 가공 시설", "보리밥", 1)] = new(219, 896),
            [("식재료 가공 시설", "요거트", 1)] = new(340, 896),

            [("금속 가공 시설", "철괴(광석)", 1)] = new(219, 412),
            [("금속 가공 시설", "철괴(철 광석)", 1)] = new(340, 412),
            [("금속 가공 시설", "철괴", 1)] = new(461, 412),
            [("금속 가공 시설", "강철괴", 1)] = new(582, 412),
            [("금속 가공 시설", "강철괴", 2)] = new(219, 584),
            [("금속 가공 시설", "합금강괴", 1)] = new(340, 584),
            [("금속 가공 시설", "타르", 1)] = new(461, 584),
            [("금속 가공 시설", "특수강괴", 1)] = new(582, 584),
            [("금속 가공 시설", "은합금괴", 1)] = new(219, 756),
            [("금속 가공 시설", "은합금괴", 2)] = new(340, 756),
            [("금속 가공 시설", "윤철괴", 1)] = new(461, 756),
            [("금속 가공 시설", "윤철괴", 2)] = new(582, 756),

            [("목재 가공 시설", "목재", 1)] = new(219, 412),
            [("목재 가공 시설", "목재", 2)] = new(340, 412),
            [("목재 가공 시설", "목재+", 1)] = new(461, 412),
            [("목재 가공 시설", "목재+", 2)] = new(582, 412),
            [("목재 가공 시설", "상급 목재", 1)] = new(219, 584),
            [("목재 가공 시설", "상급 목재+", 1)] = new(340, 584),
            [("목재 가공 시설", "부드러운 목재", 1)] = new(461, 584),
            [("목재 가공 시설", "단단한 목재", 1)] = new(582, 584),
            [("목재 가공 시설", "최상급 목재", 1)] = new(219, 756),
            [("목재 가공 시설", "최상급 목재", 2)] = new(340, 756),
            [("목재 가공 시설", "최상급 목재+", 1)] = new(461, 756),
            [("목재 가공 시설", "최상급 목재+", 2)] = new(582, 756),
            [("목재 가공 시설", "구름결 막대", 1)] = new(219, 928),
            [("목재 가공 시설", "특급 목재", 1)] = new(340, 928),
            [("목재 가공 시설", "특급 목재+", 1)] = new(461, 928),

            [("가죽 가공 시설", "가죽", 1)] = new(219, 412),
            [("가죽 가공 시설", "가죽", 2)] = new(340, 412),
            [("가죽 가공 시설", "가죽+", 1)] = new(461, 412),
            [("가죽 가공 시설", "가죽+", 2)] = new(582, 412),
            [("가죽 가공 시설", "상급 가죽", 1)] = new(219, 584),
            [("가죽 가공 시설", "상급 가죽+", 1)] = new(340, 584),
            [("가죽 가공 시설", "최상급 가죽", 1)] = new(461, 584),
            [("가죽 가공 시설", "최상급 가죽", 2)] = new(582, 584),
            [("가죽 가공 시설", "최상급 가죽+", 1)] = new(219, 756),
            [("가죽 가공 시설", "최상급 가죽+", 2)] = new(340, 756),
            [("가죽 가공 시설", "특급 가죽", 1)] = new(461, 756),
            [("가죽 가공 시설", "특급 가죽+", 1)] = new(582, 756),

            [("옷감 가공 시설", "옷감", 1)] = new(219, 412),
            [("옷감 가공 시설", "옷감", 2)] = new(340, 412),
            [("옷감 가공 시설", "실크", 1)] = new(461, 412),
            [("옷감 가공 시설", "실크", 2)] = new(582, 412),
            [("옷감 가공 시설", "옷감+", 1)] = new(219, 584),
            [("옷감 가공 시설", "옷감+", 2)] = new(340, 584),
            [("옷감 가공 시설", "상급 옷감", 1)] = new(461, 584),
            [("옷감 가공 시설", "두꺼운 옷감", 1)] = new(582, 584),
            [("옷감 가공 시설", "상급 실크", 1)] = new(219, 756),
            [("옷감 가공 시설", "상급 옷감+", 1)] = new(340, 756),
            [("옷감 가공 시설", "식물 섬유", 1)] = new(461, 756),
            [("옷감 가공 시설", "밧줄", 1)] = new(582, 756),
            [("옷감 가공 시설", "튼튼한 밧줄", 1)] = new(219, 553),
            [("옷감 가공 시설", "최상급 옷감", 1)] = new(340, 553),
            [("옷감 가공 시설", "최상급 옷감", 2)] = new(461, 553),
            [("옷감 가공 시설", "최상급 실크", 1)] = new(582, 553),
            [("옷감 가공 시설", "최상급 옷감+", 1)] = new(219, 724),
            [("옷감 가공 시설", "최상급 옷감+", 2)] = new(340, 724),
            [("옷감 가공 시설", "특급 옷감", 1)] = new(461, 724),
            [("옷감 가공 시설", "특급 실크", 1)] = new(582, 724),
            [("옷감 가공 시설", "특급 옷감+", 1)] = new(219, 896),
        };

    internal static bool IsFixedFacility(string facilityName)
        => FixedFacilities.Contains(facilityName);

    // Bottom-aligned rows use a separate viewport. Never infer the viewport from Y alone.
    internal static bool UseBottomPage(AlteringPlan plan) => plan.FacilityName switch
    {
        "식재료 가공 시설" => plan.DisplayName is "발효된 찻잎" or "헤이즐넛 오일" or "오트밀"
            or "물에 불린 보리" or "보리밥" or "요거트",
        "옷감 가공 시설" => plan.DisplayName is "튼튼한 밧줄" or "최상급 옷감" or "최상급 옷감+"
            or "최상급 실크" or "특급 옷감" or "특급 실크" or "특급 옷감+",
        _ => false
    };

    internal static bool TryGetFixedCenter(AlteringPlan plan, out Point center)
    {
        int slot = plan.RecipeOrdinal;
        switch ((plan.FacilityName, plan.DisplayName))
        {
            case ("금속 가공 시설", "강철괴"):
            case ("목재 가공 시설", "목재" or "목재+"):
            case ("가죽 가공 시설", "가죽" or "가죽+"):
            case ("옷감 가공 시설", "옷감" or "옷감+"):
                slot = plan.ProducedPerWork switch { 3 => 1, 50 => 2, _ => 0 };
                break;
            case ("옷감 가공 시설", "실크"):
                slot = plan.ProducedPerWork switch { 2 => 1, 34 => 2, _ => 0 };
                break;
            case ("금속 가공 시설", "철괴"):
                slot = plan.ProducedPerWork == 50 ? 1 : 0;
                break;
        }
        if (FixedCenters.TryGetValue(
                (plan.FacilityName, plan.DisplayName, slot),
                out center))
            return true;

        // Qualified CLI recipes can show only the base output on screen.
        // Only collapse the name when there is exactly one recipe so a duplicate
        // ordinal is never guessed.
        return slot > 0 && plan.RecipeCount == 1 &&
               plan.OutputName != "철괴" &&
               !string.Equals(plan.OutputName, plan.DisplayName, StringComparison.Ordinal) &&
               FixedCenters.TryGetValue(
                   (plan.FacilityName, plan.OutputName, 1),
                   out center);
    }

    internal static bool IsSafeFixedCenter(Point center)
        => center.X is >= 150 and <= 650 &&
           center.Y is >= 330 and <= 950;

    internal static bool IsSafeMedicineSearchGeometry()
        => ProcessingSearchIconPoint.X is >= 10 and <= 90 &&
           ProcessingSearchIconPoint.Y is >= 85 and <= 150 &&
           ProcessingSearchDialogArea.Contains(ProcessingSearchInputPoint) &&
           ProcessingSearchResultArea.Contains(ProcessingSearchFirstResultPoint);
}
