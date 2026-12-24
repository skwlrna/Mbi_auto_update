using System.Drawing;

namespace FishingAutomation;

internal enum FishingSlot { Unknown, Rod, Compass }

internal static class FishingRecovery
{
    // Fixed geometry is only valid for the observed 800x1000 client.
    internal static FishingSlot Identify(int width, int height, Func<int,int,Color> pixel,
        double score, double scale, int cx, int cy)
    {
        if (width != 800 || height != 1000) return FishingSlot.Unknown;
        static bool White(Color c) => c.R > 210 && c.G > 210 && c.B > 210;
        static bool Green(Color c) => c.G > 155 && c.G > c.R + 25 && c.G > c.B + 18;
        Color hub = pixel(400,870);
        if (hub.R < 50 && hub.G < 50 && hub.B < 50 &&
            White(pixel(392,870)) && White(pixel(408,870)) &&
            Green(pixel(400,825)) && (Green(pixel(355,870)) || Green(pixel(445,870))))
            return FishingSlot.Compass;
        if (score < .50 || scale is < .90 or > 1.10 ||
            Math.Abs(cx - 400) > 16 || Math.Abs(cy - 862) > 20) return FishingSlot.Unknown;
        int green = 0, blue = 0;
        for (int x = 370; x <= 430; x += 4)
        {
            for (int y = 840; y < 868; y += 4)
                if (Green(pixel(x,y))) green++;
            for (int y = 888; y < 904; y += 4)
            {
                var c = pixel(x,y);
                if (c.B > 170 && c.B > c.R + 70 && c.G > 135) blue++;
            }
        }
        return green >= 65 && blue >= 32 ? FishingSlot.Rod : FishingSlot.Unknown;
    }
}

internal sealed class FishingSlotEvidence
{
    private FishingSlot last;
    private int count;
    internal bool Stable(FishingSlot slot, int required)
    {
        count = slot == FishingSlot.Unknown ? 0 : slot == last ? count + 1 : 1;
        last = slot;
        return count >= required;
    }
}

internal enum FishingPhase { Window, Ready, Gauge, Drop, Rebound, Return }

// Recovery attempts are not evidence of a working fishing cycle.
internal sealed class FishingHealth
{
    private long since, lastGauge, lastReport;
    private int budget, misses;
    private bool reported;
    private FishingPhase phase;

    internal void Start(long now)
    {
        lock (this)
        {
            lastReport = long.MinValue / 2;
            lastGauge = now;
            misses = 0;
            reported = false;
            Begin(FishingPhase.Window, now, 10000, true);
        }
    }

    internal void Begin(FishingPhase next, long now, int timeoutMs, bool force = false)
    {
        lock (this)
        {
            if (!force && phase == next) return;
            phase = next;
            since = now;
            budget = timeoutMs;
            if (next == FishingPhase.Drop)
            {
                lastGauge = now;
                misses = 0;
                reported = false;
            }
        }
    }

    internal void MissGauge()
    {
        lock (this)
        {
            if (phase == FishingPhase.Gauge) misses++;
        }
    }

    internal string? Alert(long now, int seconds)
    {
        lock (this)
        {
            int grace = Math.Max(8, seconds) * 1000;
            bool stalled = now - since >= (long)budget + grace;
            long elapsed = now - lastGauge;
            bool loop = (misses >= 2 && elapsed >= Math.Max(45000L, 2L * grace + 25000))
                || (misses >= 3 && elapsed >= 30000)
                || elapsed >= Math.Max(90000L, (long)budget + grace);
            if ((!stalled && !loop) || reported || now - lastReport < 120000) return null;
            reported = true;
            lastReport = now;
            return stalled ? $"단계 대기 및 복구 시간 초과 · {(now-since)/1000}초"
                : $"첫 게이지 미확인 · 연속 {misses}회 · {(now-lastGauge)/1000}초";
        }
    }
}
