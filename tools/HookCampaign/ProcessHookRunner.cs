using System.Diagnostics;

namespace Libert.Hooks;

/// <summary>
/// Runs a hook in its own Godot process, headless, and gives back its exit code and
/// the tail of its output. Every run gets <c>--no-saves</c>: a campaign must not
/// touch the player's saved game.
/// </summary>
public sealed class ProcessHookRunner(string executable, string projectPath) : IHookRunner
{
    public async Task<HookOutcome> RunAsync(
        HookSpec spec, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                WorkingDirectory = projectPath
            }
        };

        // The host reads OS.GetCmdlineUserArgs(), so the hook goes after "--".
        // Do not add --quit-after: a frame limit can end Godot with code 0 before
        // the hook reaches its verdict. The campaign timeout kills a hook that
        // forgets to quit instead.
        foreach (var argument in new[]
                 {
                     "--headless", "--path", projectPath, "--",
                     spec.Argument, "--no-saves"
                 })
            process.StartInfo.ArgumentList.Add(argument);

        process.Start();
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            return new HookOutcome(-1, TimedOut: true, await ReadTailAsync());
        }

        var text = await ReadTailAsync();
        return new HookOutcome(process.ExitCode, TimedOut: false, text);

        async Task<string> ReadTailAsync()
        {
            var standard = await output.ConfigureAwait(false);
            var failure = await errors.ConfigureAwait(false);
            return standard + failure;
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already gone: nothing to kill.
        }
    }
}
