using System.Drawing;

namespace DungeonVisionBot;

// Measurements refer to the 800 x 1000 client, not desktop coordinates.
internal static class DungeonEntryPrompt
{
    internal static readonly Point Weekly = new(315, 852);
    internal static readonly Point Enter = new(500, 914);

    private static int Count(Bitmap frame, Rectangle box, Func<Color, bool> match)
    {
        int hits = 0;
        for (int y = box.Top; y < box.Bottom; y += 2)
            for (int x = box.Left; x < box.Right; x += 2)
                if (match(frame.GetPixel(x, y))) hits++;
        return hits;
    }

    internal static bool Visible(Bitmap frame)
    {
        if (frame.Width != 800 || frame.Height != 1000) return false;
        static bool Green(Color c) => c.G > 120 && c.G - c.R > 60 && c.G - c.B > 20;
        static bool Light(Color c) => c.R > 165 && c.G > 165 && c.B > 165;
        static bool Panel(Color c) => c.R is >= 21 and <= 50 && c.B - c.R is >= 7 and <= 32;
        if (!Green(frame.GetPixel(565, 908)) || !Panel(frame.GetPixel(380, 695))) return false;
        return Count(frame, new(421, 893, 157, 43), Green) >= 1150 &&
               Count(frame, new(421, 893, 157, 43), Light) >= 32 &&
               Count(frame, new(261, 896, 75, 40), Light) >= 18 &&
               Count(frame, new(300, 703, 200, 40), Light) >= 185 &&
               Count(frame, new(332, 838, 170, 26), c => c.R > 65) >= 95 &&
               Count(frame, new(297, 742, 212, 61), c => c.R > 65) >= 330;
    }

    internal static bool ClearlyEmpty(Bitmap frame)
    {
        if (frame.Width != 800 || frame.Height != 1000) return false;
        // An existing check, including a dim gray tick, must never be toggled off.
        var box = new Rectangle(307, 845, 16, 15);
        return Count(frame, box, c => c.R > 62 || c.G > 76 || c.B > 90) == 0 &&
               Count(frame, box, c => c.R is >= 39 and <= 60 && c.B > c.R + 8) >= 45;
    }
}
