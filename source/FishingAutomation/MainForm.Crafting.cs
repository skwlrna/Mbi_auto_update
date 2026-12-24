using DungeonVisionBot;

namespace FishingAutomation;

public sealed partial class MainForm
{
    private string _craftingDisplay = "분류·품목·수량 선택";

    private async Task StartCraftingAsync(CancellationToken parentToken = default,
        ScheduledCraftingRun? scheduled = null)
    {
        _starting = true;
        _cancelStart = false;
        using var preparation = CancellationTokenSource.CreateLinkedTokenSource(parentToken);
        _productionPreparationCts = preparation;
        var prepareToken = preparation.Token;
        CraftingRestartSafetyJournal? restartJournal = null;
        bool journalTransferredToWorker = false;
        CraftingRestartSnapshot? restored = null;
        try
        {
            var selectedPlans = scheduled?.Plans ?? SelectedCraftingPlans();
            foreach (var selectedPlan in selectedPlans) selectedPlan.Validate();
            if (scheduled?.RunId is null) _craftingPage.ResetCraftingSkips();
            var plan = selectedPlans[0];

            string[] requiredCommands =
            {
                "get_my_info", "get_currencies", "get_craftable_items", "get_items",
                "get_gatherable_items", "get_alterable_items", "get_altering_works",
                "get_activity", "get_inventory"
            };
            var capabilities = await CliAutomationGuards.EnsureCapabilitiesAsync(
                _cli, requiredCommands, prepareToken);
            if (capabilities.TryGetValue("execute_crafting", out var craftingCapability))
                _log.Write("[제작] execute_crafting 설명/비용 조회만 수행 · " +
                    (craftingCapability.Description ?? "설명 없음") + " · " +
                    (craftingCapability.Note ?? "비용 안내 Note 없음") + " · " +
                    (craftingCapability.Metadata ?? "비용 메타데이터 없음") + " · 실제 실행 차단 유지");
            else
                _log.Write("[제작] execute_crafting capability 없음 · 화면 제작 경로 사용");
            _log.Write("[제작] CLI capabilities 확인 완료 · 조회 전용 명령 " + requiredCommands.Length + "개");

            var craftingData = new CraftingCliData(_cli);
            var gatheringData = new GatheringCliData(_cli);
            var queue = new List<CraftingPlan>();
            foreach (var selectedPlan in selectedPlans)
            {
                var exact = await craftingData.ExactAsync(
                    selectedPlan.DisplayName, prepareToken);
                var resolvedCategory = CraftingQueries.ResolveUiCategory(exact);
                if (selectedPlan.Category != resolvedCategory)
                    _log.Write(
                        $"[제작][분류 재검증] {selectedPlan.DisplayName} " +
                        $"{selectedPlan.Category} → {resolvedCategory} · 현재 CLI 제작법 기준");
                var validated = selectedPlan with
                {
                    Category = resolvedCategory,
                    ProducedPerCraft = exact.ProducedPerCraft
                };
                validated.Validate();
                queue.Add(validated);
            }
            plan = queue[0];

            var identity = await CliIdentityGuard.CaptureAsync(_cli, prepareToken);
            if (scheduled is not null && !scheduled.Identity.Matches(identity.Baseline))
                throw new InvalidOperationException("스케줄러 시작 후 캐릭터가 바뀌어 작업을 중단했습니다.");
            if (_cancelStart || IsDisposed) return;
            _log.Write("[제작] 캐릭터 문맥 저장 · " + identity.Description);

            // Retain the cross-process lease from preflight until worker exit.
            // An interrupted F10/crash run must not silently restart its full
            // original target from a newly sampled inventory baseline.
            string journalDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MabiAuto", "crafting");
            restartJournal = new CraftingRestartSafetyJournal(journalDirectory);
            var previous = restartJournal.ReviewRequired;
            if (scheduled?.RunId is string savedRun)
            {
                restored = restartJournal.ResumeScheduled(savedRun, identity.Baseline);
                if (!restored.Plans.SequenceEqual(queue))
                    throw new InvalidOperationException("보류 이후 제작법이 변경됐습니다.");
            }
            else if (previous is not null)
            {
                string evidence = previous.PendingBatch is { } pending
                    ? $"미확정 제작 입력: {pending.DisplayName} {pending.Attempts}회 · " +
                      $"입력 직전 재고 {pending.InventoryBefore}"
                    : $"마지막 품목 순번 {previous.LastPlanIndex + 1}, " +
                      $"완료 확인 {previous.CompletedIndices.Length}종, " +
                      $"재료 보류 {previous.SkippedIndices.Length}종";
                string identityWarning = previous.Identity.ConflictsWith(identity.Baseline)
                    ? "\n기존 캐릭터 정보와 현재 정보가 다릅니다."
                    : "";
                var choice = MessageBox.Show(
                    this,
                    "이전 제작이 정상 완료되지 않았습니다.\n" +
                    evidence + identityWarning + "\n\n" +
                    "기존 제작의 실제 결과/재고와 퀘스트를 직접 확인해야 합니다. " +
                    "기록을 자동 복원하거나 남은 수량을 임의 추정하지 않습니다.\n\n" +
                    "예: 이전 기록을 별도 보관하고 지금 선택한 전체 목표를 " +
                    "완전히 새로운 제작으로 시작합니다. 이미 생산된 양이 중복될 수 있습니다.\n" +
                    "아니요: 게임 입력 없이 새 제작을 중단합니다.\n\n" +
                    "수동 확인을 완료했고 새로운 목표로 시작하겠습니까?",
                    "이전 제작 기록 발견 · 중복 제작 방지",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (choice != DialogResult.Yes)
                {
                    _log.Write("[제작][재시작 보호] 이전 미완료/미확정 기록 유지 · " +
                        "새로운 제작 입력 없음 · 직접 재고 확인 필요");
                    SetStatus("제작 이전 기록 확인 필요 · 신규 시작 차단", Color.DarkOrange);
                    return;
                }
                _log.Write("[제작][재시작 보호] 이전 실행 수동 확인 후 " +
                    "명시적 신규 제작 승인 · 이전 기록 별도 보관 · 자동 이어하기 아님");
            }
            if (restored is null)
                restartJournal.StartFresh(queue, identity.Baseline, previous?.RunId);
            if (scheduled is not null)
                scheduled.RunId = restartJournal.ReviewRequired!.RunId;
            _log.Write("[제작][재시작 장부] 새 작업 기록 생성 · " +
                "F10/비정상 종료 시 이전 목표 자동 재실행 차단");

            var windows = WindowTools.EnumerateVisibleWindows();
            if (windows.Count != 1)
                throw new InvalidOperationException("마비노기 모바일 창을 하나만 열어 주세요.");
            var settings = LoadJson<AppSettings>(
                Path.Combine(AppContext.BaseDirectory, "dungeon", "config", "appsettings.json"));
            WindowTools.EnsureClientSizeAndTopRight(windows[0].Handle, 800, 1000);
            await Task.Delay(500, prepareToken);
            if (_cancelStart || IsDisposed) return;

            _productionBaseline = await craftingData.ItemCountAsync(plan.DisplayName, prepareToken);
            prepareToken.ThrowIfCancellationRequested();
            if (_cancelStart || IsDisposed) return;

            var rawAlteringData = new AlteringCliData(_cli);
            var rawAltering = new AlteringScreen(
                windows[0].Handle, settings,
                Path.Combine(AppContext.BaseDirectory, "debug", "altering"), _cli);
            var rawGathering = new InventoryBulkGatheringScreen(
                windows[0].Handle, settings,
                Path.Combine(AppContext.BaseDirectory, "debug", "gathering"), _cli, gatheringData);
            var rawCrafting = new CraftingScreen(
                windows[0].Handle, settings,
                Path.Combine(AppContext.BaseDirectory, "debug", "crafting"), _cli);

            var alteringScreen = new ZeroWingAlteringScreen(rawAltering, _cli, identity);
            var gatheringScreen = new ZeroWingGatheringScreen(rawGathering, _cli, identity);
            var craftingScreen = new ZeroWingCraftingScreen(rawCrafting, _cli, identity);

            var managerState = new LifeSkillManagerState();
            managerState.Log += text => Ui(() => _log.Write(text));
            var resolver = new RecursiveAlteringSupplyResolver(
                rawAlteringData, gatheringData, alteringScreen, gatheringScreen,
                managerState: managerState);
            var automation = new CraftingAutomation(
                craftingData, gatheringData, craftingScreen, resolver,
                altering: rawAlteringData, managerState: managerState);

            rawAltering.Log += text => Ui(() => _log.Write(text));
            rawGathering.Log += text => Ui(() => _log.Write(text));
            alteringScreen.Log += text => Ui(() => _log.Write(text));
            gatheringScreen.Log += text => Ui(() => _log.Write(text));
            craftingScreen.Log += text => Ui(() => _log.Write(text));
            resolver.Log += text => Ui(() =>
            {
                _log.Write(text);
                SetCraftingTelegramAction(text.Replace("[재료 해결] ", ""));
                SetStatus(text.Replace("[재료 해결] ", ""), Blue);
                RefreshProductionDashboard();
            });

            _productionLastMode = "제작";
            _productionDisplayName = plan.DisplayName;
            _productionTargetQuantity = plan.TargetQuantity;
            _productionCurrentQuantity = 0;
            _productionFacilityName = plan.Category == CraftingCategory.Food ? "음식 제작" : "아이템 제작";
            _productionProgressSummary = "제작 퀘스트 준비";
            RefreshProductionDashboard();

            _dungeonCts?.Dispose();
            _dungeonCts = CancellationTokenSource.CreateLinkedTokenSource(parentToken);
            var token = _dungeonCts.Token;
            _activeMode = "제작";
            BeginCraftingTelegramStatus(queue);
            _mode.Enabled = false;
            _craftingDisplay = queue.Count > 1
                ? $"순차 제작 {queue.Count}종 · 첫 품목 {plan.DisplayName} {plan.TargetQuantity}개"
                : $"{(plan.Category == CraftingCategory.Food ? "음식" : "아이템")} · " +
                  $"{plan.DisplayName} {plan.TargetQuantity}개";
            _dungeonStartedAt = DateTime.Now;
            _dungeonStoppedAt = null;
            _dungeonCycles = 0;
            _dungeonCompleted = 0;
            _runError = null;
            _inputValue.Text = _dungeonInputName = craftingScreen.InputMode;
            SetStatus("제작 시작 준비", Blue);

            automation.Log += text => Ui(() =>
            {
                _log.Write(text);
                SetCraftingTelegramAction(text.Replace("[제작] ", ""));
                _productionCurrentQuantity = automation.Gained;
                SetStatus(text.Replace("[제작] ", ""), Blue);
                UpdateStats();
                RefreshProductionDashboard();
            });
            CraftingPlan activePlan = plan;
            int activeQueueIndex = -1;
            int completedCraftsBefore = 0;
            automation.Progress += progress =>
            {
                string progressName = activePlan.DisplayName;
                int progressIndex = activeQueueIndex;
                int completedTotal = completedCraftsBefore + progress.CompletedCrafts;
                Ui(() =>
                {
                    _productionCurrentQuantity = progress.ConfirmedQuantity;
                    _productionProgressSummary = progress.Summary(progressName);
                    UpdateCraftingTelegramProgress(progressIndex, progress);
                    _dungeonCycles = completedTotal;
                    UpdateStats();
                    RefreshProductionDashboard();
                });
            };

            _log.Write("[제작] 시작(F9) · " + _craftingDisplay +
                " · 최대 10회 퀘스트 / 직접 재료 퀘스트 채집 / 중간재 자동 가공 / 정령의 날개 0개");

            _dungeonTask = Task.Run(async () =>
            {
                using var journalLease = restartJournal!;
                using var interruptions = ProductionInterruptionCheckpoint.Install(rawCrafting.CheckInterruptionsAsync, token);
                using (craftingScreen)
                using (alteringScreen)
                using (gatheringScreen)
                {
                    try
                    {
                        // Status-only warnings persist across later OCR retry callbacks.
                        var longOcrWaitNotices = new Dictionary<int, string>();
                        var queueResult = await CraftingQueueCoordinator.RunAsync(queue,
                            async (current, index, runToken) =>
                        {
                            activePlan = current;
                            activeQueueIndex = index;
                            long itemBaseline = await craftingData.ItemCountAsync(
                                current.DisplayName, token);
                            int step = index + 1;
                            Ui(() =>
                            {
                                _productionBaseline = itemBaseline;
                                _productionDisplayName = current.DisplayName;
                                _productionTargetQuantity = current.TargetQuantity;
                                _productionCurrentQuantity = 0;
                                _productionFacilityName = current.Category == CraftingCategory.Food
                                    ? "음식 제작" : "아이템 제작";
                                _productionProgressSummary = $"순차 {step}/{queue.Count} · 제작 준비";
                                StartCraftingTelegramItem(index);
                                _log.Write($"[제작][순차] {step}/{queue.Count} 시작 · " +
                                    $"{current.DisplayName} {current.TargetQuantity}개");
                                RefreshProductionDashboard();
                            });

                            // Each plan must reach its verified target before
                            // the next plan is allowed to touch the game.
                            var credit = restored?.ConfirmedCredits.FirstOrDefault(x => x.PlanIndex == index);
                            await automation.RunAsync(current, token, journalLease, index,
                                credit, scheduled?.ShouldYield);
                            journalLease.MarkPlanCompleted(index, current);
                            completedCraftsBefore += automation.CompletedCrafts;
                            int confirmedCrafts = completedCraftsBefore;
                            int currentPlanCrafts = automation.CompletedCrafts;
                            long confirmedGain = automation.Gained;
                            Ui(() =>
                            {
                                _dungeonCompleted = confirmedCrafts;
                                _productionCurrentQuantity = confirmedGain;
                                _productionProgressSummary =
                                    $"{current.DisplayName} 목표 완료 · +{confirmedGain:N0}개";
                                CompleteCraftingTelegramItem(index, confirmedGain, currentPlanCrafts);
                                _craftingPage.MarkCraftingCompleted(current);
                                _log.Write($"[제작][순차] {step}/{queue.Count} 완료 확인 · " +
                                    $"{current.DisplayName} +{confirmedGain}개");
                                RefreshProductionDashboard();
                            });
                        }, token, (failedPlan, index, materialError, ct) =>
                        {
                            ct.ThrowIfCancellationRequested();
                            journalLease.MarkMaterialSkipped(index, failedPlan);
                            int step = index + 1;
                            Ui(() =>
                            {
                                _craftingPage.MarkCraftingSkipped(failedPlan, materialError.Message);
                                SkipCraftingTelegramItem(index, materialError.Message);
                                _productionProgressSummary =
                                    $"순차 {step}/{queue.Count} · 재료 미확보, 다음 품목 진행";
                                _log.Write(
                                    $"[제작][순차] {step}/{queue.Count} 재료 확보 실패 · " +
                                    $"{failedPlan.DisplayName} 건너뛰기 · {materialError.Message}");
                                RefreshProductionDashboard();
                            });
                            return Task.CompletedTask;
                        },
                        (failedPlan, index, recognitionError, ct) =>
                        {
                            // The engine confirms zero crafted output, neutral
                            // screen and CLI idle before emitting this type.
                            // Never mark the queued recipe as completed/skipped.
                            ct.ThrowIfCancellationRequested();
                            string? reportedWait = longOcrWaitNotices.TryGetValue(index, out var notice)
                                ? notice : null;
                            Ui(() =>
                            {
                                _productionProgressSummary =
                                    reportedWait ?? $"순차 {index + 1}/{queue.Count} · " +
                                    $"{failedPlan.DisplayName} OCR 오류 재시도 대기";
                                _log.Write($"[제작][순환 재시도] {failedPlan.DisplayName} · " +
                                    "정상 제작 1종 진행 후 재시도 예약 · " +
                                    recognitionError.Message);
                                RefreshProductionDashboard();
                            });
                            return Task.CompletedTask;
                        },
                        waitForRetryAsync: scheduled is null ? null : (delay, ct) =>
                        {
                            if (scheduled.ShouldYield()) throw new ProductionPriorityYieldException();
                            return Task.Delay(delay, ct);
                        },
                        onOcrWaitAdvisory: (waitingPlan, index, advisory) =>
                        {
                            string message = $"[제작][OCR 장기 대기 알림] " +
                                $"순차 {index + 1}/{queue.Count} · {waitingPlan.DisplayName} · " +
                                $"안전한 화면 인식 실패 {advisory.Attempts}회 · " +
                                $"{advisory.Elapsed.TotalMinutes:0}분 이상 제작 확정 없음 · " +
                                "기존 30초 재검증/F10 정책 유지 · 추가 게임 입력 없음";
                            longOcrWaitNotices[index] = message;
                            Ui(() =>
                            {
                                _productionProgressSummary = message;
                                _log.Write(message);
                                SetStatus("제작 OCR 장기 대기 · 재시도 정책 유지", Color.DarkOrange);
                                RefreshProductionDashboard();
                                // Optional configured notifier only, no screenshot or error upload.
                                _ = _notifier.SendAlertAsync("제작 OCR 장기 대기", message, false);
                            });
                        }, completedIndices: restored?.CompletedIndices, skippedIndices: restored?.SkippedIndices);
                        journalLease.FinishQueue(queueResult.Completed, queueResult.Skipped);
                        if (scheduled is not null) scheduled.Finished = queueResult.Skipped == 0;
                        Ui(() =>
                        {
                            _craftingPage.ClearCompletedQueue();
                            _productionProgressSummary = queueResult.Skipped > 0
                                ? $"순차 제작 종료 · 완료 {queueResult.Completed}종 / 재료 미확보 {queueResult.Skipped}종"
                                : "전체 순차 제작 목표 작업 완료";
                            _log.Write(queueResult.Skipped > 0
                                ? $"[제작][순차] 완료 {queueResult.Completed}종 · 재료 미확보 건너뜀 {queueResult.Skipped}종 · 미완료 품목은 대기 목록 유지"
                                : "[제작] 전체 순차 제작 목표 작업 완료");
                            FinishCraftingTelegramStatus(_productionProgressSummary);
                            RefreshProductionDashboard();
                        });
                    }
                    catch (ProductionPriorityYieldException) when (scheduled is not null)
                    {
                        scheduled.Yielded = true;
                    }
                    catch (OperationCanceledException ex)
                    {
                        Ui(() =>
                        {
                            if (token.IsCancellationRequested)
                            {
                                _log.Write("[제작] 정지되었습니다. · 정지 요청 수신");
                                FinishCraftingTelegramStatus("사용자 정지로 제작 중단", "정지 요청",
                                    CraftingTelegramPhase.Stopped);
                            }
                            else
                            {
                                FinishCraftingTelegramStatus("제작 안전 정지", ex.Message,
                                    CraftingTelegramPhase.Failed);
                                _runError = ex.Message;
                                _logExpanded = true;
                                ApplyLogVisibility();
                                _log.Write("[제작] 안전 정지: " + ex.Message);
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        Ui(() =>
                        {
                            FinishCraftingTelegramStatus("제작 오류", ex.Message,
                                CraftingTelegramPhase.Failed);
                            _runError = ex.Message;
                            _logExpanded = true;
                            ApplyLogVisibility();
                            _log.Write("[제작] 오류: " + ex.Message);
                            _ = SendRuntimeAlertAsync("제작 오류", ex.Message, true, stopped: true);
                        });
                    }
                    finally
                    {
                        Ui(() =>
                        {
                            _dungeonStoppedAt = DateTime.Now;
                            _activeMode = null;
                            _mode.Enabled = true;
                            UpdateAbyssSelectorVisibility();
                            RefreshModeStatus();
                            if (_runError is not null)
                                SetStatus("오류: " + _runError, Color.Salmon);
                            UpdateStats();
                            RefreshProductionDashboard();
                        });
                    }
                }
            });
            journalTransferredToWorker = true;
        }
        catch (OperationCanceledException) when (prepareToken.IsCancellationRequested)
        {
            _log.Write("[제작] 시작 준비 중 정지");
            SetStatus("제작 정지", Blue);
        }
        catch (Exception ex)
        {
            if (_craftingTelegramRunning)
                FinishCraftingTelegramStatus("제작 시작 실패", ex.Message,
                    CraftingTelegramPhase.Failed);
            _log.Write("[제작] 시작 실패: " + ex.Message);
            SetStatus("제작 시작 실패", Color.Salmon);
            _ = SendRuntimeAlertAsync("제작 시작 실패", ex.Message, true);
        }
        finally
        {
            if (!journalTransferredToWorker)
                restartJournal?.Dispose();
            _productionPreparationCts = null;
            _starting = false;
        }
    }
}
