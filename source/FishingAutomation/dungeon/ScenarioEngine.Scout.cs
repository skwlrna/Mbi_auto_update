using FishingAutomation;

namespace DungeonVisionBot;

internal sealed partial class ScenarioEngine
{
    private readonly ScoutSettings _scout = ScoutSettings.Load();
    private OcrRecognizer? _scoutOcr;
    private ScoutPolicy? _scoutPolicy;
    private int _matchFrames;
    private long _matchSeen, _matchProbe, _scoutNext, _scoutStart, _scoutApproved;
    private nint _scoutWindow;
    private Rectangle _scoutGame;
    private double _scoutHp;
    private bool _scoutExitPending;
    private sealed class ScoutVeto : Exception { }

    private void ResetScout()
    {
        _matchFrames = 0;
        _matchSeen = _matchProbe = _scoutNext = _scoutStart = _scoutApproved = 0;
        _scoutPolicy = null;
    }

    private Task<string> ScoutTextAsync(int index, CancellationToken ct) =>
        ScoutSettings.ReadAsync(_scoutOcr ??= new OcrRecognizer(), _scout.Areas[index]!.Bounds, ct);

    private async Task ObserveScoutMatchAsync(CancellationToken ct)
    {
        if (!_scout.Enabled || _matchFrames >= 2 ||
            (_abyssCombatStartedAt.HasValue && _abyssFlowState is not
                (AbyssFlowState.Reentering or AbyssFlowState.Recruiting))) return;
        long now = Environment.TickCount64;
        if (now < _matchProbe) return;
        _matchProbe = now + 350;
        try
        {
            var game = WindowTools.GetClientScreenRect(_hwnd);
            if (!game.Contains(_scout.Areas[0]!.Bounds) || !game.Contains(_scout.Areas[1]!.Bounds) ||
                NativeMethods.GetForegroundWindow() != _hwnd ||
                await ScoutTextAsync(0,ct) != _scout.Areas[0]!.Label)
            { _matchFrames = 0; return; }
            if (now-_matchSeen > 3000 || game != _scoutGame || _hwnd != _scoutWindow) _matchFrames = 0;
            _scoutGame = game;
            _scoutWindow = _hwnd;
            _matchSeen = now;
            if (++_matchFrames == 2) Log?.Invoke("[스카우터] 등록된 랜덤 매칭 문구 2회 확인");
        }
        catch (Exception) when (!ct.IsCancellationRequested) { _matchFrames = 0; }
    }

    private bool ScoutWindowValid() => _scoutWindow == _hwnd &&
        NativeMethods.GetForegroundWindow() == _hwnd &&
        WindowTools.GetClientScreenRect(_hwnd) == _scoutGame;

    private async Task<(double? Share,double? Hp)> ReadScoutAsync(CancellationToken ct)
    {
        if (!ScoutWindowValid() || await ScoutTextAsync(1,ct) != _scout.Areas[1]!.Label) return default;
        var share = ScoutPolicy.Percent(await ScoutTextAsync(2,ct));
        var hp = ScoutPolicy.Percent(await ScoutTextAsync(3,ct));
        if (!ScoutWindowValid() || await ScoutTextAsync(1,ct) != _scout.Areas[1]!.Label) return default;
        return (share,hp);
    }

    private async Task<bool> ScoutDecisionAsync(CancellationToken ct)
    {
        if (!_scout.Enabled || _abyssCombatStartedAt is not long start) return false;
        long now = Environment.TickCount64;
        if (_scoutStart != start)
        {
            _scoutStart = start;
            _scoutPolicy = _matchFrames >= 2 && now-_matchSeen < 120000 ? new ScoutPolicy(_scout.Threshold) : null;
            Log?.Invoke(_scoutPolicy == null ? "[스카우터] 랜덤 매칭 미확인 · 기존 제한 유지" :
                "[스카우터] 1번방 감시 · " + (_scout.Preview ? "기록 전용" : "조기 퇴장 사용"));
        }
        if (_scoutPolicy is not { Locked:false } policy || now < _scoutNext || _scoutApproved != 0) return false;
        _scoutNext = now+1000;
        try
        {
            var (share,hp) = await ReadScoutAsync(ct);
            bool ready = policy.Read(now-start,share,hp,share.HasValue && hp.HasValue);
            Log?.Invoke($"[스카우터] {(now-start)/1000}초 · 기여 {share}% · 체력 {hp}% · 기준 유지 {policy.HeldMs/1000}/10초" +
                (policy.Locked ? " · 이번 판 조기 퇴장 제외" : ""));
            if (!ready || hp == null || Environment.TickCount64-now>2500) return false;
            _scoutApproved = Environment.TickCount64;
            _scoutHp = hp.Value;
            Log?.Invoke("[스카우터] 퇴장 후보 · " + (_scout.Preview ? "기록만" : "최종 확인"));
            return !_scout.Preview;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            _scoutPolicy = null;
            Log?.Invoke("[스카우터] 측정 실패 · 기존 제한 유지");
            return false;
        }
    }

    private async Task ValidateScoutAsync(CancellationToken ct)
    {
        try
        {
            var (share,hp) = await ReadScoutAsync(ct);
            if (_scout.Preview || _scoutApproved == 0 || _scoutStart != _abyssCombatStartedAt ||
                Environment.TickCount64-_scoutApproved>15000 || share == null || share < _scout.Threshold ||
                hp is not >50 || hp > _scoutHp || _scoutHp-hp > 10) throw new ScoutVeto();
        }
        catch (Exception) when (!ct.IsCancellationRequested) { throw new ScoutVeto(); }
    }
}
