namespace Libert.Simulation.Sessions;

/// <summary>Where a session is saved, and how often it saves by itself.</summary>
public sealed record SessionSaveOptions
{
    public ISessionCaptureWriter Writer { get; }

    /// <summary>
    /// Playing time between two automatic saves, or null for none. It is measured with the
    /// elapsed time given by the host: pauses do not count, and speed changes nothing.
    /// </summary>
    public TimeSpan? AutomaticInterval { get; }

    public SessionSaveOptions(ISessionCaptureWriter writer, TimeSpan? automaticInterval)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (automaticInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(automaticInterval),
                "The time between two automatic saves must be positive.");

        Writer = writer;
        AutomaticInterval = automaticInterval;
    }
}
