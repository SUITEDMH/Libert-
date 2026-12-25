namespace Libert.Hooks;

/// <summary>What a hook run produced. A timeout is a failure like any other.</summary>
public sealed record HookOutcome(int ExitCode, bool TimedOut, string Output)
{
    public bool Passed => !TimedOut && ExitCode == 0;
}

/// <summary>Runs one hook. The campaign does not care how: a process here, a fake in tests.</summary>
public interface IHookRunner
{
    Task<HookOutcome> RunAsync(
        HookSpec spec, TimeSpan timeout, CancellationToken cancellationToken = default);
}
