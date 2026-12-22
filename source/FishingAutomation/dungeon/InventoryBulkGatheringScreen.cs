using FishingAutomation;
using System.Diagnostics;

namespace DungeonVisionBot;

/// <summary>
/// Zero-wing bulk gathering. Supported raw materials use the user-confirmed
/// Life Skill 100-action route first. The inventory 100-item quest remains only
/// as a fallback/helper route when a direct life-skill mapping is unavailable.
/// CLI is read-only and inventory quantity is the source of truth.
/// </summary>
internal sealed class InventoryBulkGatheringScreen : IGatheringScreen, IGatheringStopVisualProbe
{
    private readonly MabinogiMobileCli _cli;
    private readonly GatheringCliData _data;
    private readonly CraftingCliData _inventory;
    private readonly GatheringScreen _fallback;
    private readonly GatheringVision _navigationVision = new();
    private readonly ProductionUiRuntime _ui;
    private readonly ProductionStageMachine _stage = new("채집");
    private bool _requiresEmptyBottle;
    private Bitmap? _nearestTransitionFrame;
    private static readonly Rectangle EmptyBottleMessageArea = new(217, 656, 391, 84);
    private static readonly Rectangle EmptyBottleItemArea = new(205, 743, 214, 72);
    private static readonly Rectangle EmptyBottleCountArea = new(512, 746, 99, 62);
    private static readonly Rectangle EmptyBottleCancelArea = new(342, 890, 119, 65);

    // Fixed 800x1000 client coordinates confirmed from the live profile/life-skill UI.
    private static readonly Point ProfileLifeSkillPoint = new(400, 944);
    private const string LifeSkillNearestHelpTemplate =
        "dungeon/templates/life_skill_nearest_help.png";
    // Restrict template matching to the lower-left portion of the life-skill detail popup.
    // This avoids unrelated '?' help icons elsewhere on the screen.
    private static readonly Rectangle LifeSkillNearestHelpArea = new(150, 400, 260, 250);

    private static bool TryLifeSkillCategoryPoint(string category, out Point point)
    {
        point = category switch
        {
            "일상 채집" => new Point(222, 206),
            "나무 베기" => new Point(341, 206),
            "광석 캐기" => new Point(460, 206),
            "약초 채집" => new Point(578, 206),
            "양털 깎기" => new Point(222, 383),
            "추수" => new Point(341, 383),
            "호미질" => new Point(460, 383),
            _ => Point.Empty
        };
        return point != Point.Empty;
    }

    internal string InputMode => _ui.InputMode;
    internal event Action<string>? Log;

    internal InventoryBulkGatheringScreen(
        nint hwnd,
        AppSettings settings,
        string debugDir,
        MabinogiMobileCli cli,
        GatheringCliData data)
    {
        _cli = cli;
        _data = data;
        _inventory = new CraftingCliData(cli);
        _fallback = new GatheringScreen(hwnd, settings, debugDir, cli, data);
        _fallback.Log += text => Log?.Invoke(text);
        _ui = new ProductionUiRuntime(hwnd, settings, debugDir, "bulk-gathering");
        _ui.Log += text => Log?.Invoke(text);
        _stage.Changed += (stage, detail) =>
            Log?.Invoke($"[대량 채집][상태] {stage} · {detail}");
    }

    internal Task<bool> CheckInterruptionsAsync(CancellationToken ct) => _ui.CheckInterruptionsAsync(ct);

    private Bitmap Capture(CancellationToken ct) => _ui.Capture(ct);

    public async Task StartAsync(GatheringPlan plan, CancellationToken ct)
    {
        if (!LivingSkillGatheringCatalog.TryResolveBulk(plan.DisplayName, out var source))
        {
            string kind = LivingSkillGatheringCatalog.IsQuestOnlyMaterial(plan.DisplayName)
                ? "곤충채집/제작 퀘스트 전용"
                : "생활 스킬 직접 매핑 미확정";
            throw new InvalidOperationException(
                $"{plan.DisplayName}은(는) {kind} 재료라 생활 스킬 자동 채집을 시작할 수 없습니다.");
        }

        _requiresEmptyBottle = source.RequiresEmptyBottle;
        _stage.Move(ProductionStage.OpenHub, $"생활 스킬 · {source.Category}");
        Log?.Invoke(
            $"[대량 채집] 생활 스킬 100회 우선 · 생활 스킬 전용 · {plan.DisplayName} → {source.Category}/{source.TargetName}");

        var automation = new LifeSkillBulkGatheringAutomation(
            token => _data.ItemCountAsync(plan.DisplayName, token),
            token => StartLifeSkillHundredAsync(source, token),
            (before, targetTotal, token) => WaitForLifeSkillHundredStopOrTargetAsync(
                plan.DisplayName, before, targetTotal, token));
        automation.Log += text => Log?.Invoke(text);

        try
        {
            await automation.RunAsync(plan, ct);
        }
        catch (InvalidOperationException ex)
        {
            Log?.Invoke(
                $"[대량 채집] 생활 스킬 경로 실패 · 가방/재료상세 경로로 우회하지 않음 · {ex.Message}");
            throw;
        }
    }

    private static bool CanUseInventoryFallback(InvalidOperationException ex)
    {
        string message = ex.Message ?? "";
        // Only recognition/navigation failures may change route. Never hide unsafe
        // field state, inventory decrease, tool failures, or timeout after gathering.
        string[] safeNavigationFailures =
        {
            "프로필에서 생활 스킬",
            "생활 스킬 분류",
            "목록에서",
            "행의 이름/아이콘",
            "가까운 위치 찾기"
        };
        return safeNavigationFailures.Any(x =>
            message.Contains(x, StringComparison.Ordinal));
    }

    private async Task StartLifeSkillHundredAsync(
        LivingSkillGatheringSource source,
        CancellationToken ct)
    {
        if (_stage.Current is not ProductionStage.OpenHub and not ProductionStage.VerifyInventory)
            _stage.Move(ProductionStage.OpenHub, $"생활 스킬 · {source.Category}");
        else if (_stage.Current == ProductionStage.VerifyInventory)
            _stage.Move(ProductionStage.OpenHub, $"생활 스킬 반복 · {source.Category}");

        if (!TryLifeSkillCategoryPoint(source.Category, out Point categoryPoint))
            throw new InvalidOperationException(
                $"생활 스킬 분류 {source.Category}의 고정좌표가 등록되어 있지 않습니다.");

        // C is a toggle. Press it once, then prove that the profile opened.
        // Never keep toggling merely because one OCR read missed 전투력/생활력.
        // A second C is allowed only when the screen is still effectively unchanged
        // from the pre-C field frame on two independent profile regions.
        bool profileConfirmed = false;
        for (int attempt = 1; attempt <= 2 && !profileConfirmed; attempt++)
        {
            using var beforeProfileOpen = Capture(ct);
            Log?.Invoke($"[대량 채집] 프로필 열기 · C 입력 {attempt}/2");
            _ui.TapFresh(0x2E, ct);

            var observation = await WaitForProfileOpenAsync(beforeProfileOpen, ct);
            if (observation.Confirmed)
            {
                profileConfirmed = true;
                Log?.Invoke(
                    $"[대량 채집] 프로필 화면 확인 · {observation.Evidence} · C 추가 입력 없음");
                break;
            }

            if (!observation.MayRetryToggle)
            {
                using var failed = Capture(ct);
                throw Fail(
                    failed,
                    "C 입력 후 화면 전환은 감지됐지만 프로필 확정 증거가 부족합니다. " +
                    "토글키 C를 다시 누르지 않고 안전하게 정지합니다.");
            }

            if (attempt < 2)
            {
                Log?.Invoke(
                    "[대량 채집] C 입력 후 프로필 영역 변화 없음 2개 영역 확인 · " +
                    "프로필이 열리지 않은 것으로 보고 C 1회만 재시도");
                await Task.Delay(350, ct);
            }
        }

        if (!profileConfirmed)
        {
            using var failed = Capture(ct);
            throw Fail(
                failed,
                "C 입력 후 프로필 화면을 확인하지 못했습니다. " +
                "전투력/생활력 OCR 또는 프로필 고정 화면전환 증거가 필요합니다.");
        }

        Log?.Invoke(
            $"[대량 채집] 생활 스킬 고정좌표 클릭 · ({ProfileLifeSkillPoint.X},{ProfileLifeSkillPoint.Y})");
        _ui.ClickFresh(ProfileLifeSkillPoint, ct);
        await Task.Delay(230, ct);

        await _ui.VerifyStableAnchorAsync(
            "생활 스킬",
            new Rectangle(10, 20, 240, 100),
            ct,
            "고정좌표 클릭 후 생활 스킬 화면 제목을 확인하지 못했습니다.",
            dimText: false,
            extraObservations: 3);
        Log?.Invoke("[대량 채집] 생활 스킬 화면 진입 확인 · 상단 제목 2프레임 안정");

        _stage.Move(ProductionStage.SelectCategory, source.Category);
        Log?.Invoke(
            $"[대량 채집] 생활 스킬 분류 고정좌표 클릭 · {source.Category} · ({categoryPoint.X},{categoryPoint.Y})");
        _ui.ClickFresh(categoryPoint, ct);

        bool resetNestList = LifeSkillListLayout.NeedsNestTopReset(source.Category, source.TargetName);
        if (resetNestList)
        {
            await Task.Delay(500, ct);
            // The nest is the first row of 일상 채집. The UI may retain a
            // previous scroll offset (2026-10-21 incident showed 물 first).
            // Restore towards the beginning using only bounded list drags.
            // NO row click is permitted until the existing two-fresh-frame
            // exact OCR + icon + geometry checks succeed below.
            Log?.Invoke("[대량 채집] 둥지 맨 위 복귀 · 목록 위 방향 제한 드래그");
            for (int reset = 0; reset < LifeSkillListLayout.MaxNestTopResetSwipes; reset++)
            {
                ct.ThrowIfCancellationRequested();
                using (var frame = Capture(ct))
                {
                    _ui.DragFresh(
                        LifeSkillListLayout.SafeDragEnd,
                        LifeSkillListLayout.SafeDragStart,
                        450, ct);
                }
                await Task.Delay(420, ct);
            }
        }

        _stage.Move(ProductionStage.Search, source.TargetName);
        if (LifeSkillListLayout.TryFixedRowPoint(
                source.Category,
                source.TargetName,
                out Point fixedRowPoint))
        {
            if (!resetNestList)
                await Task.Delay(500, ct);
            // Confirmed one-page categories never drag. The selected fixed row is
            // followed directly by the shared fixed "가까운 위치 찾기" coordinate.
            Log?.Invoke(
                $"[대량 채집] {source.Category} 한 페이지 고정좌표 · {source.TargetName} · " +
                $"({fixedRowPoint.X},{fixedRowPoint.Y}) · 드래그 없음");
            _ui.ClickFresh(fixedRowPoint, ct);
        }
        else
        {
            var row = await FindStableLifeSkillRowAsync(source, ct);
            if (row is null)
            {
                using var failed = Capture(ct);
                throw Fail(failed,
                    $"{source.Category} 고정좌표 클릭 후 {source.TargetName} 행을 OCR+아이콘 구조로 확인하지 못했습니다.");
            }

            // V3.1.70: FindStableLifeSkillRowAsync already performed TWO independent
            // exact-text + matching-icon observations, with OCR box geometry
            // stability (overlap/center) across fresh screen captures.
            // The live 21:12 error found "굵은 나무" twice, then rejected the
            // unchanged row during an unnecessary third 3-attempt OCR pass.
            // Click the SECOND verified OCR row immediately, not a fixed Y
            // coordinate and not an icon-only guess. If either frame fails,
            // FindStableLifeSkillRowAsync returns null and no click is sent.
            Log?.Invoke(
                $"[대량 채집] 두 화면 인증 완료 · {source.Category}/{source.TargetName} · " +
                $"exact OCR+동일행+아이콘 · 2/2 · 동적 OCR 좌표 클릭 " +
                $"({Math.Clamp(row.Value.Center.X, 180, 740)},{row.Value.Center.Y})");
            _ui.ClickFresh(new Point(
                Math.Clamp(row.Value.Center.X, 180, 740),
                row.Value.Center.Y), ct);
        }
        await Task.Delay(170, ct);

        // The selected material row already identifies the target. Do not OCR the
        // material name or the "가까운 위치 찾기" text again. The detail popup can
        // have different heights, so use the stable '?' help icon beside that link
        // as a visual anchor and click a scaled offset to its left.
        Log?.Invoke(
            $"[대량 채집] {source.TargetName} 선택 후 상세 품목명/가까운 위치 문구 OCR 생략 · ? 이미지 기준");

        _stage.Move(ProductionStage.Detail, source.TargetName);
        _stage.Move(ProductionStage.Travel, $"{source.TargetName} 가까운 위치");
        _nearestTransitionFrame?.Dispose();
        _nearestTransitionFrame = null;
        await ClickLifeSkillNearestLocationAsync(source.TargetName, ct);
        await ResolveLifeSkillNearestResultAsync(source.TargetName, ct);

        Log?.Invoke(
            $"[대량 채집] {source.Category} · {source.TargetName} · 가까운 위치 분기 완료 후 목표 수량/100회 자연 종료 감시 · " +
            "100회는 행동 횟수이며 획득 수량과 분리 · 목표 재료를 먼저 확보하면 안전 정지");
        await Task.Delay(350, ct);
    }

    private static Point LifeSkillNearestClickPoint(
        DetectionResult current,
        string targetName,
        int nominalLeftOffset)
    {
        // The supplied rice/tree captures place the clickable link immediately
        // left of the help icon. Scale the offset with the matched icon width so
        // render-scale differences do not shift the click onto the '?' itself.
        double scale = current.Bounds.Width / 16.0;
        int minOffset = Math.Max(36, nominalLeftOffset - 14);
        int maxOffset = Math.Min(118, nominalLeftOffset + 18);
        int leftOffset = Math.Clamp(
            (int)Math.Round(nominalLeftOffset * scale),
            minOffset,
            maxOffset);
        Point clickPoint = new(
            current.Center.X - leftOffset,
            current.Center.Y);

        if (!LifeSkillNearestHelpArea.Contains(current.Center) ||
            clickPoint.X < 140 || clickPoint.X > 390 ||
            clickPoint.Y < 400 || clickPoint.Y > 650)
            throw new InvalidOperationException(
                $"{targetName} 가까운 위치 기준 ? 이미지/클릭 좌표가 안전 영역을 벗어났습니다.");

        return clickPoint;
    }

    private async Task ClickLifeSkillNearestLocationAsync(
        string targetName,
        CancellationToken ct,
        int nominalLeftOffset = 56,
        string phase = "초기")
    {
        Point clickPoint = Point.Empty;
        var found = await _ui.ClickOffsetFromStableBrightTemplateAsync(
            LifeSkillNearestHelpTemplate,
            LifeSkillNearestHelpArea,
            current =>
            {
                clickPoint = LifeSkillNearestClickPoint(
                    current,
                    targetName,
                    nominalLeftOffset);
                return clickPoint;
            },
            ct,
            $"{targetName} 생활 스킬 상세창에서 가까운 위치 기준 ? 이미지를 안정적으로 확인하지 못했습니다.",
            threshold: 0.78,
            minScale: 0.75,
            maxScale: 1.35,
            step: 0.05,
            settleMs: 160,
            maxObservations: 5);

        Log?.Invoke(
            $"[대량 채집] 가까운 위치 찾기 · {phase} · ? 이미지 2프레임 + 클릭 직전 재확인 · " +
            $"score={found.Score:F3} · ?=({found.Center.X},{found.Center.Y}) · " +
            $"클릭=({clickPoint.X},{clickPoint.Y}) · offset={nominalLeftOffset} · OCR 없음");
    }

    private async Task<bool> TryRetryLifeSkillNearestLocationAsync(
        string targetName,
        int retryNumber,
        int nominalLeftOffset,
        CancellationToken ct)
    {
        DetectionResult? first = null;
        DetectionResult second = DetectionResult.NotFound;

        for (int pass = 0; pass < 2; pass++)
        {
            using var frame = Capture(ct);
            var found = _ui.FindBrightTemplate(
                frame,
                LifeSkillNearestHelpArea,
                LifeSkillNearestHelpTemplate,
                threshold: 0.78,
                minScale: 0.75,
                maxScale: 1.35,
                step: 0.05);

            if (!found.Found)
                return false;

            if (pass == 0)
            {
                first = found;
                await Task.Delay(160, ct);
                continue;
            }

            if (first is null || !ProductionUiRuntime.Stable(first.Value.Bounds, found.Bounds))
                return false;

            second = found;
        }

        Point clickPoint = LifeSkillNearestClickPoint(
            second,
            targetName,
            nominalLeftOffset);
        _ui.ClickFresh(clickPoint, ct);
        Log?.Invoke(
            $"[대량 채집] 가까운 위치 무반응 재클릭 {retryNumber}/2 · " +
            $"?=({second.Center.X},{second.Center.Y}) · 클릭=({clickPoint.X},{clickPoint.Y}) · " +
            $"offset={nominalLeftOffset} · 상세창 ? 기준이 계속 보일 때만 입력");
        return true;
    }

    // Exact live 2026-11-03 screenshot: an ESC-labelled "취소" button,
    // "퀘스트를 위해 필요한 아이템이 없습니다" title, and "빈 병 0/1".
    // Title, item, amount and cancel must ALL be present on two fresh frames.
    private async Task<bool> HasEmptyBottleShortagePopupAsync(
        Bitmap frame, CancellationToken ct)
    {
        if (frame.Width != 800 || frame.Height != 1000)
            return false;
        var heading = await _ui.Ocr.FindTextAsync(frame, EmptyBottleMessageArea,
            "퀘스트를 위해 필요한 아이템이 없습니다", 2, true, ct);
        if (!heading.Found) return false;

        var bottle = await _ui.FindUniqueAsync(frame, EmptyBottleItemArea,
            "빈 병", ct, dimText: true);
        if (bottle is null) return false;

        var countLines = await _ui.Ocr.ReadLinesAsync(
            frame, EmptyBottleCountArea, 3, ct);
        bool zeroOfOne = countLines.Any(line =>
            System.Text.RegularExpressions.Regex.IsMatch(
                line.ReadText ?? "", @"0\s*[/／]\s*1"));
        if (!zeroOfOne) return false;

        var cancel = await _ui.FindCompactAsync(
            frame, EmptyBottleCancelArea, "취소", ct);
        return cancel is not null;
    }

    private async Task<bool> IsLifeSkillOrProfileOpenAsync(
        Bitmap frame, CancellationToken ct)
    {
        var skillTitle = await _ui.FindCompactAsync(
            frame, new Rectangle(10, 24, 240, 95), "생활 스킬", ct);
        if (skillTitle is not null) return true;

        // ESC from the life-skill list may expose its original profile page.
        // Accept the profile only with independent stat + lower life-skill label.
        var lower = await _ui.FindCompactAsync(
            frame, new Rectangle(245, 869, 310, 119), "생활 스킬", ct);
        if (lower is null) return false;
        return await _ui.FindUniqueAsync(
                frame, new Rectangle(120, 630, 390, 250), "전투력", ct) is not null ||
               await _ui.FindUniqueAsync(
                frame, new Rectangle(120, 630, 390, 250), "생활력", ct) is not null;
    }

    private async Task<bool> IsEmptyBottleRecoveryFieldAsync(
        Bitmap frame, CancellationToken ct)
    {
        if (frame.Width != 800 || frame.Height != 1000 ||
            GatheringVision.HasStopButton(frame))
            return false;

        // The user confirmed K, I and Space are always visible on the ordinary
        // world field. Their three separated HUD ROIs do not include the
        // minimap or changing scenery.
        bool k = _ui.FindTemplate(frame, new Rectangle(0, 820, 180, 180),
            "abyss/templates/outside_k_v75.png", 0.72).Found;
        bool i = _ui.FindTemplate(frame, new Rectangle(620, 800, 180, 200),
            "abyss/templates/outside_i_v75.png", 0.72).Found;
        if (!k || !i) return false;
        return await _ui.FindCompactAsync(
            frame, new Rectangle(396, 879, 79, 48), "Space", ct) is not null;
    }

    private static bool CanExitEmptyBottlePopup(
        bool firstPopup, bool secondPopup, bool idleOutsideDungeon)
        => firstPopup && secondPopup && idleOutsideDungeon;

    private async Task TryRecoverEmptyBottleShortageAsync(CancellationToken ct)
    {
        if (!_requiresEmptyBottle) return;
        using var observed = Capture(ct);
        if (!await HasEmptyBottleShortagePopupAsync(observed, ct)) return;

        await Task.Delay(180, ct);
        using var confirmed = Capture(ct);
        if (!await HasEmptyBottleShortagePopupAsync(confirmed, ct)) return;

        var activity = await _data.ActivityAsync(ct);
        bool outside = activity.DungeonState == "NotInDungeon" &&
            !activity.IsDead && !activity.IsInCombat &&
            !activity.IsAutoTraveling && !activity.IsGathering &&
            !activity.IsFishing && !activity.IsInScenario &&
            !activity.IsPlayingTutorial;
        if (!CanExitEmptyBottlePopup(true, true, outside))
            throw Fail(confirmed,
                "빈 병 부족 안내창은 확인됐지만 채집/이동 중 또는 던전 밖 상태 미확인 · ESC 금지");

        long bottles = await _data.ItemCountAsync("빈 병", ct);
        if (bottles != 0)
            throw Fail(confirmed,
                $"빈 병 팝업 0/1과 CLI 재고 {bottles}개 불일치 · ESC/품목 보류 자동 처리 금지");

        // The popup explicitly advertises ESC 취소. Never use an unverified
        // ESC click if the modal vanished between OCR and input.
        await _ui.TapVerifiedFreshAsync(0x01,
            frame => HasEmptyBottleShortagePopupAsync(frame, ct), ct);
        Log?.Invoke("[대량 채집][빈 병 0/1] 확인된 안내창에서 ESC 취소 1회 · 생활 스킬 화면 정리 시작");

        int worldFrames = 0;
        for (int attempt = 1; attempt <= 8; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(450, ct);
            using var frame = Capture(ct);

            bool world = await IsEmptyBottleRecoveryFieldAsync(frame, ct);
            var freshActivity = await _data.ActivityAsync(ct);
            bool idleField = world && GatheringSafetyPolicy.IsSafeField(freshActivity) &&
                !freshActivity.IsGathering && !freshActivity.IsFishing &&
                !freshActivity.IsAutoTraveling;
            worldFrames = idleField ? worldFrames + 1 : 0;
            if (worldFrames >= 2)
            {
                Log?.Invoke("[대량 채집][빈 병 부족] 일반 필드 K/I/Space 2프레임 + CLI 안전 대기 확인 · " +
                    "현재 품목만 보류, 다른 가공으로 복귀");
                throw new RecoveredEmptyBottleGatheringHoldException();
            }
            if (world) continue;

            bool lifeSkill = await IsLifeSkillOrProfileOpenAsync(frame, ct);
            if (!lifeSkill)
                continue; // Unknown transition: observe, no blind ESC.

            await Task.Delay(160, ct);
            using var second = Capture(ct);
            if (!await IsLifeSkillOrProfileOpenAsync(second, ct))
                continue;
            await _ui.TapVerifiedFreshAsync(0x01,
                fresh => IsLifeSkillOrProfileOpenAsync(fresh, ct), ct);
            Log?.Invoke($"[대량 채집][빈 병 부족] 생활 스킬/프로필 화면 확인 · ESC 종료 {attempt}/8");
        }

        using var failed = Capture(ct);
        throw Fail(failed,
            "빈 병 부족 팝업 ESC 후 K/I/Space 일반 필드 및 CLI 종료 상태 확인 실패 · 다른 작업 입력 금지");
    }

    private async Task ResolveLifeSkillNearestResultAsync(
        string targetName,
        CancellationToken ct)
    {
        Rectangle? firstPlaceBounds = null;
        string? firstPlaceText = null;
        DateTime deadline = DateTime.UtcNow.AddSeconds(20);
        DateTime? detailAnchorGoneSince = null;
        DateTime? placeListFirstSeenAt = null;
        int helpGoneFrames = 0;
        int poll = 0;
        bool directTransitionLogged = false;

        // "가까운 위치" has two legitimate outcomes:
        // 1) direct travel/gathering begins without a place list;
        // 2) "구하는 방법" opens and the first recommended place must be clicked.
        // The detail '?' disappearing is also meaningful: it proves the click changed
        // the screen, so do not treat a slow CLI activity update as a click failure.
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            poll++;

            var activity = await _data.ActivityAsync(ct);
            if (_requiresEmptyBottle &&
                (poll == 1 || poll % 3 == 0 ||
                 !GatheringSafetyPolicy.IsSafeField(activity)))
                await TryRecoverEmptyBottleShortageAsync(ct);
            if (!GatheringSafetyPolicy.IsSafeField(activity))
                throw new InvalidOperationException(
                    $"{targetName} 가까운 위치 클릭 후 사망·대화·던전 등 진행 불가 상태가 확인되었습니다.");

            activity = await WaitForCombatEndAsync(
                activity,
                $"{targetName} 가까운 위치 결과 확인",
                ct);

            if (IsOwnedLifeSkillActivity(activity))
            {
                Log?.Invoke(
                    $"[대량 채집] 가까운 위치 결과=바로 이동형 · {targetName} · " +
                    $"AutoTraveling={activity.IsAutoTraveling}, Gathering={activity.IsGathering}, " +
                    $"Fishing={activity.IsFishing}, MainButton={activity.MainButtonState} · 추가 장소 클릭 없음");
                return;
            }

            using var frame = Capture(ct);
            var firstPlace = await _navigationVision.FirstPlaceAsync(frame, ct);
            bool placeListVisible = firstPlace is not null ||
                await _navigationVision.HasPlaceListHeaderAsync(frame, ct);

            if (placeListVisible && placeListFirstSeenAt is null)
            {
                placeListFirstSeenAt = DateTime.UtcNow;
                Log?.Invoke(
                    $"[대량 채집] 가까운 위치 결과 후보=추천 장소형 · {targetName} · " +
                    "구하는 방법 헤더 확인 · 첫 장소 행 안정화 대기");
            }

            if (firstPlace is not null)
            {
                if (firstPlaceBounds is null)
                {
                    firstPlaceBounds = firstPlace.Value.Bounds;
                    firstPlaceText = firstPlace.Value.Text;
                    await Task.Delay(160, ct);
                    continue;
                }

                if (!GatheringNavigationPolicy.IsStableFirstRow(
                        firstPlaceBounds.Value,
                        firstPlace.Value.Bounds))
                    throw Fail(
                        frame,
                        $"{targetName} 추천 장소 첫 행 위치가 두 프레임에서 안정적으로 일치하지 않았습니다.");

                Point click = new(
                    firstPlace.Value.Bounds.Left + firstPlace.Value.Bounds.Width / 2,
                    firstPlace.Value.Bounds.Top + firstPlace.Value.Bounds.Height / 2);

                string display = string.IsNullOrWhiteSpace(firstPlace.Value.Text)
                    ? firstPlaceText ?? "첫 번째 장소"
                    : firstPlace.Value.Text;

                Log?.Invoke(
                    $"[대량 채집] 가까운 위치 결과=추천 장소형 · {targetName} · " +
                    $"첫 장소 {display} · 행 위치 2프레임 확인 · ({click.X},{click.Y}) 클릭");
                _ui.ClickFresh(click, ct);
                return;
            }

            firstPlaceBounds = null;
            firstPlaceText = null;

            var help = _ui.FindBrightTemplate(
                frame,
                LifeSkillNearestHelpArea,
                LifeSkillNearestHelpTemplate,
                threshold: 0.78,
                minScale: 0.75,
                maxScale: 1.35,
                step: 0.05);

            if (help.Found)
            {
                helpGoneFrames = 0;
                detailAnchorGoneSince = null;
                directTransitionLogged = false;

                // Retry only while the original detail '?' is still present and the
                // recommendation list has not appeared. Never click during a transition.
                if (!placeListVisible && (poll == 4 || poll == 8))
                {
                    int retryNumber = poll == 4 ? 1 : 2;
                    int retryOffset = retryNumber == 1 ? 56 : 84;
                    bool retried = await TryRetryLifeSkillNearestLocationAsync(
                        targetName,
                        retryNumber,
                        retryOffset,
                        ct);
                    if (retried)
                    {
                        await Task.Delay(500, ct);
                        continue;
                    }
                }
            }
            else
            {
                helpGoneFrames++;
                if (helpGoneFrames >= 2 && detailAnchorGoneSince is null)
                {
                    detailAnchorGoneSince = DateTime.UtcNow;
                    _nearestTransitionFrame?.Dispose();
                    _nearestTransitionFrame = new Bitmap(frame);
                    Log?.Invoke(
                        $"[대량 채집] 가까운 위치 클릭 반영 후보 · {targetName} · " +
                        "상세창 ? 2프레임 소실 · CLI/추천 장소 늦은 반영 대기");
                }

                if (!placeListVisible &&
                    detailAnchorGoneSince is DateTime goneAt &&
                    DateTime.UtcNow - goneAt >= TimeSpan.FromSeconds(4))
                {
                    if (!directTransitionLogged)
                    {
                        directTransitionLogged = true;
                        Log?.Invoke(
                            $"[대량 채집] 가까운 위치 결과=직접 전환형 · {targetName} · " +
                            "상세창 ? 소실 4초 유지 + 추천 장소 헤더 없음 · " +
                            "위치 선택 반영 · 실제 이동/채집 여부는 CLI 활동과 재고로 계속 확인");
                    }
                    return;
                }
            }

            if (placeListFirstSeenAt is DateTime listSeenAt &&
                DateTime.UtcNow - listSeenAt >= TimeSpan.FromSeconds(12))
            {
                using var listFailed = Capture(ct);
                throw Fail(
                    listFailed,
                    $"{targetName} 추천 장소 목록의 구하는 방법 헤더는 확인했지만 첫 장소 행을 12초 안에 안정적으로 확인하지 못했습니다.");
            }

            await Task.Delay(350, ct);
        }

        using var failed = Capture(ct);
        if (detailAnchorGoneSince is not null)
            throw Fail(
                failed,
                $"{targetName} 가까운 위치 클릭으로 상세창 ?는 사라졌지만 20초 안에 직접 이동/채집 또는 추천 장소 분기를 확정하지 못했습니다.");

        throw Fail(
            failed,
            $"{targetName} 가까운 위치 클릭 후 상세창 ?가 계속 남아 있고 CLI 자동이동/채집이나 추천 장소 목록도 확인하지 못했습니다.");
    }

    private async Task<(bool Confirmed, bool MayRetryToggle, string Evidence)> WaitForProfileOpenAsync(
        Bitmap beforeOpen,
        CancellationToken ct)
    {
        var profileBody = new Rectangle(80, 120, 640, 760);
        var bottomBand = new Rectangle(245, 870, 310, 120);
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        int stableProfileFrames = 0;
        double lastBodyChange = 0;
        double lastBottomChange = 0;
        string lastEvidence = "확인 증거 없음";

        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            using var frame = Capture(ct);

            var power = await FindUniqueAsync(
                frame, new Rectangle(120, 630, 390, 250), "전투력", ct);
            var vitality = await FindUniqueAsync(
                frame, new Rectangle(120, 630, 390, 250), "생활력", ct);
            var lifeSkill = await _ui.Ocr.FindCompactLabelAsync(
                frame,
                bottomBand,
                "생활 스킬",
                ct);

            lastBodyChange = ProductionUiRuntime.MeasureVisualChangeRatio(
                beforeOpen,
                frame,
                profileBody,
                sampleStep: 8,
                channelDelta: 24);
            lastBottomChange = ProductionUiRuntime.MeasureVisualChangeRatio(
                beforeOpen,
                frame,
                bottomBand,
                sampleStep: 6,
                channelDelta: 24);

            bool primaryStatOcr = power is not null || vitality is not null;
            bool confirmed = LifeSkillProfilePolicy.IsConfirmed(
                primaryStatOcr,
                lifeSkill.Found,
                lastBodyChange,
                lastBottomChange);

            if (confirmed)
            {
                stableProfileFrames++;
                lastEvidence = primaryStatOcr
                    ? "전투력/생활력 OCR"
                    : lifeSkill.Found
                        ? $"하단 생활 스킬 OCR + 화면전환 body={lastBodyChange:F2}"
                        : $"프로필 고정 화면전환 body={lastBodyChange:F2}, bottom={lastBottomChange:F2}";

                if (stableProfileFrames >= 2)
                    return (true, false, lastEvidence);
            }
            else
            {
                stableProfileFrames = 0;
            }

            await Task.Delay(180, ct);
        }

        bool mayRetry = LifeSkillProfilePolicy.MayRetryToggle(
            lastBodyChange,
            lastBottomChange);
        Log?.Invoke(
            $"[대량 채집] 프로필 확인 미확정 · bodyChange={lastBodyChange:F3} · " +
            $"bottomChange={lastBottomChange:F3} · C재시도={(mayRetry ? "허용" : "금지")}");
        return (false, mayRetry, lastEvidence);
    }

    private async Task<DetectionResult?> FindStableLifeSkillRowAsync(
        LivingSkillGatheringSource source,
        CancellationToken ct)
    {
        // 추수는 현재 확인된 밀/옥수수/콩/쌀/귀리가 첫 화면 한 페이지에 모두 보인다.
        // 불필요한 드래그는 행 위치를 흔들 수 있으므로 추수는 첫 화면만 검사한다.
        // 다른 카테고리는 기존처럼 목록 영역만 제한적으로 스크롤한다.
        // Last 2026-11-05 V3.2.92 failure screenshot shows 산뜻 버섯 at
        // y~930. The old y<845 ROI excluded that plainly visible last row.
        // Search the expanded actual list region; TWO independent exact OCR
        // + same-row icon + stable geometry confirmations still gate clicking.
        var listRoi = LifeSkillListLayout.VerifiedListSearchRoi;
        int maxPages = LifeSkillListLayout.NeverScroll(source.Category) ? 1 : 9;
        if (LifeSkillListLayout.NeedsSecondWoolPage(source.Category, source.TargetName))
            maxPages = 2;

        var firstPageSettle = System.Diagnostics.Stopwatch.StartNew();
        int page = 0;
        while (page < maxPages)
        {
            ct.ThrowIfCancellationRequested();

            bool beforeListSettles = page == 0 && firstPageSettle.ElapsedMilliseconds < 500;
            DetectionResult? first = null;
            using (var frame = Capture(ct))
            {
                first = await FindLifeSkillLabelAsync(
                    frame,
                    listRoi,
                    source.TargetName,
                    ct);
                if (first is not null && !HasRowIconVisual(frame, first.Value.Bounds))
                    first = null;
            }

            if (first is not null)
            {
                await Task.Delay(160, ct);
                using var fresh = Capture(ct);
                var second = await FindLifeSkillLabelAsync(
                    fresh,
                    listRoi,
                    source.TargetName,
                    ct);
                Log?.Invoke($"[대량 채집][행 안정성] first={first.Value.Bounds} second={second?.Bounds} " +
                    $"stable={second is not null && GatheringNavigationPolicy.IsStableFirstRow(first.Value.Bounds, second.Value.Bounds)}");
                if (second is not null &&
                    GatheringNavigationPolicy.IsStableFirstRow(first.Value.Bounds, second.Value.Bounds) &&
                    HasRowIconVisual(fresh, second.Value.Bounds))
                {
                    string mode = source.TargetName.Length == 1 ? "compact exact" : "OCR exact";
                    Log?.Invoke(
                        $"[대량 채집] 생활 스킬 행 확인 · {source.Category}/{source.TargetName} · {mode} + 같은 행 아이콘");
                    return second;
                }
            }

            // Keep the original first-page settle window before scrolling or failing.
            if (beforeListSettles)
            {
                int remainingMs = (int)Math.Max(0, 500 - firstPageSettle.ElapsedMilliseconds);
                await Task.Delay(Math.Min(140, remainingMs), ct);
                continue;
            }

            // At this point no two-frame verified target is present.
            // Never click a row based on OCR alone or on a guessed y=930.
            if (page + 1 >= maxPages)
            {
                Log?.Invoke($"[대량 채집][행 판정] {source.TargetName} · 쪽 {page + 1}/{maxPages} · 인증 실패 · 클릭 없음 · 안전 정지");
                break;
            }

            Log?.Invoke(
                $"[대량 채집][행 탐색] {source.Category}/{source.TargetName}" +
                $" · 쪽 {page + 1}/{maxPages} 인증 실패 · 제한 스크롤 후 다시 확인" +
                $" · OCR y={listRoi.Top}..{listRoi.Bottom}");

            using (var frame = Capture(ct))
            {
                _ui.DragFresh(
                    LifeSkillListLayout.SafeDragStart,
                    LifeSkillListLayout.SafeDragEnd,
                    450,
                    ct);
            }
            await Task.Delay(420, ct);
            page++;
        }

        return null;
    }

    private async Task<DetectionResult?> FindLifeSkillLabelAsync(
        Bitmap frame,
        Rectangle roi,
        string targetName,
        CancellationToken ct)
    {
        // Windows OCR is less reliable for a single Hangul syllable such as 밀/콩/쌀.
        // Keep exact matching, but use the compact-label recognizer for one-syllable
        // life-skill names. Longer names retain the existing dim-text exact matcher.
        if (targetName.Length == 1)
        {
            var compact = await _ui.Ocr.FindCompactLabelAsync(frame, roi, targetName, ct);
            return compact.Found ? compact : null;
        }

        return await LifeSkillRowRecognition.FindAsync(_ui.Ocr, frame, roi, targetName, ct, text => Log?.Invoke(text));
    }

    private bool HasRowIconVisual(Bitmap frame, Rectangle textBounds)
        => LifeSkillRowRecognition.HasIcon(frame, textBounds, text => Log?.Invoke(text));

    private async Task<bool> WaitForLifeSkillHundredStopOrTargetAsync(
        string displayName,
        long before,
        long targetTotal,
        CancellationToken ct)
    {
        // CLI reads run the production checkpoint before and after each query.
        // Use the gathering policy there as well as when activity reports dialogue.
        using var interruptions = ProductionInterruptionCheckpoint.Install(
            _ui.CheckGatheringInterruptionsAsync, ct);

        // Monotonic elapsed time; only actual gains renew the progress window.
        var watch = Stopwatch.StartNew();
        TimeSpan lastProgressElapsed = TimeSpan.Zero;
        long last = before;
        bool sawActive = false;
        bool sawGain = false;
        int stableIdle = 0;
        TimeSpan lastBottleProbe = TimeSpan.FromMinutes(-1);

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var activity = await _data.ActivityAsync(ct);
            if (_requiresEmptyBottle &&
                (!GatheringSafetyPolicy.IsSafeField(activity) ||
                 (!IsOwnedLifeSkillActivity(activity) &&
                  watch.Elapsed - lastBottleProbe >= TimeSpan.FromSeconds(4))))
            {
                lastBottleProbe = watch.Elapsed;
                await TryRecoverEmptyBottleShortageAsync(ct);
            }
            if (activity.IsDialoguePlaying && !activity.IsDead &&
                !activity.IsInCombat && activity.DungeonState == "NotInDungeon")
            {
                await _ui.CheckGatheringInterruptionsAsync(ct);
                activity = await _data.ActivityAsync(ct);
            }

            if (!GatheringSafetyPolicy.IsSafeField(activity))
                throw new InvalidOperationException(
                    "생활 스킬 100회 채집 중 사망·대화·던전 등 진행 불가 상태가 확인되어 정지합니다.");
            activity = await WaitForCombatEndAsync(activity, $"{displayName} 100회 진행", ct);
            long current = await _data.ItemCountAsync(displayName, ct);
            long gain = current - before;

            if (current < before || current < last)
                throw new InvalidOperationException(
                    $"{displayName} 생활 스킬 100회 중 재고가 감소해 정지합니다.");

            if (current > last)
            {
                Log?.Invoke(
                    $"[대량 채집] {displayName} 100회 수량 변화 · {before}→{current} · +{gain}");
                last = current;
                lastProgressElapsed = watch.Elapsed;
                sawGain = true;
            }

            bool active = IsOwnedLifeSkillActivity(activity);
            sawActive |= active;

            // Direct-nearest transitions can be visually confirmed before the CLI
            // publishes AutoTraveling/Gathering. Give that handoff time to settle,
            // but do not wait the full 30-minute cycle if neither activity nor
            // inventory gain ever appears.
            if (!sawActive &&
                !sawGain &&
                watch.Elapsed >= TimeSpan.FromSeconds(90))
            {
                const string reason = "가까운 위치 전환 후 90초 동안 생활 스킬 이동/채집 상태나 재고 증가를 확인하지 못했습니다.";
                using var failed = Capture(ct);
                throw _ui.Failure(failed, $"{displayName} {reason}", _nearestTransitionFrame);
            }

            if (current >= targetTotal)
            {
                Log?.Invoke(
                    $"[대량 채집] 목표 재료 확보 · {displayName} 현재 {current} / 목표 {targetTotal} · " +
                    "100회 자연 종료를 기다리지 않고 안전 정지");

                // IsGathering can become false before the actual Stop control
                // disappears. Never skip stop inspection based on CLI flags.
                // Only a transmitted Space counts toward the bounded stop budget.
                // The first boundary check can legitimately defer input while CLI/UI disagree.
                bool initialStopSent = await TryStopWithVerifiedEvidenceAsync(ct);
                await ConfirmLifeSkillStoppedAsync(displayName, initialStopSent ? 1 : 0, ct);
                long final = await _data.ItemCountAsync(displayName, ct);
                if (final < targetTotal)
                    throw new InvalidOperationException(
                        $"{displayName} 목표 수량 도달 후 정지 검증 중 재고가 목표 아래로 감소했습니다: " +
                        $"{final}/{targetTotal}");

                _stage.Move(
                    ProductionStage.VerifyInventory,
                    $"{displayName} 목표 확보 후 채집 종료 · {final}/{targetTotal}");
                Log?.Invoke(
                    $"[대량 채집] 목표 수량 안전 종료 확인 · {displayName} {final}/{targetTotal} · " +
                    "호출한 가공 단계로 복귀");
                return true;
            }

            if (sawGain && !active)
            {
                stableIdle++;
                if ((sawActive && stableIdle >= 3) ||
                    (!sawActive &&
                     watch.Elapsed >= TimeSpan.FromSeconds(20) &&
                     watch.Elapsed - lastProgressElapsed >= TimeSpan.FromSeconds(12)))
                {
                    _stage.Move(ProductionStage.VerifyInventory, $"{displayName} 100회 자연 종료 · +{gain}");
                    return false;
                }
            }
            else
            {
                stableIdle = 0;
            }

            // Verified gains may continue beyond 30m; a 5m stall still stops.
            // A separate 6h hard ceiling never resets with progress.
            var limit = LifeSkillGatheringTimeoutPolicy.Evaluate(
                watch.Elapsed, lastProgressElapsed, sawGain);
            if (limit == LifeSkillGatheringTimeoutStatus.Stalled)
                throw new InvalidOperationException(
                    $"{displayName} 생활 스킬 채집 수량이 5분 이상 증가하지 않아 정지합니다. " +
                    $"현재 {current}, 이번 주기 +{gain}.");
            if (limit == LifeSkillGatheringTimeoutStatus.NoProgress)
                throw new InvalidOperationException(
                    $"{displayName} 생활 스킬 채집 시작 후 30분 동안 수량 증가를 확인하지 못했습니다. " +
                    $"수량 {before}→{current}.");
            if (limit == LifeSkillGatheringTimeoutStatus.HardLimit)
                throw new InvalidOperationException(
                    $"{displayName} 생활 스킬 채집이 6시간 최종 안전 한도를 넘었습니다. " +
                    $"수량 {before}→{current}.");

            await Task.Delay(1000, ct);
        }
    }

    private static bool IsOwnedLifeSkillActivity(GatheringActivity activity)
        => activity.IsAutoTraveling ||
           activity.IsGathering ||
           activity.IsFishing ||
           activity.MainButtonState == "Stop";

    private async Task<GatheringActivity> WaitForCombatEndAsync(
        GatheringActivity state,
        string phase,
        CancellationToken ct)
    {
        int polls = 0;
        while (GatheringSafetyPolicy.ShouldWaitForCombat(state))
        {
            polls++;
            if (polls == 1 || polls % 5 == 0)
                Log?.Invoke($"[대량 채집] 전투 중 · 입력 없이 종료 대기 · {phase}");
            await Task.Delay(1000, ct);
            state = await _data.ActivityAsync(ct);
            if (!GatheringSafetyPolicy.IsSafeField(state))
                throw new InvalidOperationException(
                    $"{phase} 전투 대기 중 사망·대화·던전 등 진행 불가 상태가 확인되었습니다.");
        }

        if (polls > 0)
            Log?.Invoke($"[대량 채집] 전투 종료 · 기존 채집 흐름 계속 · {phase}");
        return state;
    }

    private async Task ConfirmLifeSkillStoppedAsync(
        string displayName,
        int sentStopInputs,
        CancellationToken ct)
    {
        int stableStopped = 0;
        int stableVisibleStop = 0;
        var stopWatch = Stopwatch.StartNew();
        TimeSpan? lastSpaceAt = sentStopInputs > 0 ? stopWatch.Elapsed : null;
        for (int attempt = 1; attempt <= 18; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var activity = await _data.ActivityAsync(ct);
            if (!GatheringSafetyPolicy.IsSafeField(activity))
                throw new InvalidOperationException(
                    $"{displayName} 목표 수량 정지 확인 중 사망·대화·던전 등 진행 불가 상태가 감지되었습니다.");
            activity = await WaitForCombatEndAsync(activity, $"{displayName} 정지 확인", ct);

            // Two independent fresh captures make a missing Stop icon
            // meaningful, instead of trusting a momentary hidden overlay.
            bool stopVisible = await IsStopButtonVisibleAsync(ct);
            if (LifeSkillStopPolicy.IsStoppedAfterSpace(activity, stopVisible))
            {
                stableStopped++;
                stableVisibleStop = 0;
                Log?.Invoke(
                    $"[대량 채집] Space 후 종료 확인 {stableStopped}/2 · " +
                    $"Gathering={activity.IsGathering}, AutoTraveling={activity.IsAutoTraveling}, Fishing={activity.IsFishing}, " +
                    $"StopUI=없음, MainButton={activity.MainButtonState}(CLI 잔상 가능)");
                if (stableStopped >= 2)
                {
                    Log?.Invoke(
                        $"[대량 채집] 채집/이동 종료 CLI+화면 2회 확인 · {displayName} · " +
                        "MainButtonState 잔상은 종료 판정에서 제외 (Stop UI 부재 확인)");
                    return;
                }
            }
            else
            {
                stableStopped = 0;
                stableVisibleStop = stopVisible && activity.MainButtonState == "Stop"
                    ? stableVisibleStop + 1 : 0;

                // The boundary check may have sent ZERO inputs. Count actual
                // transmitted Space taps, not attempts to call StopAsync.
                // Never send more than TWO, and require a fresh CLI+Stop
                // confirmation and a cooldown before any additional tap.
                bool cooldownElapsed = !lastSpaceAt.HasValue ||
                    stopWatch.Elapsed - lastSpaceAt.Value >= TimeSpan.FromSeconds(3);
                if (attempt >= 6 &&
                    LifeSkillStopPolicy.CanAttemptBoundedStop(
                        sentStopInputs, stableVisibleStop, cooldownElapsed))
                {
                    Log?.Invoke(
                        $"[대량 채집] 정지 UI 지속 감지 · {displayName} · 실제 Space 전송 {sentStopInputs}/2 · 추가 입력 전 안전 재확인");
                    if (await TryStopWithVerifiedEvidenceAsync(ct))
                    {
                        sentStopInputs++;
                        lastSpaceAt = stopWatch.Elapsed;
                        stableVisibleStop = 0;
                        Log?.Invoke(
                            $"[대량 채집] 정지 Space 실제 전송 {sentStopInputs}/2 · {displayName} · 채집 종료 재검증");
                    }
                    // Refused inputs never consume the budget. Unknown state
                    // is still fail-closed: do not start another material.
                }
            }
            await Task.Delay(500, ct);
        }

        throw new InvalidOperationException(
            $"{displayName} 목표 수량 도달 후 실제 채집 종료가 확인되지 않았습니다. " +
            $"실제 Space 전송={sentStopInputs}/2. CLI와 Stop 화면을 모두 확인했으나 " +
            "정지되지 않아 다음 재료로 넘어가지 않습니다.");
    }

    private async Task StartInventoryHundredQuestAsync(string displayName, CancellationToken ct)
    {
        if (_stage.Current == ProductionStage.VerifyInventory)
            _stage.Move(ProductionStage.OpenHub, $"가방 보조 경로 반복 · {displayName}");
        else if (_stage.Current != ProductionStage.OpenHub)
            _stage.Move(ProductionStage.OpenHub, $"가방 보조 경로 · {displayName}");
        // Fallback only. I: inventory. Search always follows the shared rule:
        // magnifier -> input -> text -> Enter -> Apply -> exact result.
        _ui.TapFresh(0x17, ct);
        await Task.Delay(700, ct);

        await ClickExactAsync("아이템", new Rectangle(210, 810, 390, 175), ct,
            "가방 하단 아이템 탭을 확인하지 못했습니다.");
        await Task.Delay(350, ct);

        using (var frame = Capture(ct))
        {
            var tab = await FindUniqueAsync(frame, new Rectangle(210, 810, 390, 175), "아이템", ct)
                ?? throw Fail(frame, "아이템 탭 활성 상태를 확인하지 못했습니다.");
            var roi = Rectangle.Intersect(
                Rectangle.Inflate(tab.Bounds, 12, 12),
                new Rectangle(Point.Empty, frame.Size));
            int orange = 0;
            for (int y = roi.Top; y < roi.Bottom; y += 2)
            for (int x = roi.Left; x < roi.Right; x += 2)
            {
                var color = frame.GetPixel(x, y);
                if (color.R >= 170 && color.G >= 65 &&
                    color.G < color.R - 25 && color.B < color.G - 20)
                    orange++;
            }
            if (orange < 12)
                throw Fail(frame, "가방 아이템 탭의 주황색 활성 표시를 확인하지 못했습니다.");
        }

        _ = await _ui.ClickOffsetFromStableExactAsync(
            "전체",
            new Rectangle(25, 470, 300, 180),
            all => new Point(Math.Max(22, all.Bounds.Left - 45), all.Center.Y),
            ct,
            "가방 아이템 탭의 전체 필터/검색 아이콘 기준점을 확인하지 못했습니다.",
            dimText: true);
        await Task.Delay(400, ct);

        _stage.Move(ProductionStage.Search, displayName);
        await ProductionSearchFlow.SearchAndSelectAsync(
            _ui,
            "아이템 이름을 검색해 보세요",
            new Rectangle(80, 470, 650, 220),
            displayName,
            new Rectangle(45, 535, 710, 310),
            ct,
            "가방",
            text => Log?.Invoke(text));
        _stage.Move(ProductionStage.Detail, displayName);
        await Task.Delay(450, ct);

        long bagCount = await _inventory.InventoryOnlyCountAsync(displayName, ct);
        if (bagCount <= 0)
            throw new InvalidOperationException(
                $"{displayName} CLI 가방 수량이 0개로 바뀌어 상세 선택을 중단합니다.");

        using (var frame = Capture(ct))
        {
            var detailTitle = await FindUniqueAsync(
                frame, new Rectangle(70, 90, 660, 390), displayName, ct)
                ?? throw Fail(frame,
                    $"선택한 가방 상세 제목이 {displayName}과 일치하지 않습니다.");

            string countText = bagCount.ToString();
            int countLeft = Math.Clamp(
                detailTitle.Bounds.Right + 80, 20, Math.Max(20, frame.Width - 180));
            int countTop = Math.Clamp(
                detailTitle.Bounds.Top - 35, 20, Math.Max(20, frame.Height - 150));
            var countRoi = Rectangle.Intersect(
                new Rectangle(countLeft, countTop, frame.Width - countLeft - 20, 150),
                new Rectangle(Point.Empty, frame.Size));
            var count = await _ui.Ocr.FindCompactLabelAsync(frame, countRoi, countText, ct);
            if (!count.Found)
                throw Fail(frame,
                    $"가방 화면 수량과 CLI 수량({bagCount})을 함께 확인하지 못했습니다.");

            var method = await FindUniqueAsync(
                frame, new Rectangle(70, 250, 600, 300), "구하는 방법", ct)
                ?? throw Fail(frame, "가방 상세의 구하는 방법을 확인하지 못했습니다.");
            _ui.ClickFresh(method.Center, ct);
        }
        await Task.Delay(450, ct);

        _stage.Move(ProductionStage.Travel, $"{displayName} 보조 획득처");
        await ClickFirstLifeSkillMethodAsync(ct);
    }

    private async Task ClickFirstLifeSkillMethodAsync(CancellationToken ct)
    {
        using var frame = Capture(ct);
        var header = await FindUniqueAsync(
            frame, new Rectangle(45, 285, 500, 160), "구하는 방법", ct)
            ?? throw Fail(frame, "구하는 방법 목록을 확인하지 못했습니다.");

        var roi = Rectangle.Intersect(
            new Rectangle(55, header.Bounds.Bottom + 25, 690, 500),
            new Rectangle(Point.Empty, frame.Size));
        var lines = await _ui.Ocr.ReadLinesAsync(frame, roi, 3, ct);
        var blocked = new[]
        {
            "던전", "전리품", "임무", "레이드", "구하는방법", "선택하세요"
        };

        var candidate = lines
            .Where(x => x.Center.Y > roi.Top + 10)
            .Where(x => AcquisitionMethodPolicy.IsLifeSkill(x.ReadText))
            .Where(x =>
            {
                string normalized = (x.ReadText ?? "").Replace(" ", "");
                return blocked.All(word =>
                    !normalized.Contains(word, StringComparison.Ordinal));
            })
            .OrderBy(x => x.Center.Y)
            .ThenBy(x => x.Center.X)
            .FirstOrDefault();

        if (!candidate.Found)
            throw Fail(frame,
                "구하는 방법에서 생활 스킬 획득 항목을 찾지 못했습니다.");

        Log?.Invoke(
            "[대량 채집] 보조 경로 · 생활 스킬 획득처 선택 · " +
            (candidate.ReadText ?? "첫 항목"));
        _ui.ClickFresh(new Point(390, candidate.Center.Y), ct);
        await Task.Delay(700, ct);
    }

    private async Task WaitForNaturalStopAndInventoryAsync(
        string displayName,
        long before,
        long minimumGain,
        TimeSpan timeout,
        CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        long last = before;
        int stableIdle = 0;

        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var activity = await _data.ActivityAsync(ct);
            if (!GatheringSafetyPolicy.IsSafeField(activity))
                throw new InvalidOperationException(
                    "대량 채집 중 사망·대화·던전 등 진행 불가 상태가 확인되어 정지합니다.");
            activity = await WaitForCombatEndAsync(activity, $"{displayName} 보조 경로", ct);
            long current = await _data.ItemCountAsync(displayName, ct);
            long gain = current - before;

            if (current != last)
            {
                Log?.Invoke(
                    $"[대량 채집] {displayName} 수량 변화 · {before}→{current} · +{gain}");
                last = current;
            }

            bool active = activity.IsAutoTraveling || activity.IsGathering || activity.IsFishing ||
                          activity.MainButtonState == "Stop";
            if (gain >= minimumGain && !active)
            {
                stableIdle++;
                if (stableIdle >= 2)
                {
                    _stage.Move(ProductionStage.VerifyInventory, $"{displayName} 보조 경로 종료 · +{gain}");
                    return;
                }
            }
            else
            {
                stableIdle = 0;
            }

            await Task.Delay(1000, ct);
        }

        long final = await _data.ItemCountAsync(displayName, ct);
        throw new InvalidOperationException(
            $"{displayName} 100개 채집의 자연 종료를 확인하지 못했습니다. 수량 {before}→{final}, 최소 증가 {minimumGain}.");
    }

    private async Task ClickExactAsync(
        string text,
        Rectangle roi,
        CancellationToken ct,
        string failure,
        string? pasteText = null)
    {
        if (pasteText is null)
        {
            _ = await _ui.ClickStableExactAsync(
                text, roi, ct, failure, dimText: true);
        }
        else
        {
            _ = await _ui.ClickStableExactAndPasteAsync(
                text, roi, pasteText, ct, failure, dimText: true);
        }
    }

    private Task<DetectionResult?> FindUniqueAsync(
        Bitmap frame,
        Rectangle roi,
        string text,
        CancellationToken ct)
        => _ui.FindUniqueAsync(frame, roi, text, ct, dimText: true);

    // A two-frame probe is also used before the NEXT material starts: a
    // stale CLI MainButton=Stop must not block a genuinely idle field.
    public async Task<bool> IsStopButtonVisibleAsync(CancellationToken ct)
    {
        using var first = Capture(ct);
        bool firstVisible = GatheringVision.HasStopButton(first);
        await Task.Delay(200, ct);
        using var second = Capture(ct);
        return firstVisible || GatheringVision.HasStopButton(second);
    }

    public async Task StopAsync(CancellationToken ct)
    {
        _ = await TryStopWithVerifiedEvidenceAsync(ct);
    }

    // The caller may encounter a temporary CLI/UI mismatch at exactly the
    // target-count boundary. Never press Space without matching fresh evidence,
    // but keep observing: a later verified stop or idle field can resolve it.
    // Return true ONLY after a guarded Space input was actually sent.
    private async Task<bool> TryStopWithVerifiedEvidenceAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var state = await _data.ActivityAsync(ct);
        if (!GatheringSafetyPolicy.IsSafeField(state))
            throw new InvalidOperationException("정지 전 안전하지 않은 필드 상태입니다.");

        using var frame = Capture(ct);
        var initial = LifeSkillStopPolicy.DecideStopInput(
            GatheringVision.HasStopButton(frame), state.MainButtonState);
        if (initial == LifeSkillStopInputDecision.NoVisibleStop)
        {
            Log?.Invoke(
                $"[대량 채집] 정지 버튼 화면 미검출 · MainButton={state.MainButtonState}, " +
                $"Gathering={state.IsGathering}, AutoPlaying={state.IsAutoPlaying} · 종료 재확인");
            return false;
        }
        if (initial == LifeSkillStopInputDecision.AwaitCliStop)
        {
            Log?.Invoke(
                $"[대량 채집] Stop UI/CLI 일시 불일치 · MainButton={state.MainButtonState} · " +
                "Space 입력 보류, 채집 종료 확인 루프에서 재검증");
            return false;
        }

        // The control and CLI must agree again on a fresh frame immediately
        // before input; even a brief disagreement is not Space permission.
        await Task.Delay(200, ct);
        var fresh = await _data.ActivityAsync(ct);
        if (!GatheringSafetyPolicy.IsSafeField(fresh))
            throw new InvalidOperationException("정지 입력 직전 안전하지 않은 필드 상태입니다.");
        using var confirmFrame = Capture(ct);
        var confirmation = LifeSkillStopPolicy.DecideStopInput(
            GatheringVision.HasStopButton(confirmFrame), fresh.MainButtonState);
        if (confirmation == LifeSkillStopInputDecision.NoVisibleStop)
        {
            Log?.Invoke("[대량 채집] 정지 버튼이 재확인 중 사라져 Space 입력 생략 · 종료 확인 대기");
            return false;
        }
        if (confirmation == LifeSkillStopInputDecision.AwaitCliStop)
        {
            Log?.Invoke(
                $"[대량 채집] 정지 입력 직전 Stop UI/CLI 불일치 · MainButton={fresh.MainButtonState} · " +
                "Space 입력 보류, 종료 재검증");
            return false;
        }

        _ui.TapFresh(0x39, ct);
        Log?.Invoke("[대량 채집] 화면 Stop 버튼+CLI 2회 확인 후 Space 정지 입력 전송");
        return true;
    }

    private InvalidOperationException Fail(Bitmap frame, string message)
        => _ui.Failure(frame, message);

    public void Dispose()
    {
        _nearestTransitionFrame?.Dispose();
        _fallback.Dispose();
        _ui.Dispose();
    }
}
