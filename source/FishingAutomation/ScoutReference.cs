using System.Text.Json;

namespace FishingAutomation;

// Saved combat totals are reference data only. They never feed the live policy.
internal sealed record ScoutReference(long Damage,long Hits,double Seconds)
{
    internal double Dps => Damage/Seconds;
    internal static ScoutReference Open(string path)
    {
        using var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>32_000_000)throw new InvalidDataException("최대 32MB 전투 기록만 지원합니다.");
        using var json=JsonDocument.Parse(stream,new JsonDocumentOptions{MaxDepth=64});
        var root=json.RootElement;
        if(root.GetProperty("format").GetString()!="scouter-combat-export-v2")
            throw new InvalidDataException("모비스카우터 v2 전투 기록이 필요합니다.");
        var stats=root.GetProperty("stats");
        long damage=stats.GetProperty("totalDamage").GetInt64();
        long hits=stats.GetProperty("hitCount").GetInt64();
        double seconds=stats.GetProperty("combatTimeSec").GetDouble();
        if(damage<0 || hits<0 || !double.IsFinite(seconds) || seconds<=0 || seconds>86400)
            throw new InvalidDataException("잘못된 전투 통계입니다.");
        return new(damage,hits,seconds);
    }
    internal string Compare(long observedDamage,long observedHits) =>
        $"저장 기록 · 피해 {Damage:N0} · 타격 {Hits:N0} · {Seconds:F2}초\r\n"+
        $"현재 선택 대상/공격자 · 피해 {observedDamage:N0} · 타격 전체 {observedHits:N0}\r\n"+
        $"참고 차이 · 피해 {(decimal)observedDamage-Damage:N0} · 타격 {(decimal)observedHits-Hits:N0} (동일 측정 구간일 때만 비교 가능)";
}
