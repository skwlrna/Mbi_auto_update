using DungeonVisionBot;

namespace FishingAutomation;

public sealed partial class MainForm
{
    private bool _timePriorityCraftPending;
    private bool _timePriorityAlterPending;

    private sealed class ScheduledCraftingRun(
        CraftingPlan[] plans, CliIdentityContext identity, Func<bool> shouldYield)
    {
        internal CraftingPlan[] Plans { get; } = plans;
        internal CliIdentityContext Identity { get; } = identity;
        internal Func<bool> ShouldYield { get; } = shouldYield;
        internal string? RunId { get; set; }
        internal bool Finished { get; set; }
        internal bool Yielded { get; set; }
    }

    private sealed class ScheduledAlteringRun(CliIdentityContext identity, Func<bool> shouldYield)
    {
        internal CliIdentityContext Identity { get; } = identity;
        internal Func<bool> ShouldYield { get; } = shouldYield;
        internal SchedulerAlteringResumeSelection? Resume { get; set; }
        internal bool HasUnresolvedInput { get; set; }
        internal bool Yielded { get; set; }
    }

    private async Task<bool> RunTimePriorityAsync(
        ProductionTimePriority priority, CraftingPlan[] craftingPlans,
        IReadOnlyList<AlteringPlan> alteringPlans, SchedulerAlteringResumeSelection? resume,
        bool runAbyss, CancellationToken token)
    {
        bool craftPending = craftingPlans.Length > 0;
        bool alterPending = alteringPlans.Count > 0;
        if (!craftPending && !alterPending)
            throw new InvalidOperationException("제작 또는 가공 대기 작업을 추가하세요.");

        // Use the durable identity required by the existing alteration resume
        // contract before exposing either worker to a scheduled handoff.
        var identity = await CliIdentityGuard.CaptureForMultiAlteringAsync(_cli, token);
        var crafting = new ScheduledCraftingRun(craftingPlans, identity.Baseline,
            () => alterPending && priority.Current == ProductionPriority.Altering);
        var altering = new ScheduledAlteringRun(identity.Baseline,
            () => craftPending && priority.Current == ProductionPriority.Crafting)
        {
            Resume = resume
        };

        bool succeeded = true;
        while (craftPending || alterPending)
        {
            token.ThrowIfCancellationRequested();
            await identity.VerifyAsync(token);
            _runError = null;
            bool useCrafting = craftPending && (!alterPending || priority.Current == ProductionPriority.Crafting);
            _timePriorityCraftPending = craftPending;
            _timePriorityAlterPending = alterPending;
            bool paused;
            if (useCrafting)
            {
                crafting.Yielded = false;
                _schedulerMonitor.Advance("crafting");
                _dungeonTask = null;
                await StartCraftingAsync(token, crafting);
                if (_dungeonTask is Task task)
                {
                    await task;
                    for (int i = 0; _activeMode == "제작" && i < 100; i++)
                        await Task.Delay(100, token);
                }
                paused = crafting.Yielded;
                craftPending = paused;
                if (!crafting.Finished && !paused)
                {
                    succeeded = false;
                    _log.Write("[스케줄러] 제작 보류 · " + (_runError ?? "제작을 시작하거나 완료하지 못했습니다."));
                }
            }
            else
            {
                altering.Yielded = false;
                _schedulerMonitor.Advance("altering");
                _combinedAlteringRequested = runAbyss;
                var saved = altering.Resume;
                bool reachedTarget = await StartMultiAlteringAsync(
                    alteringPlans, saved?.Directory, saved?.BatchId,
                    saved?.ConfirmedSingleCharacter ?? false, parentToken: token, scheduled: altering);
                paused = altering.Yielded;
                alterPending = paused;
                if (!reachedTarget && !paused)
                {
                    succeeded = false;
                    _log.Write("[스케줄러] 가공 보류 · " + (_runError ?? "가공 목표 미달 또는 종료"));
                }
            }

            token.ThrowIfCancellationRequested();
            if (_activeMode is not null)
                throw new InvalidOperationException("현재 작업의 입력권 반환을 확인하지 못했습니다.");
            if (!craftPending && !alterPending) break;
            if (!useCrafting && altering.HasUnresolvedInput)
                throw new InvalidOperationException("가공 접수 또는 수령 기록이 미확정입니다. 공용 가공 시설을 보호하기 위해 작업을 보류했습니다.");

            _schedulerMonitor.Advance("handoff");
            // Reuse the production recovery path with two positive field HUD
            // frames, then check activity before giving the next worker input.
            await VerifyTimePriorityHandoffAsync(identity, craftingPlans.FirstOrDefault(), token);
            _schedulerMonitor.MarkVerifiedBoundary(
                useCrafting ? "crafting_input_released" : "altering_input_released");
        }

        return succeeded;
    }

    private async Task VerifyTimePriorityHandoffAsync(
        CliIdentityGuard identity, CraftingPlan? plan, CancellationToken token)
    {
        await identity.VerifyAsync(token);
        var windows = WindowTools.EnumerateVisibleWindows();
        if (windows.Count != 1)
            throw new InvalidOperationException("작업 전환 중 게임 창을 하나로 확인할 수 없습니다.");
        var settings = LoadJson<AppSettings>(
            Path.Combine(AppContext.BaseDirectory, "dungeon", "config", "appsettings.json"));
        using var screen = new CraftingScreen(windows[0].Handle, settings,
            Path.Combine(AppContext.BaseDirectory, "debug", "crafting"), _cli);
        await screen.RecoverBatchPreparationAsync(plan, token);

        var gathering = new GatheringCliData(_cli);
        for (int i = 0; i < 2; i++)
        {
            var activity = await gathering.ActivityAsync(token);
            if (!activity.IsSafeField || activity.IsAutoTraveling ||
                activity.IsGathering || activity.IsFishing || activity.MainButtonState == "Stop")
                throw new InvalidOperationException("게임 화면과 활동이 정리되지 않아 작업 전환을 중단했습니다.");
            if (i == 0) await Task.Delay(500, token);
        }
    }
}
