using Godot;
using Libert.World;

namespace Libert.Host;

public partial class Main
{
    /// <summary>
    /// Opt-in render benchmark. It measures frame medians, never duration
    /// assertions, and keeps culling constant while toggling only LOD.
    /// </summary>
    private async Task RunViewBenchmarkAsync()
    {
        // A view-only focus gives the benchmark both detail levels without
        // writing a Location component or changing the dynamic archive.
        _benchmarkFocusPoint = new WorldPosition(25, 25);
        try
        {
            await MeasureViewBenchmark("2D avec LOD", lodEnabled: true);
            await MeasureViewBenchmark("2D sans LOD", lodEnabled: false);

            TryEnterRoom();
            if (_room is null)
                throw new InvalidOperationException("La salle 3D ne s'est pas ouverte pour le benchmark.");
            await MeasureViewBenchmark("3D avec LOD", lodEnabled: true);
            await MeasureViewBenchmark("3D sans LOD", lodEnabled: false);

            _lodEnabled = true;
            Log("benchmark de rendu terminé");
            GetTree().Quit();
        }
        catch (Exception exception)
        {
            Log($"échec du benchmark de rendu : {exception}");
            GetTree().Quit(1);
        }
        finally
        {
            _benchmarkFocusPoint = null;
            _viewBenchmarkRunning = false;
        }
    }

    private async Task MeasureViewBenchmark(string label, bool lodEnabled)
    {
        _lodEnabled = lodEnabled;
        RefreshBenchmarkView();

        // Warm up node creation, mesh switches and Godot's frame pipeline.
        for (var frame = 0; frame < 10; frame++)
            await NextRenderedFrame();

        var samples = new List<double>(30);
        for (var frame = 0; frame < 30; frame++)
        {
            var started = Time.GetTicksUsec();
            await NextRenderedFrame();
            samples.Add((Time.GetTicksUsec() - started) / 1000d);
        }
        samples.Sort();
        var median = samples[samples.Count / 2];
        var visible = _room is null ? _visibleNpcs : _room.VisibleNpcCount;
        var detailed = _room is null
            ? _detailedNpcs + _detailedBushes
            : _room.DetailedNpcCount;
        Log($"benchmark rendu {label} : médiane={median:F3} ms, "
            + $"visibles={visible}, détaillés={detailed}");
    }

    private void RefreshBenchmarkView()
    {
        if (_room is null)
        {
            UpdateNpcVisuals();
            UpdateBushVisuals();
        }
        else
        {
            UpdateRoomNpcs();
        }
    }

    private async Task NextRenderedFrame()
    {
        if (DisplayServer.GetName() == "headless")
        {
            // Headless Godot does not emit FramePostDraw. ProcessFrame still
            // measures the host frame pipeline without hanging CI.
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            return;
        }
        await ToSignal(
            RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
