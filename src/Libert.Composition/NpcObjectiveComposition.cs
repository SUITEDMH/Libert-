using Libert.AI;
using Libert.Characters;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Sessions;

namespace Libert.Composition;

/// <summary>Composition and explicit migration rules for the NPC runtime.</summary>
public static class NpcObjectiveComposition
{
    public const int CurrentNpcSimulationVersion =
        SessionCapture.CurrentNpcSimulationVersion;
    private static readonly ContentId ObjectiveSystemId =
        ContentId.Parse("ai.npc_objectives");

    /// <summary>
    /// Decides whether the host should register the objective system. A capture
    /// that already contains it must be restored with it. A marked capture that
    /// deliberately omits it stays without it; only the legacy, unmarked shape
    /// keeps the historical opt-in fallback.
    /// </summary>
    public static bool ShouldRegisterForCapture(SessionCapture? capture)
    {
        if (capture is null)
            return true;
        if (capture.NpcSimulationVersion is { } version
            && version != CurrentNpcSimulationVersion)
            return false;

        var hasObjectives = capture.Systems.Any(entry =>
            entry.SystemId == ObjectiveSystemId);
        if (hasObjectives)
            return true;
        return capture.NpcSimulationVersion is null && capture.ContentVersions is null;
    }

    /// <summary>
    /// Adds missing SYS-NPC components to social NPCs of a marked capture.
    /// Existing components are never replaced. Unmarked/legacy captures and
    /// entities outside the materialized social world are left untouched.
    /// </summary>
    public static Result MigrateRestoredComponents(
        EntityStore store,
        SessionCapture? capture,
        WorldContentDefinitions? world)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (capture?.NpcSimulationVersion != CurrentNpcSimulationVersion || world is null
            || !capture.Systems.Any(entry => entry.SystemId == ObjectiveSystemId))
            return Result.Success();

        var socialDefinitions = new HashSet<ContentId>();
        foreach (var family in world.Families.IsDefaultOrEmpty
                     ? System.Collections.Immutable.ImmutableArray<WorldFamilyDefinition>.Empty
                     : world.Families)
        {
            foreach (var member in family.Members.IsDefaultOrEmpty
                         ? System.Collections.Immutable.ImmutableArray<WorldCharacterDefinition>.Empty
                         : family.Members)
                socialDefinitions.Add(member.Id);
        }

        var scaled = (Int128)capture.Instant.Ticks * NpcSimulationCadence.TicksPerSecond;
        var logicalTicks = scaled / TimeSpan.TicksPerSecond;
        if (logicalTicks > long.MaxValue)
            return Failure("ai.npc_canonical_clock_overflow", "The restored NPC clock is too large.");

        foreach (var id in store.All())
        {
            var info = store.GetEntity(id);
            if (info.IsFailure)
                return Result.Failure(info.Error!);
            if (info.Value.DefinitionId is not { } definition
                || !socialDefinitions.Contains(definition))
                continue;
            var activated = ActivateSocialNpc(store, id, (long)logicalTicks);
            if (activated.IsFailure)
                return activated;
        }
        return Result.Success();
    }

    /// <summary>Idempotent activation for one materialized social NPC.</summary>
    public static Result ActivateSocialNpc(
        EntityStore store,
        EntityId npc,
        long logicalTicks = 0)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (logicalTicks < 0)
            return Failure("ai.npc_canonical_clock_invalid", "The canonical NPC clock cannot be negative.");
        if (!store.Contains(npc))
            return Failure("entity.unknown", $"Entity '{npc}' does not exist.");

        var player = store.Get<PlayerCharacter>(npc);
        if (player.IsSuccess)
            return Result.Success(); // The player never receives NPC objectives.
        if (player.Error?.Code != "entity.component_missing")
            return Result.Failure(player.Error!);

        var result = Ensure(store, npc, Needs.Fresh)
            ?? Ensure(store, npc, NpcObjectiveRuntimeState.Create(NpcSimulationLevel.Detailed))
            ?? Ensure(store, npc, NpcMemory.Empty)
            ?? Ensure(store, npc, CareerProgress.Empty)
            ?? Ensure(store, npc, NpcCanonicalSimulation.Create(logicalTicks));
        return result ?? Result.Success();
    }

    private static Result? Ensure<TComponent>(
        EntityStore store, EntityId id, TComponent component)
        where TComponent : IEntityComponent
    {
        var existing = store.Get<TComponent>(id);
        if (existing.IsSuccess)
            return null;
        if (existing.Error?.Code != "entity.component_missing")
            return Result.Failure(existing.Error!);
        var added = store.Add(id, component);
        return added.IsFailure ? added : null;
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
