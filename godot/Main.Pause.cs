using Godot;
using Libert.Simulation.Sessions;

namespace Libert.Host;

// The host-side lifecycle controls. A system can pause a session for a grave
// event; the player must be able to explicitly resume it without resetting the
// systems or the simulation clock.
public partial class Main
{
    private void PollResumeKey()
    {
        var resumeDown = Input.IsPhysicalKeyPressed(Key.Space);
        if (resumeDown && !_resumeKeyWasDown
            && _session?.State == SessionState.Paused)
            RequestResume();
        _resumeKeyWasDown = resumeDown;
    }

    private void RequestResume()
    {
        if (_session is not { } session
            || session.State != SessionState.Paused
            || _resumePending)
            return;

        _resumePending = true;
        _ = ResumeSessionAsync(session);
    }

    private async Task ResumeSessionAsync(SessionCoordinator session)
    {
        try
        {
            var resumed = await ResumeSessionThroughCoordinatorAsync(session);
            if (resumed.IsSuccess)
            {
                Log("session : reprise demandée par le joueur");
                SetNotice("Simulation reprise.");
                return;
            }

            Log($"session : reprise refusée ({resumed.Error?.Code} - "
                + $"{resumed.Error?.Message})");
            SetNotice("Reprise impossible : voir le journal.");
        }
        catch (Exception exception)
        {
            Log($"session : exception pendant la reprise : {exception.Message}");
            SetNotice("Reprise impossible : voir le journal.");
        }
        finally
        {
            _resumePending = false;
        }
    }
}
