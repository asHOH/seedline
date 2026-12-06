namespace Seedline;

// Monotonic active play time for comparison records only.
internal sealed class ComparisonClock(long checkpointMilliseconds, TimeProvider time)
{
    private TimeSpan active;
    private long? started;

    internal long Milliseconds => checkpointMilliseconds +
        (active + (started is long start ? time.GetElapsedTime(start) : TimeSpan.Zero)).Ticks / TimeSpan.TicksPerMillisecond;

    internal void SetRunning(bool running)
    {
        if (running)
            started ??= time.GetTimestamp();
        else if (started is long start)
        {
            active += time.GetElapsedTime(start);
            started = null;
        }
    }
}
