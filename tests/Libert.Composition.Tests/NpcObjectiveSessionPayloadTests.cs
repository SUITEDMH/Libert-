using Libert.AI;
using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class NpcObjectiveSessionPayloadTests
{
    [Fact]
    public void JsonPayload_RoundTripsAndRestoresTheRuntimeObjectiveComponent()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        var runtime = new NpcObjectiveRuntimeState(
            NpcObjectiveRules.NeedsObjective(NpcObjectiveKind.Rest),
            NpcSimulationLevel.Intermediate, PendingTicks: 3, EngineRemainder: 17);
        Assert.True(store.Set(id, new Needs(42, 17)).IsSuccess);
        Assert.True(store.Set(id, runtime).IsSuccess);
        var entitySystem = new EntityStoreSystem(store, SessionCodecs.Build());
        var entityState = entitySystem.CaptureState();
        Assert.NotNull(entityState);

        var capture = new SessionCapture(
            SessionId.New(), SnapshotKind.Manual, SessionState.Running,
            new SimulationInstant(123), 0,
            new SimulationDuration(TimeSpan.TicksPerSecond), SimulationSpeed.Normal,
            new SimulationDuration(0), 0m)
        {
            Systems =
            [
                new SystemStateCapture(
                    ContentId.Parse("simulation.entities"), 1, entityState, null, null)
            ]
        };

        var json = SessionCapturePayload.ToJson(capture);
        var read = SessionCapturePayload.FromJson(json);
        Assert.True(read.IsSuccess, read.Error?.Message);
        var capturedState = read.Value.Systems.Single().State;
        Assert.Contains("ai.npc_objective_runtime", capturedState);

        var restoredStore = new EntityStore();
        var restoredSystem = new EntityStoreSystem(
            restoredStore, SessionCodecs.Build());
        Assert.True(restoredSystem.RestoreState(capturedState).IsSuccess);
        Assert.Equal(new Needs(42, 17), restoredStore.Get<Needs>(id).Value);
        Assert.Equal(runtime,
            restoredStore.Get<NpcObjectiveRuntimeState>(id).Value);
    }
}
