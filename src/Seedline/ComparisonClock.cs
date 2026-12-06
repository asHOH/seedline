namespace Seedline;

// Elapsed run time for comparison records, including time in the pause menu.
internal sealed class ComparisonClock(long checkpointMilliseconds, TimeProvider time, bool won = false)
{
    private readonly long started = time.GetTimestamp();
    private long? victoryMilliseconds = won ? checkpointMilliseconds : null;

    internal long Milliseconds => victoryMilliseconds ??
        checkpointMilliseconds + time.GetElapsedTime(started).Ticks / TimeSpan.TicksPerMillisecond;

    internal void FreezeAtVictory() => victoryMilliseconds ??= Milliseconds;
}
