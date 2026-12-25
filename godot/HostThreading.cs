using Godot;
using Libert.Core.Threading;

namespace Libert.Host;

/// <summary>
/// Keeps every continuation on the engine's thread. The game awaits tasks that are
/// completed by pool threads (a save written in the background, the session
/// opening), and without a context installed those continuations resume on the pool
/// thread: the next call touching the scene then fails with "caller thread can't
/// call this function in this node".
/// </summary>
/// <remarks>
/// The context is installed before the first await of the startup and pumped from
/// the frame, so a continuation runs at the next frame at the latest. A slow frame
/// delays them, it never loses them.
/// </remarks>
public partial class Main
{
    private MainThreadContext? _mainThread;

    private void InstallMainThreadContext()
    {
        _mainThread = new MainThreadContext();
        SynchronizationContext.SetSynchronizationContext(_mainThread);
    }

    private void PumpMainThreadContext()
    {
        if (_mainThread is not { } context)
            return;

        context.Drain(exception => GD.PrintErr(
            $"[Libert] continuation en échec : {exception}"));
    }
}
