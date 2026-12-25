namespace Libert.Core.Diagnostics;

/// <summary>
/// The checks a test hook makes, and whether they held. A hook that only writes its
/// expectations to the log looks identical to a hook that proved them; this turns
/// each expectation into a yes or no, so the host can leave with an exit code.
/// </summary>
public sealed class HookReport
{
    private readonly List<string> _failures = [];

    /// <summary>How many checks were recorded.</summary>
    public int Checks { get; private set; }

    /// <summary>True when every check held.</summary>
    public bool Passed => _failures.Count == 0;

    /// <summary>What did not hold, in the order it was recorded.</summary>
    public IReadOnlyList<string> Failures => _failures;

    /// <summary>
    /// Records one check. Returns what it held, so a caller can also branch on it:
    /// <c>if (!report.Check(...)) return;</c>
    /// </summary>
    public bool Check(bool held, string what)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        Checks++;
        if (!held)
            _failures.Add(what);
        return held;
    }

    /// <summary>One line a human can read in a log or a CI report.</summary>
    public string Summary()
        => Passed
            ? $"{Checks} vérification(s), toutes tenues"
            : $"{Checks} vérification(s), {_failures.Count} en échec : "
                + string.Join(" ; ", _failures);
}
