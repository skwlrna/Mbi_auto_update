namespace DungeonVisionBot;

internal static class RetryClickDelay
{
    internal const int Milliseconds = 1200;
    internal static Task WaitAsync(CancellationToken ct) => Task.Delay(Milliseconds, ct);
}
