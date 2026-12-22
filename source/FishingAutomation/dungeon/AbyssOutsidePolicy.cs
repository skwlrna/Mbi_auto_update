namespace DungeonVisionBot;

internal static class AbyssOutsidePolicy
{
    internal static bool IsLeaveIcon(int x, int y)
        => x >= 700 && x < 800 && y >= 65 && y <= 180;

    // Only after the verified timeout dialog disappeared. K/I alone also occur in combat.
    internal static bool SupportsFieldReturn(bool pending, int matched, bool keysFound,
        double k, double inventory, double end, double home)
        => pending && matched == 2 && keysFound && k >= .94 && inventory >= .84 &&
           end >= .69 && home >= .50;

    internal static bool CanAccept(
        bool exitConfirmed,
        int matchedOutsideHudMarkers,
        bool clearScreenVisible,
        bool touchPromptVisible)
    {
        if (!exitConfirmed)
            return false;

        if (matchedOutsideHudMarkers < 3)
            return false;

        if (clearScreenVisible || touchPromptVisible)
            return false;

        return true;
    }
}
