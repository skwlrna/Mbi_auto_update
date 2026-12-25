using System.Text;
using System.Text.RegularExpressions;

namespace FishingAutomation;

// Only facility-menu navigation may throw this. Registration/receipt failures
// retain the existing uncertain-action fence and must never be replayed.
internal sealed class AlteringFacilityNavigationException : InvalidOperationException
{
    internal AlteringFacilityNavigationException(string message, Exception inner)
        : base(message, inner) { }
}

internal static class AlteringEtaEstimator
{
    internal static long? Estimate(
        int requiredWorks,
        int queuedWorks,
        int activeItemSlots,
        long? batchRemainingSeconds,
        long? estimatedWorkSeconds)
    {
        if (requiredWorks <= 0 || queuedWorks < 0 || queuedWorks > requiredWorks)
            return null;

        int futureWorks = Math.Max(0, requiredWorks - queuedWorks);
        long? cycle = estimatedWorkSeconds ?? batchRemainingSeconds;

        if (futureWorks == 0)
            return batchRemainingSeconds ?? 0;

        if (!cycle.HasValue || cycle.Value <= 0)
            return null;

        int slots = Math.Max(1, activeItemSlots);
        long futureCycles = (futureWorks + (long)slots - 1) / slots;
        long currentBatch = Math.Max(0, batchRemainingSeconds ?? 0);

        try
        {
            return checked(currentBatch + futureCycles * cycle.Value);
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}

internal sealed record AlteringPlan(string FacilityName, string DisplayName, int TargetQuantity,
    int ProducedPerWork, bool AllowPaidButton, int RecipeOrdinal = 1)
{
    internal string? VerifiedOcrAlias { get; init; }
    internal bool MayUseBaseOutputTitle { get; init; }
    internal int RecipeCount { get; init; } = 1;
    internal int RequiredWorks => checked((int)(((long)TargetQuantity + ProducedPerWork - 1) / ProducedPerWork));
    internal long ExpectedQuantity => (long)RequiredWorks * ProducedPerWork;
    internal long MaximumWings => 0;
    internal void Validate()
    {
        if (AllowPaidButton)
            throw new InvalidDataException("정령의 날개 사용은 허용되지 않습니다. 자동 가공은 항상 0개 사용 모드입니다.");
        if (!Facilities.Contains(FacilityName) || string.IsNullOrWhiteSpace(DisplayName) ||
            TargetQuantity is < 1 or > 1000000 || ProducedPerWork <= 0 || RecipeOrdinal < 1)
            throw new InvalidDataException("가공 설정이 올바르지 않습니다.");
    }
    internal static readonly string[] Facilities = { "금속 가공 시설", "목재 가공 시설", "가죽 가공 시설", "옷감 가공 시설", "약품 가공 시설", "식재료 가공 시설" };
    internal string ScreenTitle => FacilityName.Replace(" 시설", "");
    internal string OutputName => Regex.Replace(DisplayName, @"\([^()]*\)$", "").Trim();
}

internal static class AlteringText
{
    // Windows Korean OCR consistently reads the final 괴 glyph as 과 in the supplied
    // screenshots. Allow this specific alias only if it cannot name another CLI recipe.
    internal static string? UniqueOcrAlias(string wanted, IEnumerable<string> catalog)
    {
        if (!wanted.EndsWith("괴", StringComparison.Ordinal)) return null;
        string alias = wanted[..^1] + "과";
        return catalog.Any(x => Normalize(x) == Normalize(alias)) ? null : alias;
    }
    // Do not use FuzzyText.Normalize: it removes '+' and merges different recipes.
    internal static string Normalize(string text) => new string(Regex.Replace(text,
        @"</?color(?:=[^<>]*)?>", "", RegexOptions.CultureInvariant)
        .Normalize(NormalizationForm.FormKC).Where(c => !char.IsWhiteSpace(c)).ToArray());

    // A faint list card may be a candidate, never authority to spend currency.
    // The larger detail title is subsequently checked with exact matching twice.
    internal static bool IsCardCandidate(string candidate, string wanted)
    {
        string a = Normalize(candidate), b = Normalize(wanted);
        if (a == b) return true;
        if (a.Length != b.Length || b.Length < 3 ||
            new string(a.Where(c => !char.IsLetterOrDigit(c)).ToArray()) !=
            new string(b.Where(c => !char.IsLetterOrDigit(c)).ToArray())) return false;
        return a.Zip(b).Count(x => x.First != x.Second) == 1;
    }
}

internal interface IAlteringScreen : IDisposable
{
    Task QueueAsync(AlteringPlan plan, Action reserveFiveWings, CancellationToken ct);
    Task<bool> CollectAsync(AlteringPlan plan, CancellationToken ct);
    Task<bool> CollectAfterTravelAsync(AlteringPlan plan, CancellationToken ct);
}

internal enum AlteringFacilityEntryDirective
{
    Automatic,
    FreshMoveRequired,
    ReuseCoordinatorConfirmedOnsite
}

// A lower screen can report contradictory two-frame detail evidence, but only
// the facility manager may invalidate its location authority. Never re-travel
// from a managed queue callback based on OCR alone.
internal sealed class AlteringCoordinatorFacilityMismatchException : InvalidOperationException
{
    internal string FacilityName { get; }

    internal AlteringCoordinatorFacilityMismatchException(
        string facilityName,
        string message,
        Exception? inner = null) : base(message, inner)
        => FacilityName = facilityName;

    // The zero-wing wrapper may aggregate this error with an independent
    // currency-verification failure. Keep both failures intact while still
    // letting the manager revoke stale location authority.
    internal static bool IsForFacility(Exception error, string facilityName)
        => error is AlteringCoordinatorFacilityMismatchException direct
               && string.Equals(direct.FacilityName, facilityName, StringComparison.Ordinal)
           || error is AggregateException aggregate
               && aggregate.Flatten().InnerExceptions
                   .OfType<AlteringCoordinatorFacilityMismatchException>()
                   .Any(conflict => string.Equals(
                       conflict.FacilityName, facilityName, StringComparison.Ordinal));
}

// The coordinator's completed facility-entry directive remains authoritative
// throughout recipe selection. A move-button visual may appear even onsite.
// Automatic (single-altering) keeps the legacy visual veto unchanged.
internal static class AlteringFacilityEntryPolicy
{
    internal static bool ShouldVetoRecipeMoveButton(
        AlteringFacilityEntryDirective directive,
        bool moveButtonVisible)
        => directive == AlteringFacilityEntryDirective.Automatic &&
           moveButtonVisible;
}

// L1: lower-screen onsite is a local Automatic(single-altering) observation,
// not the facility manager's physical onsite authority. Manager-directed
// entry/receipt must never populate or consume this private cache.
internal static class AlteringScreenOnsiteCachePolicy
{
    internal static bool MayTrustForReceipt(
        AlteringFacilityEntryDirective directive,
        string? cachedFacility,
        string requestedFacility)
        => directive == AlteringFacilityEntryDirective.Automatic &&
           string.Equals(cachedFacility, requestedFacility, StringComparison.Ordinal);

    internal static string? AfterVerifiedFacilityEntry(
        AlteringFacilityEntryDirective directive,
        string facilityName)
        => directive == AlteringFacilityEntryDirective.Automatic ? facilityName : null;

    internal static string? AfterVerifiedReceiptReturn(
        bool managedReceipt,
        string facilityName)
        => managedReceipt ? null : facilityName;
}

internal interface IAlteringRegistrationProbe
{
    Func<CancellationToken, Task<bool>>? RegistrationObserved { set; }
}

internal interface IAlteringCoordinatorQueueScreen
{
    Task QueueAsync(
        AlteringPlan plan,
        AlteringFacilityEntryDirective directive,
        Action reserveFiveWings,
        CancellationToken ct);
}

// All multi-altering receipt movement is commanded by the same manager that
// owns the processing lane. The legacy IAlteringScreen API remains Automatic
// for single processing.
internal interface IAlteringCoordinatorReceiptScreen
{
    Task<bool> CollectAsync(
        AlteringPlan plan,
        AlteringFacilityEntryDirective directive,
        CancellationToken ct);
}

// Optional guarded-screen contract: the durable ambiguous-receipt marker is
// committed only after all read-only prompt checks, immediately before the
// first irreversible receive input. Unknown screen implementations fail closed
// through the legacy pre-action marker rather than assuming no input occurred.
internal interface IAlteringReceiptBoundaryScreen
{
    Task<bool> CollectAsyncAtBoundary(
        AlteringPlan plan,
        AlteringFacilityEntryDirective directive,
        Func<CancellationToken, Task> beforeReceiveInput,
        CancellationToken ct);
}

internal interface IDirectCliAlteringScreen
{
    Task CompleteAsync(string displayName, CancellationToken ct);
}

internal interface IAlteringRecoveryScreen
{
    Task RecoverStallAsync(AlteringPlan plan, int attempt, string reason, CancellationToken ct);
}

// Facility recovery can restore a safe UI, but it cannot independently grant
// physical onsite authority. The manager reconciles this observation with its
// previously confirmed onsite proof.
internal enum AlteringStallRecoveryObservation
{
    Unknown,
    SameFacilityUiRestoredWithoutTravel
}

internal static class AlteringStallRecoveryPolicy
{
    internal static bool CanRetainOnsite(
        bool wasPreviouslyConfirmedOnsite,
        AlteringStallRecoveryObservation observation)
        => wasPreviouslyConfirmedOnsite &&
           observation == AlteringStallRecoveryObservation.SameFacilityUiRestoredWithoutTravel;
}

internal interface IAlteringCoordinatorStallRecoveryScreen
{
    Task<AlteringStallRecoveryObservation> RecoverStallForCoordinatorAsync(
        AlteringPlan plan,
        int attempt,
        string reason,
        CancellationToken ct);
}

internal interface IAlteringFieldExitScreen
{
    Task ExitToFieldAsync(CancellationToken ct);
}

internal interface IAlteringData
{
    Task<IReadOnlyList<AlteringRecipe>> RecipesAsync(CancellationToken ct);
    Task<IReadOnlyList<AlteringWork>> WorksAsync(CancellationToken ct);
    Task<long> ItemCountAsync(string name, CancellationToken ct);
}

internal interface IAlteringSupplyResolver
{
    Task ResolveAsync(AlteringPlan parentPlan, AlteringRecipe blockedRecipe, int remainingWorks, CancellationToken ct);
}

internal static class LeatherRawMaterialPolicy
{
    // Only externally supplied raw hides are terminal. 가죽 and 가죽+ are
    // craftable intermediates: send their shortage through the existing
    // recursive crafting scheduler. Do not auto-gather/purchase hides or tannin.
    internal static bool IsExternalRaw(string itemName)
    {
        string normalized = itemName.Replace(" ", "", StringComparison.Ordinal);
        return normalized.Contains("생가죽", StringComparison.Ordinal) ||
               string.Equals(normalized, "타닌가루", StringComparison.Ordinal);
    }

    // Two read-only CLI sources are independently fallible. A recipe's Owned
    // and a fresh get_items Count must agree before a missing raw input can be
    // called confirmed. A mismatch is an isolated no-input HOLD, never a
    // durable completed/shortage classification or permission to click.
    internal static bool HasInventoryConflict(AlteringIngredient ingredient, long inventoryCount)
        => IsExternalRaw(ingredient.DisplayName) &&
           inventoryCount != ingredient.Owned;

    internal static bool IsConfirmedShortage(MaterialSupplyHold evidence)
        => IsExternalRaw(evidence.Item) &&
           evidence.Category == "external_leather_raw_missing" &&
           evidence.Required > 0 && evidence.Observed >= 0 &&
           evidence.Observed < evidence.Required;

    internal static bool CanDrainOnHold(MaterialSupplyHold evidence)
        => IsConfirmedShortage(evidence) ||
           IsExternalRaw(evidence.Item) &&
           evidence.Category == "leather_recipe_inventory_mismatch" &&
           evidence.Required > 0 && evidence.Observed >= 0;

    internal static bool EndsOnShortage(AlteringPlan plan, AlteringRecipe recipe)
        => plan.FacilityName == "가죽 가공 시설" &&
           recipe.MissingIngredients.Any(x =>
               IsExternalRaw(x.DisplayName) && x.Owned < x.Required);
}

// V3.2.40: an unavailable route is an evidence-limited HOLD, not a claim
// that the game item can never be acquired. No purchase, CLI write or click.
internal class MaterialSupplyHoldException : InvalidOperationException
{
    internal MaterialSupplyHold Evidence { get; }
    internal MaterialSupplyHoldException(MaterialSupplyHold evidence)
        : base("현재 허용된 자동 확보 경로 미확인 · " + evidence.Category)
        => Evidence = evidence;
}

// Emitted only with a verified empty lane and no intermediate lease (after
// guarded receipts, or at a read-only empty-main boundary). Never grants input.
internal sealed class DrainedMaterialSupplyHoldException(
    string facilityName, MaterialSupplyHold evidence) : MaterialSupplyHoldException(evidence)
{
    internal string FacilityName { get; } = facilityName;
}

internal enum AlteringRunResult
{
    Completed,
    BatchQueued,
    RawMaterialExhausted
}

internal sealed class AlteringAutomation
{
    private readonly IAlteringData _data;
    private readonly IAlteringScreen _screen;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly int _verificationAttempts;
    private readonly IAlteringSupplyResolver? _supplyResolver;
    private readonly IAlteringInternalConsumptionObserver? _internalConsumptionObserver;
    private readonly Action<AlteringPlan, IReadOnlyList<AlteringWork>>? _onConfirmedReceipt;
    private readonly AlteringSessionStore? _sessionStore;
    private readonly FacilityLaneState? _facilityState;
    private readonly Func<AlteringPlan, CancellationToken, Task>? _beforeReceipt;
    private readonly Func<AlteringPlan, CancellationToken, Task>? _afterReceipt;
    private AlteringSessionState? _session;
    private long? _estimatedWorkSeconds;
    private static readonly TimeSpan StallThreshold = TimeSpan.FromSeconds(60);
    private const int MaxStallRecoveries = 3;

    internal event Action<string>? Log;
    internal event Action<AlteringProgress>? Progress;
    internal int QueuedWorks { get; private set; }
    internal int ConfirmedRegistrationsThisRun { get; private set; }
    internal long ReservedWings { get; private set; }

    internal AlteringAutomation(IAlteringData data, IAlteringScreen screen,
        Func<TimeSpan, CancellationToken, Task>? delay = null, int verificationAttempts = 120,
        IAlteringSupplyResolver? supplyResolver = null,
        AlteringSessionStore? sessionStore = null,
        AlteringSessionState? session = null,
        IAlteringInternalConsumptionObserver? internalConsumptionObserver = null,
        Action<AlteringPlan, IReadOnlyList<AlteringWork>>? onConfirmedReceipt = null,
        FacilityLaneState? facilityState = null,
        Func<AlteringPlan, CancellationToken, Task>? beforeReceipt = null,
        Func<AlteringPlan, CancellationToken, Task>? afterReceipt = null)
    {
        if ((sessionStore is null) != (session is null))
            throw new ArgumentException("이어하기 저장소와 세션 상태는 함께 제공해야 합니다.");

        _data = data;
        _screen = screen;
        _delay = delay ?? Task.Delay;
        _verificationAttempts = verificationAttempts;
        _supplyResolver = supplyResolver;
        _internalConsumptionObserver = internalConsumptionObserver;
        _onConfirmedReceipt = onConfirmedReceipt;
        _sessionStore = sessionStore;
        _facilityState = facilityState;
        _session = session;
        _beforeReceipt = beforeReceipt;
        _afterReceipt = afterReceipt;
    }

    internal Task<AlteringRunResult> RunAsync(AlteringPlan plan, CancellationToken ct)
        => RunCoreAsync(plan, yieldAtBatchBoundary: false, batchRegistrationLimit: null, ct);

    internal Task<AlteringRunResult> RunBatchAsync(AlteringPlan plan, CancellationToken ct)
        => RunCoreAsync(plan, yieldAtBatchBoundary: true, batchRegistrationLimit: null, ct);

    internal Task<AlteringRunResult> RunBatchAsync(
        AlteringPlan plan,
        int maxRegistrations,
        CancellationToken ct)
    {
        if (maxRegistrations is < 1 or > 8)
            throw new ArgumentOutOfRangeException(
                nameof(maxRegistrations),
                "다중가공 한 번의 배치 등록 제한은 1~8칸이어야 합니다.");
        return RunCoreAsync(
            plan,
            yieldAtBatchBoundary: true,
            batchRegistrationLimit: maxRegistrations,
            ct);
    }

    private async Task<AlteringRunResult> RunCoreAsync(
        AlteringPlan plan,
        bool yieldAtBatchBoundary,
        int? batchRegistrationLimit,
        CancellationToken ct)
    {
        plan.Validate();
        ct.ThrowIfCancellationRequested();
        RefreshBatchSession();
        if (_session?.BatchId is not null)
        {
            if (!_session.MatchesPlan(plan))
                throw new InvalidOperationException("다중가공 배치 품목 불일치 · 신규 등록 없이 정지");
            if (_session.MultiState == MultiAlteringItemState.RecoveryRequired)
                throw new InvalidOperationException("다중가공 수령 확정 중 중단 · RecoveryRequired · 신규 등록 없이 정지");
            if (_session.MultiState == MultiAlteringItemState.Completed)
                return ReturnCompleted(plan);
            if (_session.MultiState == MultiAlteringItemState.RawMaterialExhausted)
                return ReturnRawMaterialExhausted(plan);
        }
        QueuedWorks = 0;
        ReservedWings = 0;
        bool rawMaterialExhausted = _session?.RawMaterialExhausted == true;

        var recipes = await _data.RecipesAsync(ct);
        var selected = recipes.Where(x => x.DisplayName == plan.DisplayName).ToArray();
        if (selected.Length < plan.RecipeOrdinal ||
            selected[plan.RecipeOrdinal - 1].ProducedPerWork != plan.ProducedPerWork)
            throw new InvalidOperationException("선택 품목의 조회 결과가 바뀌었습니다. 목록을 다시 불러오세요.");

        plan = plan with
        {
            RecipeCount = selected.Length,
            VerifiedOcrAlias = AlteringText.UniqueOcrAlias(plan.DisplayName, recipes.Select(x => x.DisplayName)),
            MayUseBaseOutputTitle = AlteringRecipeIdentityPolicy.MayUseBaseOutputTitle(
                plan.DisplayName, plan.OutputName, recipes.Select(x => x.DisplayName))
        };

        var works = await _data.WorksAsync(ct);
        long baseline;
        int initialExistingCount;

        if (_session is not null)
        {
            if (!_session.MatchesPlan(plan))
                throw new InvalidOperationException("저장된 자동 가공 작업과 현재 선택한 작업이 달라 이어서 실행하지 않습니다.");

            QueuedWorks = _session.QueuedWorks;
            baseline = _session.BaselineQuantity;
            initialExistingCount = _session.InitialExistingWorks;

            int currentKnownWorks = Matching(works, plan).Count();
            int maximumKnownWorks = checked(
                _session.InitialExistingWorks + _session.QueuedWorks + (_session.PendingRegistration ? 1 : 0));
            if (currentKnownWorks > maximumKnownWorks)
                throw new InvalidOperationException(
                    $"이어하기 대기열에 저장 기록보다 많은 동일 품목 작업이 있습니다: 저장 기준 최대 {maximumKnownWorks}건 / 현재 {currentKnownWorks}건. " +
                    "외부에서 추가 등록된 작업과 목표 작업을 구분할 수 없어 정지합니다.");

            long currentOutput = EffectiveOutputQuantity(
                await _data.ItemCountAsync(plan.OutputName, ct));
            // New F9 batches have a durable per-facility receipt journal. A
            // sale, manual craft or acquisition changes stock but must not
            // erase the number of works we definitively produced/received.
            // Older non-journal sessions keep their strict stock guards.
            if (!_session.ReceiptTrackingEnabled &&
                currentOutput < _session.LastObservedOutputQuantity)
                throw new InvalidOperationException(
                    $"이어하기 확인 중 {plan.OutputName} 보유량이 감소했습니다: 마지막 확인 {_session.LastObservedOutputQuantity:N0} / 현재 {currentOutput:N0}. " +
                    "구형 장부의 수령을 구별할 수 없어 중복 등록 방지를 위해 정지합니다.");

            // When this session started with no pre-existing same-item jobs, every
            // current matching job belongs to this session. Rebuild progress from
            // authoritative facts instead of trusting a stale queued-work counter:
            //   1) output gained since the session baseline, expressed as minimum
            //      work-equivalents, plus
            //   2) same-item jobs that are still present in the live queue.
            // This safely handles the user receiving completed jobs and cancelling
            // the remaining queued jobs before pressing F9 again.
            if (_session.ReceiptTrackingEnabled)
            {
                int expectedLive = checked(_session.InitialExistingWorks +
                    _session.QueuedWorks - _session.ConfirmedReceivedWorks);
                if (currentKnownWorks != expectedLive)
                    throw new InvalidOperationException(
                        $"{plan.DisplayName}: 수령 확정 기록과 게임 대기열 불일치 · " +
                        $"예상 {expectedLive}건 / 현재 {currentKnownWorks}건 · 안전 정지");
                // The receipt journal is authoritative for production progress.
                // The inventory balance is not a receipt counter (sales/uses
                // and independent acquisitions may occur between executions).
            }
            else if (initialExistingCount == 0)
            {
                long gainedSinceStart = Math.Max(0, currentOutput - baseline);
                int completedEquivalent = checked((int)Math.Min(
                    plan.RequiredWorks,
                    gainedSinceStart / plan.ProducedPerWork));
                int reconciledQueued = Math.Min(
                    plan.RequiredWorks,
                    checked(completedEquivalent + currentKnownWorks));

                int savedQueued = QueuedWorks;
                bool hadPending = _session.PendingRegistration;
                QueuedWorks = reconciledQueued;

                if (savedQueued != QueuedWorks || hadPending)
                {
                    int cancelledEquivalent = Math.Max(0, savedQueued - QueuedWorks);
                    Log?.Invoke(
                        $"[자동 가공] 이어하기 실상태 재산정 · 저장 등록 {savedQueued}/{plan.RequiredWorks} → " +
                        $"실제 진행 {QueuedWorks}/{plan.RequiredWorks} · 세션 완성품 증가 +{gainedSinceStart:N0}개 " +
                        $"({completedEquivalent}작업 상당) · 현재 대기 {currentKnownWorks}건" +
                        (cancelledEquivalent > 0
                            ? $" · 취소/소멸 {cancelledEquivalent}작업 상당 제외"
                            : ""));
                }

                SaveSession(_session with
                {
                    QueuedWorks = QueuedWorks,
                    PendingRegistration = false,
                    PendingBeforeMatchingCount = 0,
                    LastObservedOutputQuantity = currentOutput,
                    Stage = "가공 이어하기 · 실상태 재산정"
                });
            }
            else if (_session.PendingRegistration)
            {
                int current = currentKnownWorks;
                int before = _session.PendingBeforeMatchingCount;
                long outputGain = currentOutput - _session.LastObservedOutputQuantity;
                if (current == before + 1)
                {
                    QueuedWorks++;
                    Log?.Invoke($"[자동 가공] 이어하기 등록 복구 · 중단 직전 1작업이 실제 등록된 것으로 확인 · 전체 {QueuedWorks}/{plan.RequiredWorks}");
                }
                else if (current == before && outputGain == 0)
                {
                    Log?.Invoke("[자동 가공] 이어하기 등록 복구 · 중단 직전 작업은 등록되지 않은 것으로 확인 · 재클릭 없이 정상 진행");
                }
                else if (current < before)
                {
                    int disappearedWithoutPending = before - current;
                    long minimumWithoutPending = checked((long)disappearedWithoutPending * plan.ProducedPerWork);
                    long minimumWithPending = checked((long)(disappearedWithoutPending + 1) * plan.ProducedPerWork);

                    if (outputGain >= minimumWithoutPending && outputGain < minimumWithPending)
                    {
                        Log?.Invoke(
                            $"[자동 가공] 이어하기 등록 복구 · 저장 후 기존 작업 {disappearedWithoutPending}건이 수령되어 대기열이 감소했지만 " +
                            $"완성품 증가 +{outputGain:N0}개로 중단 직전 새 작업은 등록되지 않은 것으로 확정 · 재클릭 없이 정상 진행");
                    }
                    else
                    {
                        throw new InvalidOperationException(
                            $"이어하기 등록 상태를 안전하게 확정할 수 없습니다. 저장 전 {before}건 / 현재 {current}건 / " +
                            $"완성품 증가 +{outputGain:N0}개. 기존 작업이 섞인 세션이라 자동 재산정하지 않고 정지합니다.");
                    }
                }
                else
                {
                    throw new InvalidOperationException(
                        $"이어하기 등록 상태를 안전하게 확정할 수 없습니다. 저장 전 {before}건 / 현재 {current}건 / " +
                        $"완성품 증가 +{outputGain:N0}개. 기존 작업이 섞인 세션이라 자동 재산정하지 않고 정지합니다.");
                }

                SaveSession(_session with
                {
                    QueuedWorks = QueuedWorks,
                    PendingRegistration = false,
                    PendingBeforeMatchingCount = 0,
                    LastObservedOutputQuantity = currentOutput,
                    Stage = "가공 이어하기"
                });
            }

            if (QueuedWorks > plan.RequiredWorks)
                throw new InvalidOperationException("저장된 등록 횟수가 현재 목표 작업 수를 초과해 이어서 실행하지 않습니다.");

            string runLabel = _session.BatchId is null ? "이어하기" : "이번 F9 새 목표";
            Log?.Invoke(
                $"[자동 가공] {runLabel} · 등록 {QueuedWorks}/{plan.RequiredWorks} · 기준 보유 {baseline:N0}개 · 기존 슬롯 {initialExistingCount}건 · 저장 단계={_session.Stage}");
        }
        else
        {
            initialExistingCount = Matching(works, plan).Count();
            baseline = await _data.ItemCountAsync(plan.OutputName, ct);
        }

        if (initialExistingCount > 0)
            Log?.Invoke($"[자동 가공] 기존 {plan.DisplayName} 작업 {initialExistingCount}건 유지 · 완료되는 즉시 수령하고 빈 슬롯에 새 목표 작업을 채웁니다.");

        Log?.Invoke($"[자동 가공] {plan.ScreenTitle} · {plan.DisplayName} 목표 {plan.TargetQuantity}개 · {plan.RequiredWorks}회 / 최소 {plan.ExpectedQuantity}개 · 정령의 날개 0개 고정");
        SaveStage("가공 진행");

        string? lastProgressSignature = null;
        DateTime lastProgressAt = DateTime.UtcNow;
        int stallRecoveries = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            works = await _data.WorksAsync(ct);

            // An explicit F9 first fills free slots next to untouched game
            // jobs, including jobs already completed before F9. Do not issue
            // early receive-all simply because the old slots are complete.
            // Subsequent ordinary full-lane receipt keeps the existing guard.
            var initialLane = _facilityState?.Snapshot(plan.FacilityName);
            // 2026-10-18 V3.2.25 live failure: a leather recipe with six
            // pre-F9 completed works and a durable raw-material-exhausted
            // checkpoint could never fill the eighth slot. Continuing the
            // initial-vacancy exemption skipped collection indefinitely and
            // eventually tripped the lane watchdog. An exhausted recipe must
            // NOT register any further jobs, but may collect a proven
            // all-completed facility through the normal guarded receipt path.
            bool fillingInitialVacancies = yieldAtBatchBoundary &&
                !rawMaterialExhausted && _session?.RawMaterialExhausted != true &&
                initialLane is not null &&
                initialLane.InitialObservedWorks > 0 &&
                initialLane.MainRegisteredWorks <
                    Math.Max(0, 8 - initialLane.InitialObservedWorks) &&
                works.Count(x => x.FacilityName == plan.FacilityName) < 8 &&
                QueuedWorks < plan.RequiredWorks;
            if (!fillingInitialVacancies &&
                works.Any(x => x.FacilityName == plan.FacilityName && x.IsCompleted))
                SaveStage("완료품 수령");
            if (!fillingInitialVacancies &&
                await CollectIfReadyAsync(plan, works, ct, deferPartialManaged: true))
            {
                _facilityState?.ConfirmOnsite(
                    plan.FacilityName,
                    "완료품 수령 후 같은 시설창 복귀 확인");
                works = await _data.WorksAsync(ct);
                // A nested dependency can start before RunBatchAsync returns.
                // Reconcile the proven receipt immediately, rather than leaving
                // the parent lane's shrinking queue for a child to misclassify
                // as an external/manual cancellation.
                _onConfirmedReceipt?.Invoke(plan, works);
                SaveStage("가공 진행");
            }

            if (_session?.BatchId is not null && _session.MultiState == MultiAlteringItemState.Completed)
                return ReturnCompleted(plan);

            // Once raw leather is exhausted, never register another work or try
            // gathering. Leave queued works untouched until the ordinary
            // whole-facility completion/receipt path has drained the lane.
            if (rawMaterialExhausted || _session?.RawMaterialExhausted == true)
            {
                if (works.Any(x => x.FacilityName == plan.FacilityName))
                {
                    if (yieldAtBatchBoundary)
                        return AlteringRunResult.BatchQueued;
                    await _delay(TimeSpan.FromSeconds(5), ct);
                    continue;
                }

                await ReportProgressAsync(works, plan, baseline, initialExistingCount,
                    "가죽 원재료 부족 · 목표 미달 종료", ct);
                if (_session is not null)
                {
                    SaveSession(_session with
                    {
                        RawMaterialExhausted = true,
                        MultiState = MultiAlteringItemState.RawMaterialExhausted,
                        CompletedAt = DateTimeOffset.UtcNow,
                        Stage = "가죽 원재료 부족 · 목표 미달 종료"
                    });
                    if (_session.BatchId is null)
                        _sessionStore?.Delete();
                }
                Log?.Invoke($"[자동 가공] 가죽 원재료 부족 · {plan.DisplayName} 신규 등록 중단 · " +
                            $"등록 {QueuedWorks}/{plan.RequiredWorks} · 목표 미달 정상 종료 · 다른 품목 계속");
                return AlteringRunResult.RawMaterialExhausted;
            }

            string progressSignature = ProgressSignature(works, plan, QueuedWorks);
            if (!string.Equals(progressSignature, lastProgressSignature, StringComparison.Ordinal))
            {
                lastProgressSignature = progressSignature;
                lastProgressAt = DateTime.UtcNow;
                stallRecoveries = 0;
            }
            else if (DateTime.UtcNow - lastProgressAt >= StallThreshold)
            {
                if (stallRecoveries >= MaxStallRecoveries)
                    throw new InvalidOperationException(
                        $"가공 진행 정체가 {MaxStallRecoveries}회 복구 후에도 계속되었습니다. 마지막 진단 화면을 저장한 상태로 정지합니다.");

                stallRecoveries++;
                string reason = $"대기열/남은시간 변화 없음 {StallThreshold.TotalSeconds:0}초 · 등록 {QueuedWorks}/{plan.RequiredWorks}";
                Log?.Invoke($"[자동 가공] 정체 감지 {stallRecoveries}/{MaxStallRecoveries} · {reason}");
                SaveStage($"정체 복구 {stallRecoveries}/{MaxStallRecoveries}");

                await RecoverStallUnderManagerAsync(
                    plan, stallRecoveries, reason, ct);
                lastProgressAt = DateTime.UtcNow;
            }

            await ReportProgressAsync(works, plan, baseline, initialExistingCount, "재료 정상", ct);

            var outstanding = Matching(works, plan).ToArray();
            if (QueuedWorks == plan.RequiredWorks && outstanding.Length == 0)
            {
                if (_session is { ReceiptTrackingEnabled: true } receipt &&
                    receipt.ConfirmedReceivedWorks !=
                        receipt.InitialExistingWorks + QueuedWorks)
                    throw new InvalidOperationException(
                        $"{plan.DisplayName}: 대기열이 비었지만 수령 확정 기록이 부족합니다 · 자동 완료 차단");
                bool journaled = _session is { ReceiptTrackingEnabled: true };
                long grossGained = journaled ? 0 : EffectiveOutputQuantity(
                    await _data.ItemCountAsync(plan.OutputName, ct)) - baseline;
                long oldMinimum = checked((long)initialExistingCount * plan.ProducedPerWork);
                long targetGained = journaled
                    ? checked((long)Math.Max(0,
                        _session!.ConfirmedReceivedWorks - _session.InitialExistingWorks) *
                        plan.ProducedPerWork)
                    : Math.Max(0, grossGained - oldMinimum);
                if (targetGained < plan.ExpectedQuantity)
                    throw new InvalidOperationException(
                        journaled
                            ? $"{plan.DisplayName}: 대기열은 비었지만 F9 수령 장부 실적 {targetGained}/{plan.ExpectedQuantity} 부족 · 중복 등록 없이 정지"
                            : $"작업은 종료됐지만 새 목표 수령 수량 확인이 부족합니다: +{targetGained} / 최소 {plan.ExpectedQuantity}. " +
                              $"총 인벤토리 변화 +{grossGained}, 기존 작업 최소 생산량 {oldMinimum} 제외. 중복 시작 없이 정지합니다.");

                Log?.Invoke(
                    journaled
                        ? $"[자동 가공] 완료 · {plan.DisplayName} 확정 수령 장부 {targetGained}개 · 등록 {QueuedWorks}회 · 실제 보유량과 독립"
                        : $"[자동 가공] 완료 · {plan.DisplayName} 새 목표 +{targetGained}개 · 등록 {QueuedWorks}회 · 기존 작업 최소 {oldMinimum}개 제외 · 버튼 비용 예약 {ReservedWings}개");
                if (_session?.BatchId is not null)
                    SaveSession(_session with
                    {
                        MultiState = MultiAlteringItemState.Completed,
                        CompletedAt = DateTimeOffset.UtcNow,
                        Stage = "완료",
                        LastObservedOutputQuantity = journaled
                            ? _session.LastObservedOutputQuantity
                            : checked(grossGained + baseline)
                    });
                else
                    _sessionStore?.Delete(); // single/dependency lifetime remains unchanged
                Progress?.Invoke(new(
                    plan.TargetQuantity, plan.TargetQuantity, QueuedWorks, plan.RequiredWorks,
                    0, null, "완료"));
                return AlteringRunResult.Completed;
            }

            int facilityCount = works.Count(x => x.FacilityName == plan.FacilityName);
            int freeSlots = Math.Max(0, 8 - facilityCount);
            if (QueuedWorks < plan.RequiredWorks && freeSlots > 0)
            {
                int batchGoal = Math.Min(freeSlots, plan.RequiredWorks - QueuedWorks);
                if (yieldAtBatchBoundary && batchRegistrationLimit.HasValue)
                    batchGoal = Math.Min(batchGoal, batchRegistrationLimit.Value);
                int queuedThisBatch = 0;
                Log?.Invoke($"[자동 가공] 일괄 등록 시작 · 빈 슬롯 {freeSlots}칸 · 이번 묶음 {batchGoal}작업 / 최대 {batchGoal * plan.ProducedPerWork}개");

                while (queuedThisBatch < batchGoal && QueuedWorks < plan.RequiredWorks)
                {
                    ct.ThrowIfCancellationRequested();

                    recipes = await _data.RecipesAsync(ct);
                    selected = recipes.Where(x => x.DisplayName == plan.DisplayName).ToArray();
                    if (selected.Length != plan.RecipeCount ||
                        selected.ElementAtOrDefault(plan.RecipeOrdinal - 1)?.ProducedPerWork != plan.ProducedPerWork)
                        throw new InvalidOperationException("가공 제법 또는 생산 수량이 바뀌어 정지합니다.");

                    plan = plan with
                    {
                        VerifiedOcrAlias = AlteringText.UniqueOcrAlias(
                            plan.DisplayName, recipes.Select(x => x.DisplayName))
                    };

                    // 2026-11-18 tannin incident: live inventory can be
                    // sufficient while a prior recipe Owned snapshot is stale.
                    // Probe ONE more fresh recipe before committing to a HOLD;
                    // do not override an unchanged Alterable=false.
                    if (plan.FacilityName == "가죽 가공 시설" &&
                        selected.Length >= plan.RecipeOrdinal &&
                        !selected[plan.RecipeOrdinal - 1].Alterable)
                    {
                        var blocked = selected[plan.RecipeOrdinal - 1];
                        bool hasSufficientRawConflict = false;
                        foreach (var raw in blocked.MissingIngredients.Where(x =>
                            LeatherRawMaterialPolicy.IsExternalRaw(x.DisplayName)))
                        {
                            long live = await _data.ItemCountAsync(raw.DisplayName, ct);
                            if (live < 0)
                                throw new InvalidDataException("가죽 원재료 음수 재고는 신뢰하지 않습니다.");
                            if (live >= raw.Required &&
                                LeatherRawMaterialPolicy.HasInventoryConflict(raw, live))
                            {
                                hasSufficientRawConflict = true;
                                Log?.Invoke($"[자동 가공][재고 충분 재검증] {plan.DisplayName} · " +
                                    $"{raw.DisplayName} 제법 Owned={raw.Owned}/{raw.Required} · " +
                                    $"get_items={live} · 새 제법 요청");
                            }
                        }
                        if (hasSufficientRawConflict)
                        {
                            var recheckedRecipes = await _data.RecipesAsync(ct);
                            var rechecked = recheckedRecipes.Where(x =>
                                string.Equals(x.DisplayName, plan.DisplayName,
                                    StringComparison.Ordinal)).ToArray();
                            if (rechecked.Length != plan.RecipeCount ||
                                rechecked.ElementAtOrDefault(plan.RecipeOrdinal - 1)?.ProducedPerWork !=
                                    plan.ProducedPerWork ||
                                AlteringFacilityResolver.Resolve(
                                    rechecked[plan.RecipeOrdinal - 1]) != plan.FacilityName)
                                throw new InvalidOperationException(
                                    "가죽 제법 재확인 중 제법 동일성이 불확실합니다 · 신규 입력 금지");
                            if (rechecked[plan.RecipeOrdinal - 1].Alterable)
                            {
                                recipes = recheckedRecipes;
                                selected = rechecked;
                                Log?.Invoke("[자동 가공] 가죽 재고 불일치 해소 · " +
                                    "최신 제법 Alterable=true · 기존 등록 전 화면/작업 재확인");
                            }
                            else
                            {
                                Log?.Invoke($"[자동 가공][제법 보류 유지] {plan.DisplayName} · " +
                                    $"최신 Alterable=false · Reason=" +
                                    $"{rechecked[plan.RecipeOrdinal - 1].Reason ?? "unknown"} · " +
                                    "실재고 충분만으로 제작 등록하지 않음");
                            }
                        }
                    }

                    if (selected.Length < plan.RecipeOrdinal ||
                        !selected[plan.RecipeOrdinal - 1].Alterable)
                    {
                        var recipe = selected.ElementAtOrDefault(plan.RecipeOrdinal - 1);
                        // Recipe MissingIngredients is a snapshot, not proof of
                        // completely empty inventory. Reconcile its Owned with
                        // fresh get_items BEFORE persisting a terminal shortage.
                        if (recipe is not null && plan.FacilityName == "가죽 가공 시설")
                        {
                            foreach (var raw in recipe.MissingIngredients.Where(x =>
                                LeatherRawMaterialPolicy.IsExternalRaw(x.DisplayName)))
                            {
                                long live = await _data.ItemCountAsync(raw.DisplayName, ct);
                                if (live < 0)
                                    throw new InvalidDataException("가죽 원재료 음수 재고는 신뢰하지 않습니다.");
                                if (LeatherRawMaterialPolicy.HasInventoryConflict(raw, live) ||
                                    live >= raw.Required)
                                {
                                    Log?.Invoke($"[자동 가공][재료 수량 불일치] {plan.DisplayName} · " +
                                        $"{raw.DisplayName} · 제법 Owned={raw.Owned}/{raw.Required} · " +
                                        $"get_items={live} · 원재료 소진 확정 금지 · 신규 입력 보류");
                                    if (await YieldManagedMaterialMismatchAsync(
                                        plan, yieldAtBatchBoundary, ct))
                                        return AlteringRunResult.BatchQueued;
                                    throw await IsolateEmptyMaterialHoldAsync(plan,
                                        new MaterialSupplyHoldException(new(
                                        raw.DisplayName, raw.Required, live,
                                        "leather_recipe_inventory_mismatch")), ct);
                                }
                            }
                        }
                        if (recipe is not null && LeatherRawMaterialPolicy.EndsOnShortage(plan, recipe))
                        {
                            rawMaterialExhausted = true;
                            string shortages = string.Join(", ", recipe.MissingIngredients.Where(x =>
                                LeatherRawMaterialPolicy.IsExternalRaw(x.DisplayName)).Select(x =>
                                $"{x.DisplayName} {x.Owned}/{x.Required} (다음 1회분 부족)"));
                            if (_session is not null)
                                SaveSession(_session with
                                {
                                    RawMaterialExhausted = true,
                                    Stage = "가죽 원재료 부족 · 신규 등록 중단"
                                });
                            Log?.Invoke($"[자동 가공] 가죽 원재료 부족 · {plan.DisplayName} · {shortages} · " +
                                        "생가죽 계열/타닌 가루 자동 확보 없이 해당 품목만 중단 · 기존 작업은 유지");
                            break; // Exit the inner registration loop, then handle queued work above.
                        }
                        if (recipe is not null &&
                            recipe.MissingIngredients.Count > 0 &&
                            _supplyResolver is not null)
                        {
                            int remainingWorks = plan.RequiredWorks - QueuedWorks;
                            string missingText = string.Join(", ",
                                recipe.MissingIngredients.Select(x =>
                                    $"{x.DisplayName} {x.Owned}/{x.Required}"));

                            SaveStage("재료 해결 · " + string.Join(", ", recipe.MissingIngredients.Select(x => x.DisplayName)));
                            await ReportProgressAsync(works, plan, baseline, initialExistingCount, "재료 확보 중", ct);
                            Log?.Invoke(
                                $"[자동 가공] 재료 부족 감지 · Reason={recipe.Reason ?? "unknown"} · {missingText} · 남은 등록 {remainingWorks}회 · 하위 재료 해결 시작");

                            // M1: Checking or producing missing materials does not,
                            // by itself, mean that the character left this facility.
                            // The shared manager keeps onsite authority until the
                            // H5 field-exit notification or a genuinely different
                            // facility's verified queue/receipt changes its state.
                            Log?.Invoke(
                                $"[자동 가공] 재료 해결 진입 · {plan.DisplayName} · " +
                                "실제 필드/타 시설 이탈 전 현장확정 유지 · 중간관리자 판단 유지");
                            try
                            {
                                // For leather, opportunistically fill up to eight
                                // intermediate tickets per facility batch. The
                                // resolver still preflights one parent ticket,
                                // and its child scheduler may stop early at a
                                // verified raw-hide/tannin boundary. Never
                                // demand the full 67-ticket target up front.
                                int supplyWorks = plan.FacilityName == "가죽 가공 시설"
                                    ? Math.Min(8, remainingWorks) : remainingWorks;
                                if (plan.FacilityName == "가죽 가공 시설")
                                    Log?.Invoke(
                                        $"[자동 가공] 가죽 중간재료 묶음 보충 · 최대 {supplyWorks}회분 · " +
                                        "원재료 1회분 안전 확인 후 최대 8칸 등록·묶음 수령");
                                await _supplyResolver.ResolveAsync(plan, recipe, supplyWorks, ct);
                            }
                            catch (MaterialSupplyHoldException hold)
                                when (plan.FacilityName == "가죽 가공 시설" &&
                                      LeatherRawMaterialPolicy.IsConfirmedShortage(hold.Evidence))
                            {
                                rawMaterialExhausted = true;
                                if (_session is not null)
                                    SaveSession(_session with
                                    {
                                        RawMaterialExhausted = true,
                                        Stage = "외부 가죽 원재료 부족 · 신규 등록 중단"
                                    });
                                Log?.Invoke($"[자동 가공] 외부 가죽 원재료 부족 · " +
                                            $"{hold.Evidence.Item} {hold.Evidence.Observed}/{hold.Evidence.Required} · " +
                                            "생가죽 계열/타닌 가루 자동 확보 없이 해당 품목만 종료");
                                break;
                            }
                            catch (MaterialSupplyHoldException hold)
                                when (plan.FacilityName == "가죽 가공 시설" &&
                                      hold.Evidence.Category == "leather_recipe_inventory_mismatch")
                            {
                                // No terminal raw-exhausted checkpoint for
                                // conflicting CLI counts. Active child leases
                                // must unwind through their dependency owner.
                                if (await YieldManagedMaterialMismatchAsync(
                                    plan, yieldAtBatchBoundary, ct))
                                    return AlteringRunResult.BatchQueued;
                                throw await IsolateEmptyMaterialHoldAsync(plan, hold, ct);
                            }
                            catch (MaterialSupplyHoldException hold)
                                when (hold.Evidence.Category == "missing_empty_bottle" &&
                                      hold.Evidence.Item == "빈 병" &&
                                      hold.Evidence.Observed == 0)
                            {
                                // The UI recovery already proved ESC->world and
                                // no gathering remains active. Nonetheless, a
                                // coordinator lane may be held only AFTER any
                                // existing main jobs finish and are safely
                                // received, with ZERO remaining facility jobs.
                                // Do not turn this into an uncertain registration
                                // or a fabricated terminal recipe success.
                                Log?.Invoke($"[자동 가공][빈 병 부족] {plan.DisplayName} · " +
                                    "일반 필드 복귀 확인 · 기존 등록 작업 정산 후 해당 시설만 보류");
                                throw await IsolateEmptyMaterialHoldAsync(plan, hold, ct);
                            }

                            recipes = await _data.RecipesAsync(ct);
                            selected = recipes.Where(x => x.DisplayName == plan.DisplayName).ToArray();
                            var refreshed = selected.ElementAtOrDefault(plan.RecipeOrdinal - 1);
                            if (refreshed is not null && refreshed.Alterable)
                            {
                                SaveStage("가공 재개");
                                Log?.Invoke($"[자동 가공] 재료 재확인 완료 · {plan.DisplayName} 가공을 이어갑니다.");
                                continue;
                            }
                        }

                        string reason = recipe?.Reason ?? "not_found";
                        string missing = string.Join(", ",
                            recipe?.MissingIngredients.Select(x =>
                                $"{x.DisplayName} {x.Owned}/{x.Required}") ??
                            Array.Empty<string>());
                        throw new InvalidOperationException(
                            $"가공 불가: {reason} {missing}. 등록된 작업은 게임에 남습니다.");
                    }

                    works = await _data.WorksAsync(ct);
                    int currentFacilityCount = works.Count(x => x.FacilityName == plan.FacilityName);
                    if (currentFacilityCount >= 8)
                        break;

                    int previous = Matching(works, plan).Count();
                    SavePendingRegistration(previous);

                    AlteringInternalConsumptionSnapshot? consumptionBefore = null;
                    if (_internalConsumptionObserver is not null)
                    {
                        consumptionBefore = await _internalConsumptionObserver
                            .CaptureBeforeRegistrationAsync(plan, ct);
                        if (consumptionBefore.TransactionId is not null && _session?.BatchId is not null)
                            SaveSession(_session with {
                                PendingConsumptionTransactionId = consumptionBefore.TransactionId
                            });
                    }

                    bool reserved = false;
                    Action reserveCallback = () =>
                    {
                        ct.ThrowIfCancellationRequested();
                        if (reserved || !plan.AllowPaidButton ||
                            ReservedWings + 5 > plan.MaximumWings)
                            throw new InvalidOperationException(
                                "정령의 날개 사용 시도가 0개 사용 원칙에 의해 차단되었습니다.");
                        reserved = true;
                        ReservedWings += 5;
                    };

                    // This hint only shortens the optional prompt watch. The normal
                    // post-guard verification below remains the registration authority.
                    var probe = _screen as IAlteringRegistrationProbe;
                    if (probe is not null)
                        probe.RegistrationObserved = async token =>
                        {
                            IReadOnlyList<AlteringWork> observed;
                            try { observed = await _data.WorksAsync(token); }
                            catch (InvalidDataException) { return false; }
                            catch (TimeoutException) { return false; }
                            return observed.Count(w => w.FacilityName == plan.FacilityName) == currentFacilityCount + 1 &&
                                Matching(observed, plan).Count() == previous + 1;
                        };
                    try
                    {
                        if (_facilityState is not null)
                        {
                            if (_screen is not IAlteringCoordinatorQueueScreen coordinatorScreen)
                                throw new InvalidOperationException(
                                    "다중가공 중간관리자 시설 지시를 현재 가공 화면이 지원하지 않습니다.");

                            AlteringFacilityEntryDirective directive =
                                _facilityState.QueueDirectiveFor(plan.FacilityName);
                            Log?.Invoke(
                                $"[자동 가공] 중간관리자 시설 지시 · {plan.ScreenTitle} · {directive}");
                            try
                            {
                                await coordinatorScreen.QueueAsync(
                                    plan,
                                    directive,
                                    reserveCallback,
                                    ct);
                            }
                            catch (Exception conflict) when (
                                AlteringCoordinatorFacilityMismatchException.IsForFacility(
                                    conflict, plan.FacilityName))
                            {
                                _facilityState.InvalidateOnsite(
                                    $"상세 OCR/현장확정 충돌 · {plan.DisplayName} · " +
                                    $"기존 지시={directive} · 하위 임의 재이동 금지");
                                Log?.Invoke(
                                    $"[자동 가공] 중간관리자 현장 판단 충돌 수신 · " +
                                    $"{plan.ScreenTitle} · {conflict.Message} · 추가 입력 없이 정지");
                                throw;
                            }
                        }
                        else
                        {
                            await _screen.QueueAsync(plan, reserveCallback, ct);
                        }
                    }
                    finally
                    {
                        if (probe is not null) probe.RegistrationObserved = null;
                    }

                    await VerifyRegistrationAsync(async token =>
                    {
                        works = await _data.WorksAsync(token);
                        int count = Matching(works, plan).Count();
                        if (count > previous + 1)
                            throw new InvalidOperationException(
                                "동시에 다른 가공 작업이 등록되어 수량을 확정할 수 없습니다.");
                        return count == previous + 1;
                    }, "작업 등록을 확인하지 못했습니다. 재화 중복 사용을 막기 위해 재클릭하지 않고 정지합니다.",
                    ct);

                    if (_internalConsumptionObserver is not null && consumptionBefore is not null)
                        await _internalConsumptionObserver.CommitAfterRegistrationAsync(
                            plan, consumptionBefore, ct);

                    _facilityState?.ConfirmOnsite(
                        plan.FacilityName,
                        "작업 등록 CLI 증가 확인");

                    QueuedWorks++;
                    ConfirmedRegistrationsThisRun++;
                    queuedThisBatch++;
                    SaveConfirmedRegistration();
                    Log?.Invoke(
                        $"[자동 가공] 일괄 등록 진행 {queuedThisBatch}/{batchGoal} · 전체 {QueuedWorks}/{plan.RequiredWorks} · {plan.DisplayName}");

                    // Reuse the verified snapshot for reporting only. Each next input
                    // still reads the live queue and activity independently.
                    await ReportProgressAsync(works, plan, baseline, initialExistingCount, "재료 정상", ct);
                }

                if (queuedThisBatch > 0)
                {
                    Log?.Invoke(
                        $"[자동 가공] 일괄 등록 완료 · {queuedThisBatch}작업 / {queuedThisBatch * plan.ProducedPerWork}개 생산 예약");

                    if (yieldAtBatchBoundary)
                    {
                        SaveStage("다중가공 배치 대기");
                        Log?.Invoke(
                            $"[자동 가공] 다중가공 배치 양보 · {plan.DisplayName} · 시설 대기열을 채운 뒤 다른 시설로 전환");
                        return AlteringRunResult.BatchQueued;
                    }
                }

                continue;
            }

            bool full = facilityCount >= 8;
            if (full && !works.Any(x => x.FacilityName == plan.FacilityName && x.State == "InProgress"))
                throw new InvalidOperationException("가공 대기열이 가득 찼지만 진행 중인 작업이 없습니다. 게임에서 작업 상태를 확인하세요.");

            var remaining = works.Where(x => x.FacilityName == plan.FacilityName && x.State == "InProgress")
                .Select(x => x.RemainingSeconds).DefaultIfEmpty(10).Min();
            SaveStage("완료 대기");
            Log?.Invoke($"[자동 가공] 완료 대기 · 등록 {QueuedWorks}/{plan.RequiredWorks} · 남은 시간 {remaining}초");

            if (yieldAtBatchBoundary)
            {
                SaveStage("다중가공 배치 대기");
                Log?.Invoke(
                    $"[자동 가공] 다중가공 배치 양보 · {plan.DisplayName} · 현재 시설 배치 전체 완료 전 재방문 없음");
                return AlteringRunResult.BatchQueued;
            }

            await _delay(TimeSpan.FromSeconds(Math.Clamp(remaining, 1, 30)), ct);
        }
    }

    // A recipe/inventory conflict is NOT proof of material exhaustion.
    // In F9, yield an occupied MAIN lane instead of blocking independent lanes
    // while its existing works finish. The coordinator's ordinary all-complete
    // receipt path will drain the batch and then recheck the mismatch.
    internal static bool ShouldYieldManagedMaterialMismatch(
        bool batchMode, bool mainLane, int facilityWorks, bool allCompleted)
        => batchMode && mainLane && facilityWorks > 0 && !allCompleted;

    private async Task<bool> YieldManagedMaterialMismatchAsync(
        AlteringPlan plan, bool yieldAtBatchBoundary, CancellationToken ct)
    {
        if (!yieldAtBatchBoundary || _facilityState is null ||
            _facilityState.Snapshot(plan.FacilityName).IntermediateLease)
            return false;

        // Read-only proof only: no receipt, registration or owner transfer.
        var freshWorks = await _data.WorksAsync(ct);
        _facilityState.Observe(plan.FacilityName, freshWorks, allowShrink: false);
        _facilityState.AssertAccess(plan.FacilityName, FacilityLaneOwner.Main);
        var local = freshWorks.Where(x => x.FacilityName == plan.FacilityName).ToArray();
        if (!ShouldYieldManagedMaterialMismatch(
                yieldAtBatchBoundary, true, local.Length, local.All(x => x.IsCompleted)))
            return false;

        SaveStage("재료 불일치 · 기존 작업 완료 대기 · 다른 시설 진행");
        Log?.Invoke($"[자동 가공] 재료 불일치 신규 등록 보류 · {plan.DisplayName} · " +
            $"기존 {local.Length}작업 전체 완료 대기 · 다른 시설 진행 · 원재료 소진 확정 아님");
        return true;
    }

    private async Task<MaterialSupplyHoldException> IsolateEmptyMaterialHoldAsync(
        AlteringPlan plan, MaterialSupplyHoldException hold, CancellationToken ct)
    {
        if (_facilityState is null ||
            _facilityState.Snapshot(plan.FacilityName).IntermediateLease)
            return hold;
        // Keep the single-altering engine independent of the multi scheduler.
        // Only a completed job or a decreasing active countdown is progress;
        // repeated reads/increasing timers never extend this bounded wait.
        var progressClock = System.Diagnostics.Stopwatch.StartNew();
        int previousCompleted = -1;
        long previousRemaining = long.MaxValue;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var currentWorks = await _data.WorksAsync(ct);
            _facilityState.Observe(plan.FacilityName, currentWorks, allowShrink: false);
            var local = currentWorks.Where(x => x.FacilityName == plan.FacilityName).ToArray();
            _facilityState.AssertAccess(plan.FacilityName, FacilityLaneOwner.Main);
            if (local.Length == 0)
                return new DrainedMaterialSupplyHoldException(plan.FacilityName, hold.Evidence);
            if (local.All(x => x.IsCompleted))
            {
                if (!await CollectReadyBatchAsync(plan, ct))
                    throw new InvalidOperationException("재료 보류 전 메인 배치 수령 미확정", hold);
                currentWorks = await _data.WorksAsync(ct);
                _onConfirmedReceipt?.Invoke(plan, currentWorks);
                _facilityState.Observe(plan.FacilityName, currentWorks, allowShrink: true);
                _facilityState.ConfirmOnsite(plan.FacilityName,
                    "재료 불일치 보류 · 기존 메인 배치 전체 수령 확인");
                continue;
            }
            int completed = local.Count(x => x.IsCompleted);
            long remaining = local.Where(x => !x.IsCompleted && x.State == "InProgress")
                .Select(x => x.RemainingSeconds).DefaultIfEmpty(long.MaxValue).Min();
            if (completed > previousCompleted || remaining < previousRemaining)
            {
                progressClock.Restart();
                previousCompleted = completed;
                previousRemaining = remaining;
            }
            if (progressClock.Elapsed >= StallThreshold)
                throw new InvalidOperationException(
                    "재료 불일치 보류 중 기존 배치 정체 · 추가 등록/수령 없이 정지합니다.");
            Log?.Invoke($"[자동 가공] 재료 불일치 신규 등록 보류 · {plan.DisplayName} · " +
                $"기존 {local.Length}작업 전체 완료 대기 · 원재료 소진 확정 아님");
            await _delay(TimeSpan.FromSeconds(Math.Clamp(local.Where(x => !x.IsCompleted)
                .Select(x => x.RemainingSeconds).DefaultIfEmpty(5).Min(), 1, 30)), ct);
        }
    }

    // Public-to-test internal boundary for the same recovery path used by
    // RunCoreAsync. Every managed decision is made against the shared lane.
    internal async Task RecoverStallUnderManagerAsync(
        AlteringPlan plan,
        int attempt,
        string reason,
        CancellationToken ct)
    {
        if (_screen is not IAlteringRecoveryScreen legacyRecovery)
            throw new InvalidOperationException(
                $"가공 진행이 {StallThreshold.TotalSeconds:0}초 동안 변하지 않았고 화면 복구 기능을 사용할 수 없어 정지합니다.");

        if (_facilityState is null)
        {
            // Single altering keeps the original bounded UI recovery.
            await legacyRecovery.RecoverStallAsync(plan, attempt, reason, ct);
            return;
        }

        bool wasOnsite = _facilityState.IsOnsiteConfirmed(plan.FacilityName);
        _facilityState.InvalidateOnsite(
            $"정체 복구 진입 {attempt}/{MaxStallRecoveries} · 복구 결과 확인 전 위치 미확정");

        if (_screen is not IAlteringCoordinatorStallRecoveryScreen coordinated)
            throw new InvalidOperationException(
                "다중가공 정체 복구 결과를 중간관리자에게 반환할 수 없는 화면 구현입니다.");

        AlteringStallRecoveryObservation observation =
            await coordinated.RecoverStallForCoordinatorAsync(
                plan, attempt, reason, ct);

        if (AlteringStallRecoveryPolicy.CanRetainOnsite(
                wasOnsite, observation))
        {
            _facilityState.ConfirmOnsite(
                plan.FacilityName,
                "정체 복구 · 기존 현장확정 + UI만 복귀 + 동일 시설 2프레임 + CLI 비이동 확인");
            Log?.Invoke(
                $"[자동 가공] 정체 복구 중간관리자 승인 · {plan.ScreenTitle} " +
                "같은 현장 유지 · 다음 등록 Reuse");
        }
        else
        {
            Log?.Invoke(
                $"[자동 가공] 정체 복구 중간관리자 판단 · {plan.ScreenTitle} " +
                "기존 현장 미확정 또는 안전 복귀 근거 부족 · Fresh 유지 · 설비 이동 임의 실행 없음");
        }
    }

    internal void NoteStage(string stage) => SaveStage(stage);

    // A durable F05 transaction already credited the producer in batch.json.
    // The callback may ONLY reload the committed in-memory view: never add
    // the same quantity a second time.
    internal void RefreshDurableConsumption()
    {
        if (_session?.BatchId is null)
            throw new InvalidOperationException("F05 영구 소비 보정은 다중가공 품목에만 사용합니다.");
        RefreshBatchSession();
    }

    internal void CreditInternalConsumption(long quantity, string consumerDisplayName)
    {
        RefreshBatchSession();
        if (quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(quantity));
        if (_session is null || _sessionStore is null)
            throw new InvalidOperationException(
                "다중가공 내부 재료 소비를 기록할 이어하기 세션이 없습니다.");

        long credited = checked(
            _session.CreditedInternalConsumptionQuantity + quantity);
        SaveSession(_session with
        {
            CreditedInternalConsumptionQuantity = credited
        });

        Log?.Invoke(
            $"[자동 가공] 내부 재료 소비 보정 · {consumerDisplayName} 등록으로 " +
            $"{_session.DisplayName} 결과물 {quantity:N0}개 소비 인정 · 누적 {credited:N0}개");
    }

    private long EffectiveOutputQuantity(long actualQuantity)
    {
        if (_session is null)
            return actualQuantity;
        return checked(
            actualQuantity + _session.CreditedInternalConsumptionQuantity);
    }

    private void SaveStage(string stage)
    {
        if (_session is null || _sessionStore is null) return;
        if (_session.BatchId is not null && MultiAlteringItemStatePolicy.IsTerminal(_session.MultiState)) return;
        if (_session.RawMaterialExhausted) return; // Preserve durable no-more-registration reason.
        SaveSession(_session with { Stage = stage });
    }

    private void SavePendingRegistration(int beforeMatchingCount)
    {
        if (_session is null || _sessionStore is null) return;
        SaveSession(_session with
        {
            QueuedWorks = QueuedWorks,
            PendingRegistration = true,
            PendingConsumptionTransactionId = null,
            PendingBeforeMatchingCount = beforeMatchingCount,
            Stage = "작업 등록 확인"
        });
    }

    private void SaveConfirmedRegistration()
    {
        if (_session is null || _sessionStore is null) return;
        SaveSession(_session with
        {
            QueuedWorks = QueuedWorks,
            PendingRegistration = false,
            PendingConsumptionTransactionId = null,
            PendingBeforeMatchingCount = 0,
            MultiState = _session.BatchId is null ? _session.MultiState : MultiAlteringItemState.InProgress,
            Stage = "가공 진행"
        });
    }

    private void SaveSession(AlteringSessionState state)
    {
        if (_sessionStore is null) return;
        var next = state with { UpdatedAt = DateTimeOffset.Now };
        _sessionStore.Save(next);
        _session = next;
    }

    private void RefreshBatchSession()
    {
        if (_session?.BatchId is not null && _sessionStore is not null)
            _session = _sessionStore.Load() ?? throw new InvalidDataException("다중가공 품목 기록 소실 · 안전 정지");
    }

    private AlteringRunResult ReturnRawMaterialExhausted(AlteringPlan plan)
    {
        QueuedWorks = _session!.QueuedWorks;
        long received = _session.ReceiptTrackingEnabled
            ? Math.Max(0, _session.ConfirmedReceivedWorks - _session.InitialExistingWorks) *
              (long)plan.ProducedPerWork
            : Math.Max(0, _session.LastObservedOutputQuantity - _session.BaselineQuantity -
                 _session.InitialExistingMinimum);
        Progress?.Invoke(new(Math.Min(received, plan.TargetQuantity), plan.TargetQuantity,
            QueuedWorks, plan.RequiredWorks, 0, null, "가죽 원재료 부족 · 목표 미달 종료"));
        return AlteringRunResult.RawMaterialExhausted;
    }

    private AlteringRunResult ReturnCompleted(AlteringPlan plan)
    {
        QueuedWorks = _session!.QueuedWorks;
        Progress?.Invoke(new(plan.TargetQuantity, plan.TargetQuantity, QueuedWorks,
            plan.RequiredWorks, 0, null, "완료", 0, 0));
        return AlteringRunResult.Completed;
    }

    private async Task ConfirmBatchReceiptAsync(AlteringPlan plan, CancellationToken ct)
    {
        if (_afterReceipt is not null) await _afterReceipt(plan, ct);
        RefreshBatchSession();
    }

    private async Task ReportProgressAsync(
        IReadOnlyList<AlteringWork> works,
        AlteringPlan plan,
        long baseline,
        int initialExistingCount,
        string materialState,
        CancellationToken ct)
    {
        long current = EffectiveOutputQuantity(
            await _data.ItemCountAsync(plan.OutputName, ct));
        if (_session is not null)
        {
            if (!_session.ReceiptTrackingEnabled &&
                current < _session.LastObservedOutputQuantity)
                throw new InvalidOperationException(
                    $"{plan.OutputName} 보유량이 자동 가공 중 감소했습니다: 이전 확인 {_session.LastObservedOutputQuantity:N0} / 현재 {current:N0}. " +
                    "구형 장부는 완성품 소비를 추적하지 못해 중복 생산 없이 정지합니다.");
            // Preserve the last observed high-water mark for journaled runs.
            // Never overwrite a confirmed production count with live stock.
            if (current > _session.LastObservedOutputQuantity)
                SaveSession(_session with { LastObservedOutputQuantity = current });
        }

        if (Progress is null) return;

        long oldMinimum = checked((long)initialExistingCount * plan.ProducedPerWork);
        long confirmed = _session is { ReceiptTrackingEnabled: true } tracked
            ? checked((long)Math.Max(0,
                tracked.ConfirmedReceivedWorks - tracked.InitialExistingWorks) *
                plan.ProducedPerWork)
            : Math.Max(0, current - baseline - oldMinimum);
        confirmed = Math.Min(plan.TargetQuantity, confirmed);

        var matching = Matching(works, plan).ToArray();
        var matchingInProgress = matching
            .Where(x => x.State == "InProgress")
            .ToArray();
        long? next = matchingInProgress
            .Select(x => (long?)x.RemainingSeconds)
            .DefaultIfEmpty(null)
            .Min();
        long? batchRemaining = matchingInProgress
            .Select(x => (long?)x.RemainingSeconds)
            .DefaultIfEmpty(null)
            .Max();

        if (batchRemaining is > 0 &&
            (!_estimatedWorkSeconds.HasValue || batchRemaining > _estimatedWorkSeconds.Value))
            _estimatedWorkSeconds = batchRemaining;

        // Waiting tickets occupy slots but do not process in parallel. Include
        // their waves before estimating remaining, not-yet-registered work.
        int running = matchingInProgress.Length;
        int waiting = matching.Count(x => !x.IsCompleted && x.State != "InProgress");
        if (running > 0 && waiting > 0 && _estimatedWorkSeconds is > 0 && batchRemaining.HasValue)
        {
            long waves = (waiting + running - 1L) / running;
            if (_estimatedWorkSeconds.Value <= (long.MaxValue - batchRemaining.Value) / waves)
                batchRemaining += waves * _estimatedWorkSeconds.Value;
        }
        long? totalRemaining = AlteringEtaEstimator.Estimate(
            plan.RequiredWorks,
            QueuedWorks,
            Math.Max(1, running),
            batchRemaining,
            _estimatedWorkSeconds);

        Progress.Invoke(new(
            confirmed,
            plan.TargetQuantity,
            QueuedWorks,
            plan.RequiredWorks,
            works.Count(x => x.FacilityName == plan.FacilityName),
            next,
            materialState,
            batchRemaining,
            totalRemaining));
    }

    private static string ProgressSignature(
        IReadOnlyList<AlteringWork> works, AlteringPlan plan, int queuedWorks)
    {
        string queue = string.Join("|", works
            .Where(x => x.FacilityName == plan.FacilityName)
            .OrderBy(x => x.DisplayName, StringComparer.Ordinal)
            .ThenBy(x => x.State, StringComparer.Ordinal)
            .ThenBy(x => x.IsCompleted)
            .ThenBy(x => x.RemainingSeconds)
            .Select(x => $"{x.DisplayName}:{x.State}:{x.IsCompleted}:{x.RemainingSeconds}"));
        return $"{queuedWorks}#{queue}";
    }

    internal async Task<bool> CollectReadyBatchAsync(
        AlteringPlan plan,
        CancellationToken ct)
    {
        plan.Validate();
        var works = await _data.WorksAsync(ct);
        return await CollectIfReadyAsync(plan, works, ct);
    }

    private static IEnumerable<AlteringWork> Matching(IEnumerable<AlteringWork> works, AlteringPlan plan)
        => works.Where(x => (x.DisplayName == plan.DisplayName || x.DisplayName == plan.OutputName) &&
            x.FacilityName == plan.FacilityName);

    private async Task<bool> CollectIfReadyAsync(
        AlteringPlan plan, IReadOnlyList<AlteringWork> works, CancellationToken ct,
        bool deferPartialManaged = false)
    {
        int count = works.Count(x => x.FacilityName == plan.FacilityName && x.IsCompleted);
        if (count == 0) return false;
        int totalBefore = works.Count(x => x.FacilityName == plan.FacilityName);
        // "모두 받기" drains every completed work in this FACILITY, not just
        // the recipe displayed by plan. Never authorize a managed mixed-lane
        // receipt while another slot is still in progress.
        if (_facilityState is not null &&
            !AlteringReceiptPolicy.CanCollectManagedFacility(works, plan.FacilityName))
        {
            // A normal RunBatch may see a completion AFTER the coordinator's
            // observation but BEFORE registration. Defer it rather than
            // throwing; explicit CollectReadyBatch still rejects partials.
            if (deferPartialManaged &&
                AlteringReceiptPolicy.IsPartialManagedFacility(works, plan.FacilityName))
            {
                Log?.Invoke($"[다중가공] {plan.FacilityName} 부분 완료 {count}/{totalBefore} · " +
                            "모두 받기 보류 · 등록 권한은 중간관리자만 결정");
                return false;
            }
            throw new InvalidOperationException(
                $"{plan.FacilityName} 다중가공 묶음 수령 차단 · " +
                $"시설 전체 {totalBefore}건 중 완료 {count}건 · " +
                "일부만 완료된 8칸 배치는 모두 받기/Space 입력 없이 대기해야 합니다.");
        }

        ct.ThrowIfCancellationRequested();
        Log?.Invoke(
            $"[자동 가공] {plan.ScreenTitle} 시설 전체 {totalBefore}건 · " +
            $"완료 {count}건 · 모두 받기 수령 시작");

        if (_screen is IDirectCliAlteringScreen direct)
        {
            // Direct CLI completion has no separate visual preflight boundary.
            if (_beforeReceipt is not null) await _beforeReceipt(plan, ct);
            var completed = works.First(x => x.FacilityName == plan.FacilityName && x.IsCompleted);
            await direct.CompleteAsync(completed.DisplayName, ct);
            await VerifyAsync(async token =>
                (await _data.WorksAsync(token)).Count(x => x.FacilityName == plan.FacilityName) < totalBefore,
                "CLI 완료 작업 수령 후 대기열 감소를 확인하지 못했습니다. 중복 실행 없이 정지합니다.", ct);
            Log?.Invoke($"[자동 가공] {plan.ScreenTitle} 완료 작업 수령 확인 · CLI · {completed.DisplayName}");
            await ConfirmBatchReceiptAsync(plan, ct);
            return true;
        }

        bool firstCollected;
        if (_facilityState is not null)
        {
            if (_screen is not IAlteringCoordinatorReceiptScreen coordinated)
                throw new InvalidOperationException(
                    "다중가공 중간관리자 수령 지시를 현재 가공 화면이 지원하지 않습니다.");

            AlteringFacilityEntryDirective directive =
                _facilityState.QueueDirectiveFor(plan.FacilityName);
            Log?.Invoke(
                $"[자동 가공] 중간관리자 수령 지시 · {plan.ScreenTitle} · {directive}");
            // The manager alone owns onsite authority. Receipt might close
            // into FIELD, or the completion result might still cover the UI.
            // Do not preserve a reusable bench proof across that uncertainty.
            _facilityState.InvalidateOnsite(
                $"수령 진입 · {plan.DisplayName} · 완료창 닫기 및 현장 복귀 검증 대기");
            if (_screen is IAlteringReceiptBoundaryScreen bounded)
            {
                // Move/onsite/OCR checks run before the durable ambiguous-receipt
                // marker. The marker is written directly before receive Space.
                firstCollected = await bounded.CollectAsyncAtBoundary(
                    plan, directive,
                    token => _beforeReceipt is null ? Task.CompletedTask : _beforeReceipt(plan, token), ct);
            }
            else
            {
                // Unknown implementations have no proven input boundary:
                // retain the conservative early journal and fail closed.
                if (_beforeReceipt is not null) await _beforeReceipt(plan, ct);
                firstCollected = await coordinated.CollectAsync(plan, directive, ct);
            }

            // Coordinator-controlled receipt must never fall through to a second,
            // independently selected travel or receive action.
            if (!firstCollected)
                throw new InvalidOperationException(
                    "중간관리자 수령 지시 후 수령 미완료 · 하위 자체 재이동/2차 수령 금지 · 안전 정지");
        }
        else
        {
            if (_beforeReceipt is not null) await _beforeReceipt(plan, ct);
            firstCollected = await _screen.CollectAsync(plan, ct);
        }

        if (firstCollected)
        {
            if (_facilityState is not null)
            {
                // M4: one blue input covers ALL recipes in the facility.
                // A partial drop is not proof of a completed mixed batch.
                await VerifyAsync(async token =>
                    AlteringReceiptPolicy.IsManagedFacilityReceiptConfirmed(
                        totalBefore,
                        (await _data.WorksAsync(token))
                            .Count(x => x.FacilityName == plan.FacilityName)),
                    "다중가공 모두 받기 후 시설 전체 대기열 0건을 확인하지 못했습니다. " +
                    "다른 품목이 남거나 CLI가 불확실하여 추가 수령 없이 정지합니다.",
                    ct, TimeSpan.FromSeconds(1));
            }
            else
            {
                await VerifyAsync(async token =>
                    (await _data.WorksAsync(token))
                        .Count(x => x.FacilityName == plan.FacilityName) < totalBefore,
                    "1차 모두 받기 후 완료 작업 수령을 확인하지 못했습니다. 반복 입력 없이 정지합니다.",
                    ct, TimeSpan.FromSeconds(1));
            }
            Log?.Invoke(
                $"[자동 가공] {plan.ScreenTitle} 시설 전체 수령 확인 · " +
                $"수령 전 {totalBefore}건 · 다중가공={_facilityState is not null} · 1차 모두 받기");
            await ConfirmBatchReceiptAsync(plan, ct);
            return true;
        }

        Log?.Invoke($"[자동 가공] 1차 모두 받기 = 설비 이동 · 즉시 가공대 수령 화면 대기");
        if (!await _screen.CollectAfterTravelAsync(plan, ct))
            throw new InvalidOperationException("가공대 도착 후 2차 모두 받기 화면을 확인하지 못했습니다. 추가 입력 없이 정지합니다.");

        await VerifyAsync(async token =>
            (await _data.WorksAsync(token)).Count(x => x.FacilityName == plan.FacilityName) < totalBefore,
            "2차 모두 받기 후 완료 작업 수령을 확인하지 못했습니다. 반복 클릭 없이 정지합니다.", ct);
        Log?.Invoke($"[자동 가공] {plan.ScreenTitle} 완료 작업 수령 확인 · 2차 모두 받기");
        await ConfirmBatchReceiptAsync(plan, ct);
        return true;
    }

    private async Task VerifyRegistrationAsync(
        Func<CancellationToken, Task<bool>> condition,
        string failure,
        CancellationToken ct)
    {
        // Normal registrations usually appear in CLI almost immediately. Probe quickly
        // for the first two seconds, then fall back to the proven 1s polling path so
        // slow/loading environments keep the previous safety margin.
        const int fastAttempts = 9;
        for (int i = 0; i < fastAttempts; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (await condition(ct)) return;
            await _delay(i < 2 ? TimeSpan.FromMilliseconds(100) : TimeSpan.FromMilliseconds(250), ct);
        }

        await VerifyAsync(
            condition,
            failure,
            ct,
            TimeSpan.FromSeconds(1));
    }

    private async Task VerifyAsync(
        Func<CancellationToken, Task<bool>> condition,
        string failure,
        CancellationToken ct,
        TimeSpan? pollDelay = null)
    {
        TimeSpan delay = pollDelay ?? TimeSpan.FromSeconds(5);
        // Receipt updates often arrive just after the first observation.
        // Add two early checks without reducing the original slow-server window.
        for (int early = 0; early < 2; early++)
        {
            ct.ThrowIfCancellationRequested();
            if (await condition(ct)) return;
            await _delay(TimeSpan.FromMilliseconds(250), ct);
        }
        for (int i = 0; i < _verificationAttempts; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (await condition(ct)) return;
            await _delay(delay, ct);
        }
        throw new InvalidOperationException(failure);
    }
}
