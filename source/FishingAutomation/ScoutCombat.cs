namespace FishingAutomation;

// Normalized, ordered room snapshots. Damage excludes shields and includes owned pets.
// No assumptions about wire IDs or packet layouts.
internal sealed record ScoutFrame(long Ms, int Room, bool Random, string Self,
    Dictionary<string,long> Damage, double? Hp);
internal sealed class ScoutCombat(int threshold)
{
    private readonly ScoutPolicy policy = new(threshold);
    private int room;
    private long last = -1;
    private string? self;
    private Dictionary<string,long>? previous;
    private bool blocked;
    internal double? Share { get; private set; }
    internal string Status { get; private set; } = "대기";

    internal bool Observe(ScoutFrame frame)
    {
        bool Reject(string reason)
        {
            blocked = true;
            Status = reason;
            return false;
        }
        Share = null;
        var damage = frame.Damage;
        if (frame.Room < 1 || frame.Room < room || frame.Ms < 0 ||
            damage == null || damage.Count < 2 || damage.Keys.Any(string.IsNullOrWhiteSpace) ||
            string.IsNullOrWhiteSpace(frame.Self) || !damage.TryGetValue(frame.Self, out var mine) ||
            damage.Values.Any(v => v < 0))
            return Reject("파티 또는 기록 오류");
        if (room != frame.Room)
        {
            room = frame.Room;
            previous = null;
            last = -1;
        }
        if (self != null && self != frame.Self) return Reject("본인 변경");
        self = frame.Self;
        if (frame.Ms <= last || (last >= 0 && frame.Ms-last > 2000) ||
            (previous != null && (previous.Count != damage.Count ||
            previous.Any(p => !damage.TryGetValue(p.Key,out long n) || n < p.Value))))
            return Reject("누락 또는 파티 변경");
        last = frame.Ms;
        previous = new(damage);
        decimal total = damage.Values.Sum(x => (decimal)x);
        if (total > 0) Share = (double)(100m * mine / total);
        if (blocked) return false;
        if (!frame.Random || room != 1) return Reject("랜덤 1번방 외");
        if (frame.Hp is not (> 0 and <= 100)) return Reject("체력 미확인");
        bool ready = policy.Read(frame.Ms, Share, frame.Hp, true);
        Status = policy.Locked ? "유지" : ready ? "퇴장 후보" : $"기준 유지 {policy.HeldMs/1000}/10초";
        return ready;
    }
}
