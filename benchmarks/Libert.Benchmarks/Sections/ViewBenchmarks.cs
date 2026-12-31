using System.Diagnostics;
using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.World;
using static Libert.Benchmarks.Program;

namespace Libert.Benchmarks;

    /// <summary>
    /// What the host does between two frames, engine side (ARCH-007 §3.3):
    /// deciding who stays on screen, and rebuilding the status lines. Both
    /// shapes are measured side by side, so the numbers say what the change
    /// bought instead of assuming it.
    /// </summary>
internal static class ViewBenchmarks
{
    public static void Run()
    {
    Console.WriteLine("Vue (travail hote par image, N PNJ, par PNJ)");
    foreach (var count in new[] { 100, 1_000, 10_000 })
    {
        var store = BuildCrowd(count, out var focus, out var campBounds,
            out var ids);
        AssertReadable(store, focus);
        var focusPoint = Interest.FocusPoint(store, focus)!.Value;

        Report($"  filtre, foyer relu par PNJ N={count,6}",
            MedianOf(50, 5, () =>
            {
                var visible = 0;
                foreach (var id in ids)
                {
                    var location = store.Get<Location>(id);
                    if (location.IsFailure)
                        continue;
                    if (!Interest.IsNear(store, focus,
                            location.Value.Position, 12))
                        continue;
                    visible++;
                }

                _sink += visible;
            }), count);

        Report($"  filtre, foyer lu une fois N={count,6}",
            MedianOf(50, 5, () =>
            {
                var visible = 0;
                foreach (var id in ids)
                {
                    var location = store.Get<Location>(id);
                    if (location.IsFailure)
                        continue;
                    if (!Interest.IsNear(focusPoint,
                            location.Value.Position, 12))
                        continue;
                    visible++;
                }

                _sink += visible;
            }), count);

        Report($"  salle, Zones.At par PNJ   N={count,6}",
            MedianOf(20, 3, () =>
            {
                var shown = 0;
                foreach (var id in ids)
                {
                    var location = store.Get<Location>(id);
                    if (location.IsFailure)
                        continue;
                    var zone = Zones.At(store, location.Value.Position);
                    if (!zone.IsSuccess || !campBounds.Contains(
                            location.Value.Position))
                        continue;
                    shown++;
                }

                _sink += shown;
            }), count);

        Report($"  salle, bornes du camp     N={count,6}",
            MedianOf(50, 5, () =>
            {
                var shown = 0;
                foreach (var id in ids)
                {
                    var location = store.Get<Location>(id);
                    if (location.IsFailure)
                        continue;
                    if (!campBounds.Contains(location.Value.Position))
                        continue;
                    shown++;
                }

                _sink += shown;
            }), count);

        Report($"  LOD/culling, foyer lu une fois N={count,6}",
            MedianOf(50, 5, () =>
            {
                var visible = 0;
                var detailed = 0;
                foreach (var id in ids)
                {
                    var location = store.Get<Location>(id);
                    if (location.IsFailure)
                        continue;
                    var position = location.Value.Position;
                    if (!PresentationDetailRules.IsVisible(focusPoint, position, 12))
                        continue;
                    visible++;
                    if (PresentationDetailRules.For(focusPoint, position, 6)
                        == PresentationDetail.Detailed)
                    {
                        detailed++;
                    }
                }

                _sink += visible + detailed;
            }), count);
    }

    var hudStore = BuildCrowd(1_000, out var hudFocus, out _, out _);
    AssertReadable(hudStore, hudFocus);
    Report("  HUD, panneau complet      ",
        MedianOf(200, 20, () => _sink += HudText(hudStore, hudFocus).Length), 1);

    Console.WriteLine();
    }
}
