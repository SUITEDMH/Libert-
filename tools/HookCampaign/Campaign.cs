namespace Libert.Hooks;

/// <summary>
/// Runs the hooks one after the other and decides. The interesting cases are the
/// refusals: a hook that exits non-zero, a hook that hangs, and a name that does not
/// exist. Each has to leave one verdict, not a log somebody has to read.
/// </summary>
public static class Campaign
{
    public static async Task<int> RunAsync(
        IReadOnlyList<HookSpec> hooks,
        IHookRunner runner,
        TextWriter log,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hooks);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(log);

        var limit = timeout ?? TimeSpan.FromMinutes(2);
        if (hooks.Count == 0)
        {
            await log.WriteLineAsync("campagne : aucun hook a lancer").ConfigureAwait(false);
            return 1;
        }

        var failures = 0;
        foreach (var hook in hooks)
        {
            await log.WriteLineAsync(
                $"campagne : {hook.Name}, il prouve que {hook.Proves}")
                .ConfigureAwait(false);

            var outcome = await runner.RunAsync(hook, limit, cancellationToken)
                .ConfigureAwait(false);
            if (outcome.Passed)
            {
                await log.WriteLineAsync($"campagne : {hook.Name} OK").ConfigureAwait(false);
                continue;
            }

            failures++;
            var why = outcome.TimedOut
                ? $"sans repondre en {limit.TotalSeconds:0} s"
                : $"code de sortie {outcome.ExitCode}";
            await log.WriteLineAsync($"campagne : {hook.Name} ECHEC ({why})")
                .ConfigureAwait(false);
            foreach (var line in LastLines(outcome.Output, 12))
                await log.WriteLineAsync($"    {line}").ConfigureAwait(false);
        }

        var verdict = failures == 0
            ? $"campagne : {hooks.Count} hook(s), tous verts"
            : $"campagne : {hooks.Count} hook(s), {failures} en echec";
        await log.WriteLineAsync(verdict).ConfigureAwait(false);
        return failures == 0 ? 0 : 1;
    }

    /// <summary>Picks the hooks by name, and refuses a name nobody knows.</summary>
    public static Result<IReadOnlyList<HookSpec>> Select(IEnumerable<string>? names)
    {
        var wanted = names?.Where(name => !string.IsNullOrWhiteSpace(name)).ToList();
        if (wanted is null || wanted.Count == 0)
            return Result<IReadOnlyList<HookSpec>>.Success(HookSpec.All);

        var chosen = new List<HookSpec>();
        foreach (var name in wanted)
        {
            var match = HookSpec.All.FirstOrDefault(hook =>
                string.Equals(hook.Name, name, StringComparison.OrdinalIgnoreCase));
            if (match is null)
                return Result<IReadOnlyList<HookSpec>>.Failure(
                    $"hook inconnu : '{name}' (connus : "
                    + string.Join(", ", HookSpec.All.Select(hook => hook.Name)) + ")");
            chosen.Add(match);
        }

        return Result<IReadOnlyList<HookSpec>>.Success(chosen);
    }

    private static IEnumerable<string> LastLines(string output, int count)
        => output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .TakeLast(count);
}

/// <summary>What a selection returns: the hooks, or the reason there are none.</summary>
public sealed record Result<T>(T? Value, string? Error)
{
    public bool IsSuccess => Error is null;

    public static Result<T> Success(T value) => new(value, null);

    public static Result<T> Failure(string error) => new(default, error);
}
