using System.Drawing;

namespace DungeonVisionBot;

internal static class AbyssSeasonList
{
    // 800x1000 client. The two end positions share two cards, at different heights.
    // Each row descriptor holds mean RGB over 18 regions in the right-hand artwork.
    private static readonly (string Target, int Top, int Bottom, byte[] Colors)[] Cards =
    {
        ("abyss_dungeon_undersea_temple", 564, 0, new byte[] { 51,66,94,46,73,114,47,86,122,77,123,147,84,69,74,31,74,118,63,102,130,37,65,125,60,91,129,124,126,129,68,62,75,34,80,140,49,58,99,52,102,151,96,117,142,182,157,157,61,74,104,28,81,160 }),
        ("abyss_dungeon_phantom_anchor", 671, 0, new byte[] { 68,33,41,50,21,25,64,25,31,156,83,76,41,24,34,66,12,10,73,30,37,46,18,25,100,24,23,175,127,121,51,10,11,81,25,23,81,31,32,57,17,19,112,28,22,87,69,76,71,21,24,96,45,40 }),
        ("abyss_dungeon_crimson_cradle", 778, 564, new byte[] { 86,75,91,85,80,103,95,89,113,165,170,192,131,149,170,30,39,76,107,105,121,65,57,81,104,103,128,170,175,200,50,69,95,158,175,210,94,91,113,63,61,83,85,86,109,166,171,193,41,58,80,102,125,160 }),
        ("abyss_dungeon_hallucination_anchorage", 930, 716, new byte[] { 71,85,58,73,101,68,17,28,38,56,45,48,62,60,52,1,4,1,133,158,86,101,93,89,92,120,69,49,26,25,13,14,12,26,41,13,41,47,40,42,61,47,43,41,32,47,7,4,55,61,33,6,10,3 }),
        ("abyss_dungeon_madness_cave", 0, 823, new byte[] { 33,34,42,36,35,54,40,42,66,41,40,66,10,8,25,2,1,5,37,35,50,52,50,68,66,69,88,128,122,126,72,70,112,122,99,148,46,49,73,46,48,64,76,79,92,133,130,128,79,68,114,138,110,187 }),
        ("abyss_dungeon_scattered_waterway", 0, 930, new byte[] { 52,59,81,36,79,100,37,48,57,122,117,132,63,79,75,64,85,102,41,68,84,24,51,63,64,68,79,119,131,149,70,48,50,64,92,110,32,63,80,18,32,39,42,40,46,77,79,99,151,149,94,73,83,90 }),
    };

    private static bool Matches(Bitmap image, int y, byte[] expected)
    {
        int ink = 0;
        for (int dy = -27; dy <= 0; dy += 2)
        for (int x = 195; x < 350; x += 2)
        {
            Color c = image.GetPixel(x, y + dy);
            if (c.R > 160 && c.G > 160 && c.B > 160) ink++;
        }
        if (ink < 55 || ink > 520) return false;
        int error = 0, i = 0;
        for (int cy = y - 29; cy <= y + 29; cy += 29)
        for (int cx = 370; cx <= 590; cx += 44)
        {
            int r = 0, g = 0, b = 0;
            for (int py = cy - 12; py < cy + 12; py += 3)
            for (int px = cx - 15; px < cx + 15; px += 3)
            {
                Color c = image.GetPixel(px, py);
                r += c.R; g += c.G; b += c.B;
            }
            error += Math.Abs(r / 80 - expected[i++]) +
                     Math.Abs(g / 80 - expected[i++]) +
                     Math.Abs(b / 80 - expected[i++]);
            if (error > 16 * expected.Length) return false;
        }
        return true;
    }

    internal static bool NeedsMove(int page, bool upper, int moves, bool visible)
        => !visible && moves == 0 && (page == 0 || page == (upper ? 2 : 1));

    // 0 unknown, 1 top, 2 bottom. A recognized list alone never authorizes a click.
    internal static int Locate(Bitmap image, string target, out Point point)
    {
        point = Point.Empty;
        if (image.Width != 800 || image.Height != 1000) return 0;
        int purple = 0;
        for (int x = 360; x <= 440; x += 8)
        for (int y = 407; y <= 421; y += 3)
        {
            Color c = image.GetPixel(x, y);
            if (c.B > 175 && c.B - c.R > 55 && c.B - c.G > 65) purple++;
        }
        if (purple < 16) return 0;
        for (int page = 1; page <= 2; page++)
        {
            int seen = 0;
            Point candidate = Point.Empty;
            foreach (var card in Cards)
            {
                int y = page == 1 ? card.Top : card.Bottom;
                if (y == 0 || !Matches(image, y, card.Colors)) continue;
                seen++;
                if (card.Target == target) candidate = new Point(400, y);
            }
            if (seen < 2) continue;
            point = candidate;
            return page;
        }
        return 0;
    }
}
