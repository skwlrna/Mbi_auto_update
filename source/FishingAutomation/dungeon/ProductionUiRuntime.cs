using System.Drawing.Imaging;
using System.Diagnostics;

namespace DungeonVisionBot;

/// <summary>
/// Shared production-screen runtime for crafting / altering / gathering.
///
/// V3 rules:
/// - every input starts from a fresh 800x1000 client capture;
/// - dynamic field animation is never compared against an old full-frame image;
/// - OCR-authorized clicks are re-read on a second fresh frame and the second
///   geometry is the one that is clicked;
/// - fixed navigation coordinates are only used after a stable screen anchor
///   has been verified.
/// </summary>
internal sealed class ProductionUiRuntime : IDisposable
{
    private readonly nint _hwnd;
    private readonly GuardedInputController _input;
    private readonly WindowCapture _capture = new();
    private readonly OcrRecognizer _ocr = new();
    private readonly TemplateMatcher _templates = new(AppContext.BaseDirectory);
    private readonly string _debugDir;
    private readonly string _debugStem;
    private readonly ProductionEvidenceBuffer _evidence;
    private bool _disposed;
    private readonly SemaphoreSlim _interruptionsGate = new(1, 1);
    private readonly DailyInterruptionScreen _interruptions;
    internal event Action<string>? Log;
    internal event Action? InterruptionRecovered;

    internal ProductionUiRuntime(
        nint hwnd,
        AppSettings settings,
        string debugDir,
        string debugStem)
    {
        _hwnd = hwnd;
        _debugDir = debugDir;
        _debugStem = string.IsNullOrWhiteSpace(debugStem) ? "production" : debugStem;
        _evidence = new ProductionEvidenceBuffer(_debugDir, _debugStem);
        _input = new GuardedInputController(
            new InterceptionInput(
                settings.InterceptionMouseDevice,
                settings.InterceptionKeyboardDevice));
        _interruptions = new DailyInterruptionScreen(_ocr);
    }

    internal string InputMode => _input.ModeName;
    internal OcrRecognizer Ocr => _ocr;
    internal nint WindowHandle => _hwnd;

    internal Bitmap Capture(CancellationToken ct)
    {
        // Callers include synchronous screen methods on the UI thread. Run
        // WinRT OCR off its synchronization context to avoid blocking it.
        Task.Run(() => RecoverInterruptionsAsync(ct), ct)
            .GetAwaiter().GetResult();
        return CaptureRaw(ct); // return only a NEW post-dismissal frame
    }

    internal Task<bool> CheckInterruptionsAsync(CancellationToken ct)
        => RecoverInterruptionsAsync(ct);

    internal Task<bool> CheckGatheringInterruptionsAsync(CancellationToken ct)
        => RecoverInterruptionsAsync(ct, escapeNpcGreeting: true);

    private async Task<bool> RecoverInterruptionsAsync(
        CancellationToken ct, bool escapeNpcGreeting = false)
    {
        ct.ThrowIfCancellationRequested();
        await _interruptionsGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var recovery = new FishingAutomation.DailyInterruptionRecovery(
                async token =>
                {
                    using var frame = CaptureRaw(token);
                    return await _interruptions.ObserveAsync(frame, token).ConfigureAwait(false);
                },
                token =>
                {
                    if (EscapeBlock() is string reason)
                        throw new InvalidOperationException("방해 화면 ESC 차단 · " + reason);
                    _input.TapScanCode(0x01, token);
                },
                (point, token) => _input.ClickClientPoint(_hwnd, point, token),
                Task.Delay,
                message => { _evidence.Note("daily_interruption", message); Log?.Invoke(message); });
            bool handled = await recovery.RecoverAsync(ct, escapeNpcGreeting).ConfigureAwait(false);
            if (handled) InterruptionRecovered?.Invoke();
            return handled;
        }
        finally { _interruptionsGate.Release(); }
    }

    private Bitmap CaptureRaw(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_disposed)
            throw new ObjectDisposedException(nameof(ProductionUiRuntime));

        _input.SetCancellation(ct);
        if (!WindowTools.IsRequiredGameWindow(_hwnd))
            throw new InvalidOperationException(
                "게임 창이 변경되어 생산 자동화 입력을 정지합니다.");

        NativeMethods.SetForegroundWindow(_hwnd);
        var frame = _capture.CaptureClient(_hwnd);
        try
        {
            _input.ObserveFrame(_hwnd, frame.Size);
            try { _evidence.Observe(frame); }
            catch (Exception) { /* Diagnostics never block normal input. */ }
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private string? EscapeBlock()
    {
        if (NativeMethods.IsIconic(_hwnd)) return "게임 최소화";
        if (NativeMethods.GetForegroundWindow() != _hwnd) return "게임 포커스 이탈";
        if (GetAsyncKeyState(0x11) < 0) return "Ctrl";
        if (GetAsyncKeyState(0x12) < 0) return "Alt";
        if (GetAsyncKeyState(0x10) < 0) return "Shift";
        if (GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0) return "Win";
        return null;
    }

    internal async Task WaitForFieldExitInputAsync(CancellationToken ct)
    {
        string? last = null;
        int stable = 0;
        for (int i = 0; i < 25; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (!WindowTools.IsRequiredGameWindow(_hwnd))
                throw new InvalidOperationException("채집 전 게임 창 변경 · ESC 차단");
            string? block = EscapeBlock();
            if (block is null)
            {
                if (++stable == 2) return;
            }
            else
            {
                stable = 0;
                if (last != block) Log?.Invoke("[채집 전환] ESC 대기 · " + block);
                last = block;
                if (block == "게임 포커스 이탈" && i % 5 == 0) NativeMethods.SetForegroundWindow(_hwnd);
            }
            await Task.Delay(100, ct);
        }
        throw new InvalidOperationException("채집 전환 ESC 차단 · " + last + " · 입력 상태 확인 필요");
    }

    internal void TapFresh(ushort scanCode, CancellationToken ct)
    {
        using var frame = Capture(ct);
        if (scanCode == 0x01 && EscapeBlock() is string reason)
            throw new InvalidOperationException("ESC 입력 직전 차단 · " + reason);
        _input.TapScanCode(scanCode, ct);
        _evidence.Note("input", $"scan=0x{scanCode:X2}");
    }

    // Validate the SAME last capture that renews the input guard. TapFresh's
    // unconditional recapture must not replace a previously verified frame.
    internal async Task TapVerifiedFreshAsync(ushort scanCode,
        Func<Bitmap, Task<bool>> verify, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var age = Stopwatch.StartNew();
            using var frame = Capture(ct);
            if (!await verify(frame))
                throw Failure(frame, "관리 가공 K 입력 직전 화면 인증 변경 · 입력 없이 정지");
            ct.ThrowIfCancellationRequested();
            if (age.Elapsed >= TimeSpan.FromMilliseconds(4500))
            {
                Log?.Invoke("[생산 화면] 인식 지연 · 새 화면으로 재검증 · 입력 없음");
                continue;
            }
            _input.TapScanCode(scanCode, ct);
            _evidence.Note("input", $"verified_scan=0x{scanCode:X2}");
            return;
        }
        throw new InvalidOperationException("생산 화면 재검증 시간 초과 · 입력 없이 정지");
    }

    internal async Task ClickVerifiedFreshAsync(Point point,
        Func<Bitmap, Task<bool>> verify, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var age = Stopwatch.StartNew();
            using var frame = Capture(ct);
            if (!await verify(frame))
                throw Failure(frame, "관리 가공 메뉴 클릭 직전 화면 인증 변경 · 입력 없이 정지");
            ct.ThrowIfCancellationRequested();
            if (age.Elapsed >= TimeSpan.FromMilliseconds(4500))
            {
                Log?.Invoke("[생산 화면] 인식 지연 · 새 화면으로 재검증 · 입력 없음");
                continue;
            }
            _input.ClickClientPoint(_hwnd, point, ct);
            _evidence.Note("input", $"verified_click=({point.X},{point.Y})");
            return;
        }
        throw new InvalidOperationException("생산 화면 재검증 시간 초과 · 입력 없이 정지");
    }

    internal void PasteFresh(string text, CancellationToken ct)
    {
        using var frame = Capture(ct);
        _input.PasteText(text, ct);
        _evidence.Note("input", $"paste_length={text.Length}");
    }

    internal void ReplaceTextFresh(string text, CancellationToken ct)
    {
        using var frame = Capture(ct);
        _input.ReplaceText(text, ct);
        _evidence.Note("input", $"replace_length={text.Length}");
    }

    internal void ClickFresh(Point point, CancellationToken ct)
    {
        using var frame = Capture(ct);
        _input.ClickClientPoint(_hwnd, point, ct);
        _evidence.Note("input", $"click=({point.X},{point.Y})");
    }

    internal void DragFresh(Point start, Point end, int durationMs, CancellationToken ct)
    {
        using var frame = Capture(ct);
        _input.DragClientPoint(_hwnd, start, end, durationMs, ct);
        _evidence.Note("input", $"drag=({start.X},{start.Y})->({end.X},{end.Y})");
    }

    internal async Task<DetectionResult?> FindUniqueAsync(
        Bitmap frame,
        Rectangle roi,
        string text,
        CancellationToken ct,
        bool dimText = true)
    {
        roi = Rectangle.Intersect(roi, new Rectangle(Point.Empty, frame.Size));
        if (roi.Width <= 0 || roi.Height <= 0)
            return null;

        var found = await _ocr.FindAlteringLabelsAsync(
            frame,
            roi,
            text,
            ct,
            acceptedBounds: roi,
            dimText: dimText);
        return found.Count == 1 ? found[0] : null;
    }

    internal async Task<DetectionResult?> FindCompactAsync(
        Bitmap frame,
        Rectangle roi,
        string text,
        CancellationToken ct)
    {
        roi = Rectangle.Intersect(roi, new Rectangle(Point.Empty, frame.Size));
        if (roi.Width <= 0 || roi.Height <= 0)
            return null;

        var found = await _ocr.FindCompactLabelAsync(frame, roi, text, ct);
        return found.Found ? found : null;
    }

    internal async Task<DetectionResult> RequireStableExactAsync(
        string text,
        Rectangle roi,
        CancellationToken ct,
        string failure,
        bool compact = false,
        bool dimText = true,
        int settleMs = 140,
        int extraObservations = 0)
    {
        DetectionResult? first = null;
        // OCR may omit a label for one capture during a transition. Observe
        // again without sending input; still require two consecutive stable
        // positives and the caller's final fresh pre-click verification.
        const int maxObservations = 6;
        int observationLimit = maxObservations + extraObservations;
        for (int pass = 0; pass < observationLimit; pass++)
        {
            ct.ThrowIfCancellationRequested();
            using var frame = Capture(ct);
            DetectionResult? found = compact
                ? await FindCompactAsync(frame, roi, text, ct)
                : null;
            found ??= await FindUniqueAsync(frame, roi, text, ct, dimText);

            if (found is not null && first is not null &&
                Stable(first.Value.Bounds, found.Value.Bounds))
                return found.Value;

            first = found;
            if (pass + 1 < observationLimit)
                await Task.Delay(settleMs, ct);
        }

        using var failed = Capture(ct);
        throw Failure(failed, failure + " · 관찰 한도 내 연속 두 프레임 미확인");
    }

    internal async Task<DetectionResult> ClickStableExactAsync(
        string text,
        Rectangle roi,
        CancellationToken ct,
        string failure,
        bool compact = false,
        bool dimText = true,
        int settleMs = 140)
    {
        var second = await RequireStableExactAsync(
            text, roi, ct, failure, compact, dimText, settleMs);

        // Renew the guard and re-read only the small target ROI immediately
        // before the click. This replaces the old whole-screen pixel-diff gate.
        using var fresh = Capture(ct);
        DetectionResult? current = compact
            ? await FindCompactAsync(fresh, roi, text, ct)
            : await FindUniqueAsync(fresh, roi, text, ct, dimText);

        if (current is null || !Stable(second.Bounds, current.Value.Bounds))
            throw Failure(
                fresh,
                failure + " · 클릭 직전 대상 위치가 바뀌었습니다.");

        _input.ClickClientPoint(_hwnd, current.Value.Center, ct);
        return current.Value;
    }

    internal async Task<DetectionResult> ClickOffsetFromStableExactAsync(
        string text,
        Rectangle roi,
        Func<DetectionResult, Point> clickPoint,
        CancellationToken ct,
        string failure,
        bool compact = false,
        bool dimText = true)
    {
        var second = await RequireStableExactAsync(
            text, roi, ct, failure, compact, dimText);

        using var fresh = Capture(ct);
        DetectionResult? current = compact
            ? await FindCompactAsync(fresh, roi, text, ct)
            : await FindUniqueAsync(fresh, roi, text, ct, dimText);
        if (current is null || !Stable(second.Bounds, current.Value.Bounds))
            throw Failure(fresh, failure + " · 클릭 직전 기준점이 바뀌었습니다.");

        Point point = clickPoint(current.Value);
        _input.ClickClientPoint(_hwnd, point, ct);
        return current.Value;
    }

    // Share the exact multi-scale grayscale matcher used by Abyss outside
    // HUD targets. F9 only calls it for post-start K menu re-entry, never
    // for the very first explicitly field-started F9 input.
    internal DetectionResult FindTemplate(
        Bitmap frame, Rectangle roi, string templatePath,
        double threshold, double minScale = 0.85,
        double maxScale = 1.15, double step = 0.05)
    {
        roi = Rectangle.Intersect(roi, new Rectangle(Point.Empty, frame.Size));
        if (roi.Width <= 0 || roi.Height <= 0)
            return DetectionResult.NotFound;
        return _templates.FindMultiScale(
            frame, roi, templatePath, threshold,
            minScale, maxScale, step);
    }

    internal DetectionResult FindBrightTemplate(
        Bitmap frame,
        Rectangle roi,
        string templatePath,
        double threshold,
        double minScale = 0.75,
        double maxScale = 1.35,
        double step = 0.05)
    {
        roi = Rectangle.Intersect(roi, new Rectangle(Point.Empty, frame.Size));
        if (roi.Width <= 0 || roi.Height <= 0)
            return DetectionResult.NotFound;

        return _templates.FindBrightGlyphMultiScale(
            frame,
            roi,
            templatePath,
            threshold,
            minScale,
            maxScale,
            step);
    }

    internal async Task<DetectionResult> ClickOffsetFromStableBrightTemplateAsync(
        string templatePath,
        Rectangle roi,
        Func<DetectionResult, Point> clickPoint,
        CancellationToken ct,
        string failure,
        double threshold = 0.78,
        double minScale = 0.75,
        double maxScale = 1.35,
        double step = 0.05,
        int settleMs = 160,
        int maxObservations = 2)
    {
        DetectionResult? previous = null;
        DetectionResult second = DetectionResult.NotFound;

        for (int pass = 0; pass < maxObservations; pass++)
        {
            using var frame = Capture(ct);
            var found = FindBrightTemplate(
                frame, roi, templatePath, threshold, minScale, maxScale, step);
            if (found.Found && previous is not null && Stable(previous.Value.Bounds, found.Bounds))
            {
                second = found;
                break;
            }

            previous = found.Found ? found : null;
            if (pass + 1 == maxObservations)
                throw Failure(frame, failure + $" · 연속 두 프레임 기준 미확인 · 점수={found.Score:F3}");

            await Task.Delay(settleMs, ct);
        }

        using var fresh = Capture(ct);
        var current = FindBrightTemplate(
            fresh, roi, templatePath, threshold, minScale, maxScale, step);
        if (!current.Found || !Stable(second.Bounds, current.Bounds))
            throw Failure(
                fresh,
                failure + $" · 클릭 직전 템플릿 위치가 바뀌었습니다. 점수={current.Score:F3}");

        Point point;
        try
        {
            point = clickPoint(current);
        }
        catch (InvalidOperationException ex)
        {
            throw Failure(
                fresh,
                failure + " · " + ex.Message);
        }

        if (!new Rectangle(Point.Empty, fresh.Size).Contains(point))
            throw Failure(
                fresh,
                failure + " · 계산된 클릭 좌표가 게임 화면 밖입니다.");

        _input.ClickClientPoint(_hwnd, point, ct);
        return current;
    }

    internal async Task<DetectionResult> ClickStableExactAndPasteAsync(
        string text,
        Rectangle roi,
        string value,
        CancellationToken ct,
        string failure,
        bool compact = false,
        bool dimText = true)
    {
        var found = await ClickStableExactAsync(
            text, roi, ct, failure, compact, dimText);
        await Task.Delay(100, ct);
        PasteFresh(value, ct);
        return found;
    }

    internal async Task VerifyStableAnchorAsync(
        string text,
        Rectangle roi,
        CancellationToken ct,
        string failure,
        bool compact = false,
        bool dimText = true,
        int extraObservations = 0)
    {
        _ = await RequireStableExactAsync(
            text, roi, ct, failure, compact, dimText, extraObservations: extraObservations);
    }

    internal static double MeasureVisualChangeRatio(
        Bitmap before,
        Bitmap after,
        Rectangle roi,
        int sampleStep = 8,
        int channelDelta = 24)
    {
        if (before.Width != after.Width || before.Height != after.Height)
            return 1.0;

        roi = Rectangle.Intersect(
            roi,
            new Rectangle(0, 0, Math.Min(before.Width, after.Width), Math.Min(before.Height, after.Height)));
        if (roi.Width <= 0 || roi.Height <= 0)
            return 0.0;

        int step = Math.Max(2, sampleStep);
        int changed = 0;
        int sampled = 0;

        for (int y = roi.Top; y < roi.Bottom; y += step)
        {
            for (int x = roi.Left; x < roi.Right; x += step)
            {
                Color a = before.GetPixel(x, y);
                Color b = after.GetPixel(x, y);
                int maxDelta = Math.Max(
                    Math.Abs(a.R - b.R),
                    Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
                if (maxDelta >= channelDelta)
                    changed++;
                sampled++;
            }
        }

        return sampled == 0 ? 0.0 : (double)changed / sampled;
    }

    internal static bool HasMeaningfulVisualChange(
        Bitmap before,
        Bitmap after,
        Rectangle roi,
        double requiredRatio = 0.08)
        => MeasureVisualChangeRatio(before, after, roi) >= requiredRatio;

    internal void NoteDiagnostic(string kind, string summary) => _evidence.Note(kind, summary);

    internal InvalidOperationException Failure(Bitmap frame, string message, Bitmap? transition = null)
    {
        Directory.CreateDirectory(_debugDir);
        string path = Path.Combine(
            _debugDir,
            _debugStem + "-last-failure.png");
        string evidence = _evidence.Save(message);
        try
        {
            frame.Save(path, ImageFormat.Png);
            if (transition is not null)
            {
                string transitionPath = Path.Combine(_debugDir, _debugStem + "-last-transition.png");
                transition.Save(transitionPath, ImageFormat.Png);
                message += " · 전환 화면: " + transitionPath;
            }
            return new InvalidOperationException(message + " 진단: " + path +
                (evidence.Length > 0 ? " · 시각 증거: " + evidence : ""));
        }
        catch
        {
            return new InvalidOperationException(message +
                (evidence.Length > 0 ? " · 시각 증거: " + evidence : ""));
        }
    }

    internal static bool Stable(Rectangle a, Rectangle b)
    {
        if (a.Width <= 0 || a.Height <= 0 || b.Width <= 0 || b.Height <= 0)
            return false;

        Point ac = Center(a);
        Point bc = Center(b);
        return Math.Abs(ac.X - bc.X) <= 18 &&
               Math.Abs(ac.Y - bc.Y) <= 18 &&
               Math.Abs(a.Width - b.Width) <= 24 &&
               Math.Abs(a.Height - b.Height) <= 18;
    }

    private static Point Center(Rectangle r)
        => new(r.Left + r.Width / 2, r.Top + r.Height / 2);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _input.Dispose();
        _evidence.Dispose();
    }
}
