namespace FishingAutomation;

// Read-only Telegram projection. All values come from a UI-thread snapshot
// of the active F9 run and ONE fresh CLI works read; this class never inputs
// keys, changes scheduling, or rewrites the durable batch journal.
internal sealed record MultiAlteringTelegramItem(
    string FacilityName, string DisplayName,
    long ConfirmedQuantity, int TargetQuantity,
    int RegisteredWorks, int RequiredWorks,
    string MaterialState, long? EstimatedRemainingSeconds,
    int RecipeOrdinal = 0, int ProducedPerWork = 0);

internal sealed record MultiAlteringTelegramSnapshot(
    IReadOnlyList<MultiAlteringTelegramItem> Items,
    string LastAction,
    DateTimeOffset LastActionAt, DateTimeOffset CapturedAt = default);

internal static class MultiAlteringTelegramStatus
{
    private static string Short(string? text, int limit = 150)
    {
        string cleaned = (text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return cleaned.Length > limit ? cleaned[..limit] + "…" : cleaned;
    }

    private static string Stage(string action)
    {
        if (action.Contains("오류", StringComparison.Ordinal) ||
            action.Contains("정체", StringComparison.Ordinal)) return "오류 / 상태 재확인";
        if (action.Contains("병렬 대기", StringComparison.Ordinal)) return "병렬 가공 대기";
        if (action.Contains("시설 보류", StringComparison.Ordinal)) return "시설 보류";
        if (action.Contains("채집", StringComparison.Ordinal) ||
            action.Contains("재료 해결", StringComparison.Ordinal)) return "재료 준비 / 채집";
        if (action.Contains("수령", StringComparison.Ordinal) ||
            action.Contains("모두 받기", StringComparison.Ordinal)) return "완료품 수령 / 확인";
        if (action.Contains("이동", StringComparison.Ordinal) ||
            action.Contains("현장", StringComparison.Ordinal)) return "시설 이동 / 현장 확인";
        if (action.Contains("등록", StringComparison.Ordinal) ||
            action.Contains("배치 추가", StringComparison.Ordinal)) return "가공 작업 등록";
        if (action.Contains("대기", StringComparison.Ordinal) ||
            action.Contains("부분 완료", StringComparison.Ordinal)) return "가공 완료 대기";
        return "가공 관리 중";
    }

    internal static string Compact(IReadOnlyList<MultiAlteringTelegramItem> items, string action, IReadOnlyList<AlteringWork>? live = null)
    {
        if (items.Count == 0) return "가공 준비 중 · 품목 확인 중";
        long target = items.Sum(x => (long)x.TargetQuantity);
        long received = items.Sum(x => Math.Clamp(x.ConfirmedQuantity, 0L, (long)x.TargetQuantity));
        int done = items.Count(x => x.ConfirmedQuantity >= x.TargetQuantity);
        string stage = Stage(action) switch
        {
            "병렬 가공 대기" => "가공 완료 대기",
            "재료 준비 / 채집" => "재료 준비 중",
            "완료품 수령 / 확인" => "완료품 수령 중",
            "시설 이동 / 현장 확인" => "가공소 이동 중",
            "가공 작업 등록" => "작업 등록 중",
            "오류 / 상태 재확인" => "상태 확인 필요",
            "가공 관리 중" => "진행 중",
            var other => other
        };
        string percent = target > 0 ? $" · {decimal.Floor(100m * received / target)}%" : "";
        var lines = new List<string>
        {
            $"가공{percent}  |  {stage}",
            $"수령 {received:N0}/{target:N0}개 · {done}/{items.Count}품목 완료",
            ""
        };
        var duplicates = items.GroupBy(x => x.DisplayName).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToHashSet();
        if (live is not null)
        {
            var facilities = items.Select(x => x.FacilityName).ToHashSet();
            var slots = live.Where(x => facilities.Contains(x.FacilityName)).ToArray();
            int ready = slots.Count(x => x.IsCompleted);
            lines.Add($"시설 완료 {ready}칸 · 진행/대기 {slots.Length - ready}칸");
        }
        int shown = 0;
        int length = lines.Sum(line => line.Length + 1);
        foreach (var item in items.OrderBy(x => x.ConfirmedQuantity >= x.TargetQuantity))
        {
            bool finished = item.ConfirmedQuantity >= item.TargetQuantity;
            string name = Short(item.DisplayName, 40);
            if (duplicates.Contains(item.DisplayName)) name += $" ({item.RecipeOrdinal}번)";
            string row = $"{(finished ? "✅" : "•")} {name}  {item.ConfirmedQuantity:N0}/{item.TargetQuantity:N0}개";
            if (!finished && live is not null)
            {
                var lane = live.Where(x => x.FacilityName == item.FacilityName).ToArray();
                int matching = lane.Count(x => x.DisplayName == item.DisplayName);
                row += $"\n   시설 {lane.Length}/8칸 · 완료 {lane.Count(x => x.IsCompleted)}";
                if (matching != lane.Length) row += $" · 해당 품목 {matching}칸";
                if (item.RequiredWorks > 0 && item.RegisteredWorks >= item.RequiredWorks)
                    row += " · 등록 완료";
                else if (item.MaterialState.Contains("확보") || item.MaterialState.Contains("부족"))
                    row += " · 재료 준비 중";
            }
            if (length + row.Length > 3700) break;
            lines.Add(row);
            length += row.Length + 1;
            shown++;
        }
        if (shown < items.Count) lines.Add($"외 {items.Count - shown}품목");
        lines.Add("\n상세 정보는 ‘상세’ 입력");
        return string.Join("\n", lines);
    }

    internal static string Format(
        MultiAlteringTelegramSnapshot snapshot,
        IReadOnlyList<AlteringWork>? liveWorks,
        DateTimeOffset checkedAt,
        string? cliError,
        IReadOnlyList<AlteringRecipe>? liveRecipes = null)
    {
        var plans = snapshot.Items;
        var lines = new List<string>
        {
            "━━ F9 다중가공 상세 현황 ━━",
            $"현재 단계: {Stage(snapshot.LastAction)}",
            $"최근 동작: {Short(snapshot.LastAction, 175)}",
            $"동작 갱신: {(snapshot.LastActionAt == default ? "기록 없음" : snapshot.LastActionAt.ToLocalTime().ToString("HH:mm:ss"))}",
            $"목표 달성: {plans.Sum(x => x.ConfirmedQuantity):N0}/{plans.Sum(x => (long)x.TargetQuantity):N0}개 (수령 확인 기준)"
        };
        var unfinished = plans.Where(p => p.ConfirmedQuantity < p.TargetQuantity).ToArray();
        if (unfinished.Length > 0)
        {
            // Concurrent facilities overlap, jobs within each facility run in order.
            decimal longest = unfinished.GroupBy(p => p.FacilityName)
                .Max(group => group.Sum(p => (decimal)p.EstimatedRemainingSeconds.GetValueOrDefault()));
            var origin = snapshot.CapturedAt == default ? checkedAt : snapshot.CapturedAt;
            lines.Add(unfinished.All(p => p.EstimatedRemainingSeconds is > 0) &&
                      longest < (decimal)(DateTimeOffset.MaxValue - origin).TotalSeconds - 86400
                ? $"전체 예상 종료: {origin.AddSeconds((double)longest).ToLocalTime():MM/dd HH:mm} · 시설별 병렬 가공 기준"
                : "전체 예상 종료: 계산 중 · 일부 품목 시간 미확정");
        }
        foreach (var item in plans)
        {
            bool finished = item.ConfirmedQuantity >= item.TargetQuantity;
            lines.Add(
                $"• {item.DisplayName}: {item.ConfirmedQuantity:N0}/{item.TargetQuantity:N0}개" +
                $" · 이번 실행 등록 {item.RegisteredWorks}/{item.RequiredWorks}회" +
                (item.ProducedPerWork > 0
                    ? $" · 등록 누계 {(long)item.RegisteredWorks * item.ProducedPerWork:N0}개" : "") +
                $" · 남은시간(추정) {AlteringStatusFormatter.FormatRemaining(item.EstimatedRemainingSeconds, finished)}");
            if (item.ProducedPerWork > 0)
                lines.Add($"  선택 제법: {item.RecipeOrdinal}번 · 1회 {item.ProducedPerWork}개");
            if (liveWorks is not null)
                lines.Add($"  현재 시설 내 동일 품목 {liveWorks.Count(w => w.FacilityName == item.FacilityName && w.DisplayName == item.DisplayName)}칸 (기존 작업 포함)");
            if (!string.IsNullOrWhiteSpace(item.MaterialState) &&
                item.MaterialState != "대기")
                lines.Add($"  재료/진행: {Short(item.MaterialState, 85)}");
            // A selected facility can be empty while global CLI queue_full
            // masks its recipe. This is observation only: NEVER infer that
            // a 0/8 queue authorizes game input or a recipe is craftable.
            if (liveRecipes is not null)
            {
                var named = liveRecipes.Where(r => r.DisplayName == item.DisplayName).ToArray();
                var matches = item.RecipeOrdinal > 0
                    ? named.Where((r, position) => position + 1 == item.RecipeOrdinal &&
                        r.ProducedPerWork == item.ProducedPerWork &&
                        AlteringFacilityResolver.Resolve(r) == item.FacilityName).ToArray()
                    : liveRecipes.Where(r =>
                    string.Equals(r.DisplayName, item.DisplayName, StringComparison.Ordinal) &&
                    AlteringFacilityResolver.Resolve(r) == item.FacilityName).ToArray();
                if (matches.Length == 1)
                {
                    var recipe = matches[0];
                    string reason = recipe.Alterable ? "가공 가능" :
                        $"가공 불가 · Reason={Short(recipe.Reason ?? "unknown", 50)}" +
                        (recipe.MissingIngredients.Count > 0
                            ? $" · 부족 재료 항목 {recipe.MissingIngredients.Count}개"
                            : " · 부족 재료 미확인");
                    lines.Add($"  제법 CLI(조회 시점): {reason}");
                    foreach (var ingredient in recipe.MissingIngredients.Take(4))
                        lines.Add($"  {ingredient.DisplayName} 보유 {ingredient.Owned:N0} / 1회 필요 {ingredient.Required:N0}");
                }
                else if (matches.Length == 0)
                    lines.Add(named.Length > 0 ? "  제법 CLI(조회 시점): 순번·생산량·시설 불일치" :
                        "  제법 CLI(조회 시점): 선택 제법 미조회");
                else
                    lines.Add("  제법 CLI(조회 시점): 중복 이름 제법 · 순번 검증 필요");
            }
        }

        if (liveWorks is null)
        {
            lines.Add($"시설 CLI: 실시간 조회 불가 ({Short(cliError, 100)}) · 작업 0건으로 취급하지 않음");
        }
        else
        {
            lines.Add($"시설 CLI 확인: {checkedAt.ToLocalTime():HH:mm:ss} (조회 시점 실제 상태)");
            foreach (var facility in plans.Select(x => x.FacilityName).Distinct(StringComparer.Ordinal))
            {
                var works = liveWorks.Where(x =>
                    string.Equals(x.FacilityName, facility, StringComparison.Ordinal)).ToArray();
                int done = works.Count(x => x.IsCompleted);
                int active = works.Count(x => x.State == "InProgress");
                int waiting = works.Length - done - active;
                lines.Add($"🏭 {facility.Replace(" 시설", "")}: 사용 {works.Length}/8칸 · 완료 {done} · 진행 {active} · 대기 {waiting}");

                if (works.Length == 0)
                {
                    lines.Add("  다음: 시설 등록 가능 여부를 관리자가 확인");
                    continue;
                }

                string composition = string.Join(", ", works.GroupBy(x => x.DisplayName)
                    .Select(g => $"{g.Key} {g.Count()}칸"));
                lines.Add($"  작업 구성: {Short(composition, 150)}");

                if (works.All(x => x.IsCompleted))
                    lines.Add("  다음: 시설 전체 완료 → 모두 받기 수령 조건 확인");
                else if (active > 0)
                {
                    long next = works.Where(x => x.State == "InProgress")
                        .Min(x => x.RemainingSeconds);
                    lines.Add(
                        $"  다음 완료 예상: {AlteringStatusFormatter.FormatRemaining(next, false)}" +
                        (done > 0 ? " · 일부 완료, 시설 전체 완료 전 수령 보류" : " · 가공 진행 대기"));
                }
                else
                    lines.Add("  다음: 대기 슬롯 / 가공 시작 여부 확인");
            }
        }

        // SendTextAsync uses 3900 chars for the WHOLE reply, including the
        // legacy /status header. Limit only the detail extension and explicitly
        // disclose omitted rows instead of Telegram silently slicing mid-line.
        var selected = new List<string>();
        int length = 0;
        foreach (string line in lines)
        {
            if (length + line.Length + 1 > 2600)
            {
                selected.Add("… 나머지 항목 생략 (메시지 길이 제한)");
                break;
            }
            selected.Add(line);
            length += line.Length + 1;
        }
        return string.Join("\n", selected);
    }
}
