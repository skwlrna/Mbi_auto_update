namespace FishingAutomation;

public sealed partial class MainForm
{
    private async Task ShowNeedsAsync(string name, int target, int yieldCount, int ordinal)
    {
        if (AnyRunning || _starting || target <= 0 || yieldCount <= 0) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = timeout.Token;
        try
        {
            var before = CliAutomationGuards.ParseIdentity(await _cli.GetMyInfoAsync(ct));
            var key = ItemStatusSnapshot.IdentityKey(before);
            int works = CraftingQueries.RequiredCrafts(target, yieldCount);
            ProductionNeed[] rows;
            if (ordinal == 0)
            {
                var product = CraftingQueries.ParseCatalog(await _cli.GetCraftableItemsAsync(ct))
                    .Single(x => x.DisplayName == name && x.ProducedPerCraft == yieldCount);
                rows = product.MissingIngredients.Select(x =>
                    ProductionNeed.Calculate(x.DisplayName, x.Required, x.Owned, works)).ToArray();
            }
            else
            {
                var matches = AlteringQueries.ParseRecipes(await _cli.GetAlterableItemsAsync(ct))
                    .Where(x => x.DisplayName == name).ToArray();
                if (matches.Length < ordinal || matches[ordinal-1].ProducedPerWork != yieldCount ||
                    matches.Count(x => x.ProducedPerWork == yieldCount) != 1)
                    throw new InvalidDataException("제법 변경 · 목록을 새로고침하세요.");
                rows = matches[ordinal-1].MissingIngredients.Select(x =>
                    ProductionNeed.Calculate(x.DisplayName, x.Required, x.Owned, works)).ToArray();
            }
            if (IsDisposed || AnyRunning || _starting) return;
            string report = $"{name} {target:N0}개 · 선택 제법 {works:N0}회 기준 (혼합 제외)\n" +
                "게임에서 반환한 부족 재료만 표시합니다. 전체 재료 충족 여부는 미확인입니다.\n\n" +
                string.Join("\n", rows.Select(x => $"{x.Name} · 1회 {x.PerWork} · 필요 {x.Required} · 보유 {x.Owned} · 부족 {x.Missing}"));
            if (rows.Length == 0)
            {
                MessageBox.Show(this, report + "부족 재료 정보 없음", "재료 조회");
                return;
            }
            if (MessageBox.Show(this, report + "\n\n확인 가능한 부족분을 대기열에 추가할까요? 자동 시작하지 않습니다.",
                "재료 계산", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (AnyRunning || _starting) return;
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            var gathering = GatheringQueries.ParseCatalog(await _cli.GetGatherableItemsAsync(ct));
            var recipes = AlteringQueries.ParseRecipes(await _cli.GetAlterableItemsAsync(ct));
            var after = CliAutomationGuards.ParseIdentity(await _cli.GetMyInfoAsync(ct));
            if (key != ItemStatusSnapshot.IdentityKey(after) || before.ConflictsWith(after) || AnyRunning || _starting || IsDisposed)
                throw new InvalidOperationException("캐릭터 또는 작업 상태 변경 · 등록 중지");
            var result = new List<string>();
            foreach (var row in rows)
            {
                bool gather = LivingSkillGatheringCatalog.TryResolveBulk(row.Name, out _);
                bool tool = gathering.Any(x => x.DisplayName == row.Name && x.ToolOk);
                string outcome = (gather ? _gatheringPage : _alteringPage).QueueNeed(row, recipes, tool);
                result.Add(row.Name + " · " + outcome);
            }
            MessageBox.Show(this, string.Join("\n", result), "대기열 등록 결과");
        }
        catch (Exception ex)
        {
            if (!IsDisposed) MessageBox.Show(this, "재료 조회 또는 등록 중지 · " + ex.Message);
        }
    }
}
