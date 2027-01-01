using System.Collections.Immutable;
using Libert.AI;
using Libert.Characters;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class NpcCareerAndMigrationTests
{
    [Fact]
    public void Career_AwardsXpPerJobAndAutoAssignsOnlyAtThreshold()
    {
        var store = new EntityStore();
        var actor = store.Create().Value;
        var first = Id("test.job.first");
        var next = Id("test.job.next");
        Assert.True(store.Set(actor, new Occupation(first)).IsSuccess);
        Assert.True(store.Set(actor, SkillSet.Empty).IsSuccess);
        var job = new ContentJobDefinition(
            first, 1, null, null, XpGain: 1, XpThreshold: 2,
            NextJob: next, AutoAssign: true);

        var one = CareerProgression.CompleteWork(store, actor, job);
        Assert.True(one.IsSuccess, one.Error?.Message);
        Assert.Equal(1, one.Value.XpFor(first));
        Assert.Equal(first, store.Get<Occupation>(actor).Value.Job);
        Assert.Equal(0, CareerRules.Level(1, 2));

        var two = CareerProgression.CompleteWork(store, actor, job);
        Assert.True(two.IsSuccess, two.Error?.Message);
        Assert.Equal(2, two.Value.XpFor(first));
        Assert.Equal(1, CareerRules.Level(2, 2));
        Assert.Equal(next, store.Get<Occupation>(actor).Value.Job);
        Assert.Equal(2, store.Get<CareerProgress>(actor).Value.XpFor(first));
    }

    [Fact]
    public void Career_RequiredSkillIsCheckedWithoutPartialXp()
    {
        var store = new EntityStore();
        var actor = store.Create().Value;
        var jobId = Id("test.job.skilled");
        var skillId = Id("test.skill.fishing");
        Assert.True(store.Set(actor, new Occupation(jobId)).IsSuccess);
        Assert.True(store.Set(actor, new SkillSet(
            [new SkillLevel(skillId, 1)])).IsSuccess);
        var job = new ContentJobDefinition(
            jobId, 1, null, null, RequiredSkill: skillId, RequiredLevel: 2);

        var refused = CareerProgression.CompleteWork(store, actor, job);
        Assert.True(refused.IsFailure);
        Assert.Equal("career.requirements", refused.Error?.Code);
        Assert.True(store.Get<CareerProgress>(actor).IsFailure);

        Assert.True(store.Set(actor, new SkillSet(
            [new SkillLevel(skillId, 2)])).IsSuccess);
        Assert.True(CareerProgression.CompleteWork(store, actor, job).IsSuccess);
        Assert.Equal(1, store.Get<CareerProgress>(actor).Value.XpFor(jobId));
    }

    [Fact]
    public void CareerCodec_RoundTripsExperienceWithoutOccupationOrSkills()
    {
        var codec = new CareerProgressCodec();
        var progress = CareerProgress.Empty.AddExperience(Id("test.job.a"), 12).Value;
        progress = progress.AddExperience(Id("test.job.b"), 4).Value;
        var read = codec.Read(codec.Write(progress));
        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(progress.Experience.ToArray(), read.Value.Experience.ToArray());
        Assert.Equal(1, CareerRules.Level(12, 10));
        Assert.Equal(100, CareerRules.Level(10_000, 10));
    }

    [Fact]
    public void RestoreMigration_IsMarkedExplicitAndNeverTouchesPlayerOrExistingMemory()
    {
        var definition = Id("test.character.npc");
        var world = new WorldContentDefinitions(
            ImmutableArray<WorldScaleDefinition>.Empty,
            ImmutableArray<WorldZoneDefinition>.Empty,
            ImmutableArray<WorldRegionDefinition>.Empty)
        {
            Families =
            [
                new WorldFamilyDefinition(Id("test.family.a"), "A", [
                    new WorldCharacterDefinition(
                        definition, "NPC", FamilyRole.Member, new WorldPosition(0, 0), true)
                ])
            ]
        };
        var store = new EntityStore();
        var npc = store.Create(definition, 1).Value;
        var player = store.Create(definition, 1).Value;
        Assert.True(store.Set(player, new PlayerCharacter()).IsSuccess);
        var memory = NpcMemory.Empty.Append(Id("npc.habit.eat"), 7).Value;
        Assert.True(store.Set(npc, memory).IsSuccess);
        var capture = Capture() with
        {
            NpcSimulationVersion = 1,
            Systems =
            [
                new SystemStateCapture(Id("ai.npc_objectives"), 1, null, null, null)
            ]
        };

        var migrated = NpcObjectiveComposition.MigrateRestoredComponents(store, capture, world);
        Assert.True(migrated.IsSuccess, migrated.Error?.Message);
        Assert.True(store.Get<Needs>(npc).IsSuccess);
        Assert.True(store.Get<NpcObjectiveRuntimeState>(npc).IsSuccess);
        Assert.True(store.Get<NpcCanonicalSimulation>(npc).IsSuccess);
        Assert.True(store.Get<CareerProgress>(npc).IsSuccess);
        Assert.Equal(memory.Entries.ToArray(), store.Get<NpcMemory>(npc).Value.Entries.ToArray());
        Assert.True(store.Get<Needs>(player).IsFailure);
        Assert.True(store.Get<NpcObjectiveRuntimeState>(player).IsFailure);

        var memoryAfterMigration = store.Get<NpcMemory>(npc).Value;
        var needsAfterMigration = store.Get<Needs>(npc).Value;
        Assert.True(NpcObjectiveComposition.MigrateRestoredComponents(
            store, capture, world).IsSuccess);
        Assert.Equal(memoryAfterMigration.Entries.ToArray(),
            store.Get<NpcMemory>(npc).Value.Entries.ToArray());
        Assert.Equal(needsAfterMigration, store.Get<Needs>(npc).Value);
        Assert.True(store.Get<NpcObjectiveRuntimeState>(player).IsFailure);

        var legacyStore = new EntityStore();
        var legacyNpc = legacyStore.Create(definition, 1).Value;
        var legacy = Capture() with { NpcSimulationVersion = null };
        Assert.True(NpcObjectiveComposition.MigrateRestoredComponents(
            legacyStore, legacy, world).IsSuccess);
        Assert.True(legacyStore.Get<Needs>(legacyNpc).IsFailure);
        Assert.True(NpcObjectiveComposition.ShouldRegisterForCapture(capture));

        var unregisteredStore = new EntityStore();
        var unregisteredNpc = unregisteredStore.Create(definition, 1).Value;
        var unregisteredCapture = Capture() with
        {
            NpcSimulationVersion = SessionCapture.CurrentNpcSimulationVersion
        };
        Assert.True(NpcObjectiveComposition.MigrateRestoredComponents(
            unregisteredStore, unregisteredCapture, world).IsSuccess);
        Assert.True(unregisteredStore.Get<Needs>(unregisteredNpc).IsFailure);
    }

    private static SessionCapture Capture() => new(
        SessionId.New(), SnapshotKind.Manual, SessionState.Running,
        new SimulationInstant(120 * TimeSpan.TicksPerSecond), 0,
        new SimulationDuration(TimeSpan.TicksPerSecond), SimulationSpeed.Normal,
        new SimulationDuration(0), 0m);

    private static ContentId Id(string value) => ContentId.Parse(value);
}
