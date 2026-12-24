using System.Drawing;

namespace FishingAutomation;

internal enum FishingSlot { Unknown, Rod, Compass }

internal static class FishingRecovery
{
    internal static FishingSlot Identify(int width, int height, Func<int,int,Color> pixel)
    {
        if (width != 800 || height != 1000) return FishingSlot.Unknown;
        static bool Green(Color c) => c.G > 155 && c.G > c.R + 25 && c.G > c.B + 18;
        static bool White(Color c) => c.R > 210 && c.G > 210 && c.B > 210;
        static bool Water(Color c) => c.B > 170 && c.B > c.R + 70 && c.G > 135;
        static bool Wood(Color c) => c.R > 80 && c.R > c.B * 1.6 && c.G < 145;

        // The needle rotates and its hub shifts during the slot animation.
        for (int y = 862; y <= 879; y++)
        {
            var hub = pixel(400,y);
            if (hub.R < 50 && hub.G < 50 && hub.B < 50 &&
                White(pixel(392,y)) && White(pixel(408,y)) &&
                Green(pixel(400,y-45)) && (Green(pixel(355,y)) || Green(pixel(445,y))))
                return FishingSlot.Compass;
        }

        // Green alone also matches the mount. Verify water and the curved shaft.
        int green = 0, blue = 0;
        for (int x = 370; x <= 430; x += 3)
        {
            for (int y = 840; y < 868; y += 3)
                if (Green(pixel(x,y))) green++;
            for (int y = 884; y < 900; y += 3)
                if (Water(pixel(x,y))) blue++;
        }
        if (green < 125 || blue < 60) return FishingSlot.Unknown;
        bool Shaft(int x, int y) => Wood(pixel(x,y)) || Wood(pixel(x-2,y)) || Wood(pixel(x+2,y));
        return Shaft(403,846) && Shaft(415,854) && Shaft(425,863) && Shaft(432,873)
            ? FishingSlot.Rod : FishingSlot.Unknown;
    }
}

internal sealed class CompassRecoveryLimit
{
    private long last = -5000;
    private int attempts;
    internal void Reset() { attempts = 0; last = -5000; }
    internal bool TryReserve(long now)
    {
        if (attempts >= 3 || now - last < 2000) return false;
        last = now;
        attempts++;
        return true;
    }
}
