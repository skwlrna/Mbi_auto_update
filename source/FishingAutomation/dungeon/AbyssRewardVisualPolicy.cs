using System.Drawing;
namespace DungeonVisionBot;

// Reward layout shared by the dungeon and Abyss result flows.
// Dungeon results can also be proved when the restart notice covers the chest.
internal static class AbyssRewardVisualPolicy
{
    internal static bool TryDetect(Bitmap frame, out Rectangle retry, out string diagnostic) =>
        TryDetectLayout(frame, out retry, out diagnostic, searchNearbyGaps: true);

    internal static bool TryDetectDungeon(Bitmap frame, out Rectangle retry, out string diagnostic) =>
        TryDetectLayout(frame, out retry, out diagnostic, searchNearbyGaps: false);

    internal static Rectangle DungeonRestartNoticeBounds(Bitmap frame)
    {
        if (frame.Height <= 0 || frame.Width / (double)frame.Height is < 0.74 or > 0.92)
            return Rectangle.Empty;

        int X(int x) => (int)Math.Round(x * frame.Width / 800.0);
        int Y(int y) => (int)Math.Round(y * frame.Height / 1000.0);
        Color Pixel(int x, int y) => frame.GetPixel(X(x), Y(y));
        bool Green(int x, int y)
        {
            var c = Pixel(x, y);
            return c.G >= 115 && c.G - c.R >= 70 && c.G - c.B >= 30;
        }
        bool White(int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var c = Pixel(x + dx, y + dy);
                    if (c.R >= 220 && c.G >= 220 && c.B >= 220) return true;
                }
            return false;
        }

        // Match the long green action and both lines of the Korean restart message.
        // Sample the lettering above the action so world/result backgrounds can differ.
        if (!Green(245, 160) || !Green(555, 160) || !Green(400, 170) ||
            !White(400, 58) ||
            new[] { 265, 283, 311, 355, 377, 413, 452, 494, 531 }.Count(x => White(x, 82)) < 7 ||
            new[] { 324, 347, 381, 396, 411, 427, 454, 467 }.Count(x => White(x, 110)) < 6)
            return Rectangle.Empty;

        return Rectangle.FromLTRB(X(207), Y(54), X(593), Y(206));
    }

    private static bool TryDetectLayout(Bitmap frame, out Rectangle retry, out string diagnostic,
        bool searchNearbyGaps)
    {
        retry = Rectangle.Empty;
        diagnostic = "invalid reward frame";
        if (frame.Height <= 0 || frame.Width / (double)frame.Height is < 0.74 or > 0.92)
            return false;
        Rectangle Scale(int x, int y, int w, int h) => new(
            (int)Math.Round(x * frame.Width / 800.0),
            (int)Math.Round(y * frame.Height / 1000.0),
            Math.Max(1, (int)Math.Round(w * frame.Width / 800.0)),
            Math.Max(1, (int)Math.Round(h * frame.Height / 1000.0)));
        double Ratio(Rectangle area, bool gold = false)
        {
            int hit = 0, total = 0;
            for (int y = area.Top; y < Math.Min(frame.Height, area.Bottom); y += 2)
                for (int x = area.Left; x < Math.Min(frame.Width, area.Right); x += 2)
                {
                    var c = frame.GetPixel(x, y); total++;
                    if (gold ? c.R >= 130 && c.G >= 95 && c.R > c.B + 35 && c.G > c.B + 20
                             : c.G >= 70 && c.G >= c.R + 12 && c.G + 18 >= c.B) hit++;
                }
            return total == 0 ? 0 : hit / (double)total;
        }
        double MeanGreen(Rectangle area)
        {
            int sum = 0, count = 0;
            for (int y = area.Top; y < Math.Min(frame.Height, area.Bottom); y += 2)
                for (int x = area.Left; x < Math.Min(frame.Width, area.Right); x += 2)
                {
                    sum += frame.GetPixel(x, y).G;
                    count++;
                }
            return count == 0 ? 0 : sum / (double)count;
        }

        const double minimumGapContrast = 32;

        double GapContrast(int expectedX, int beforeX, int afterX)
        {
            double buttonGreen = Math.Min(MeanGreen(Scale(beforeX, 935, 16, 30)),
                MeanGreen(Scale(afterX, 935, 16, 30)));
            double lowestGreen = MeanGreen(Scale(expectedX, 935, 9, 30));
            if (searchNearbyGaps)
            {
                // The button edges can shift a few pixels relative to the reference layout.
                for (int offset = 1; offset <= 8 && buttonGreen - lowestGreen < minimumGapContrast; offset++)
                {
                    lowestGreen = Math.Min(lowestGreen, MeanGreen(Scale(expectedX - offset, 935, 9, 30)));
                    lowestGreen = Math.Min(lowestGreen, MeanGreen(Scale(expectedX + offset, 935, 9, 30)));
                }
            }
            return buttonGreen - lowestGreen;
        }

        double chest = Ratio(Scale(350, 105, 100, 100), true);
        double left = Ratio(Scale(180, 925, 140, 50));
        double middle = Ratio(Scale(330, 925, 140, 50));
        double right = Ratio(Scale(480, 925, 140, 50));
        double gap1 = GapContrast(320, 300, 335);
        double gap2 = GapContrast(471, 448, 486);
        bool gapsSeparated = gap1 >= minimumGapContrast && gap2 >= minimumGapContrast;
        double center = Ratio(Scale(376, 906, 48, 48));
        bool restartNotice = !searchNearbyGaps && !DungeonRestartNoticeBounds(frame).IsEmpty;
        diagnostic = $"chest={chest:0.000}; buttons={left:0.000}/{middle:0.000}/{right:0.000}; gapGreenContrast={gap1:0.000}/{gap2:0.000}; center={center:0.000}; restartNotice={restartNotice}";
        // Preserve existing three-button layout, including Abyss and restart notice.
        if ((restartNotice || chest >= 0.15) && left >= 0.45 && middle >= 0.45 &&
            right >= 0.45 && gapsSeparated && center >= 0.25)
        {
            retry = Scale(310, 905, 180, 85);
            return true;
        }

        // Deep dungeon incident: one exit and one wide retry, with the former
        // second gap inside the wide button. Only normal dungeon may use this
        // branch, with chest proof and centered labels independently required.
        if (searchNearbyGaps || restartNotice || chest < 0.15 ||
            left < 0.70 || middle < 0.70 || right < 0.70 ||
            gap1 < minimumGapContrast || gap2 >= minimumGapContrast)
            return false;

        double WhiteRatio(Rectangle area)
        {
            int hit = 0, total = 0;
            for (int y = area.Top; y < Math.Min(frame.Height, area.Bottom); y += 2)
                for (int x = area.Left; x < Math.Min(frame.Width, area.Right); x += 2)
                {
                    var c = frame.GetPixel(x, y); total++;
                    if (c.R >= 210 && c.G >= 210 && c.B >= 210) hit++;
                }
            return total == 0 ? 0 : hit / (double)total;
        }
        double bridgeTop = Ratio(Scale(455, 927, 30, 12));
        double bridgeBottom = Ratio(Scale(455, 962, 30, 12));
        double exitLabel = WhiteRatio(Scale(218, 938, 65, 25));
        double retryLabel = WhiteRatio(Scale(430, 938, 88, 25));
        double oldMiddleLabel = WhiteRatio(Scale(350, 938, 70, 25));
        double oldRightLabel = WhiteRatio(Scale(530, 938, 70, 25));
        double outerLeft = Ratio(Scale(161, 935, 15, 30));
        double outerRight = Ratio(Scale(625, 935, 15, 30));
        diagnostic += $"; wideRetry bridge={bridgeTop:0.000}/{bridgeBottom:0.000}; labels={exitLabel:0.000}/{retryLabel:0.000}; flanks={oldMiddleLabel:0.000}/{oldRightLabel:0.000}; outer={outerLeft:0.000}/{outerRight:0.000}";
        if (bridgeTop < 0.80 || bridgeBottom < 0.80 ||
            exitLabel < 0.045 || retryLabel < 0.045 ||
            oldMiddleLabel > 0.035 || oldRightLabel > 0.035 ||
            outerLeft > 0.20 || outerRight > 0.20)
            return false;
        // Only detector hits inside the inset right button are eligible; the
        // engine also rechecks a fresh frame and vetoes the entry UI.
        diagnostic += "; layout=two-button-wide-retry";
        retry = Scale(345, 928, 258, 43);
        return true;
    }
}
