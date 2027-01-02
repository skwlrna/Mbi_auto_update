using System.Globalization;
using System.Text.RegularExpressions;

namespace FishingAutomation;

internal sealed class ScoutPolicy(int threshold)
{
    private long start = -1, last = -1;
    private double initial, prior;
    private long aboveSince = -1;
    private long lastChange;
    internal bool Locked { get; private set; }
    internal long HeldMs => aboveSince < 0 ? 0 : last - aboveSince;
    internal static double? Percent(string text)
    {
        var value = Regex.Replace(text, @"\s+", "").Replace('％','%').Replace(',', '.');
        return Regex.IsMatch(value, @"^(0|[1-9][0-9]?|100)(\.[0-9]{1,2})?%$") &&
            double.TryParse(value[..^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n)
            && n <= 100 ? n : null;
    }
    internal bool Read(long ms, double? share, double? hp, bool room)
    {
        if (Locked) return false;
        bool Stop() { Locked = true; aboveSince = -1; return false; }
        if (ms > 90000 || ms < 0 || threshold is < 25 or > 100) return Stop();
        if (!room || hp is not (> 20 and <= 100) || share is not (>= 0 and <= 100))
        {
            aboveSince = -1;
            if (start >= 0 || hp is <= 20) return Stop();
            return false;
        }
        double h = hp.Value;
        if (start < 0)
        {
            if (ms > 20000 || h < 90) return Stop();
            start = last = lastChange = ms;
            initial = prior = h;
            return false;
        }
        if (ms <= last || ms-last > 9500 || h > prior) return Stop();
        if (h < prior) lastChange = ms;
        last = ms;
        prior = h;
        long elapsed = ms-start;
        if (h <= 50 || (elapsed >= 10000 && (initial-h)*30000 >= 50*elapsed)) return Stop();
        if (ms < 30000) return false;
        if (share.Value < threshold) aboveSince = -1;
        else if (aboveSince < 0) aboveSince = ms;
        return ms - lastChange <= 6000 && HeldMs >= 10000;
    }
}
