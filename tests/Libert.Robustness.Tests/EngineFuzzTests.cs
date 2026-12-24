using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.Robustness.Tests;

/// <summary>
/// Seeded chaos: a deterministic random operator sequence over the whole
/// engine (store, components, zones, appearance, factory, session ticks,
/// pause, save, restore) asserting after every step that nothing throws,
/// every refusal carries an error code, ticks never go backwards, and the
/// store stays countable. The same seed must produce the same outcome
/// trace twice, so any divergence is non-determinism.
/// </summary>
public sealed class EngineFuzzTests
{
    public static IEnumerable<object[]> Seeds =>
        new List<object[]> { new object[] { 1 }, new object[] { 42 },
            new object[] { 1337 }, new object[] { 20261224 } };

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task SeededFuzz_SameSeedTwice_SameTraceAndNoBrokenInvariant(
        int seed)
    {
        var first = await RunSequenceAsync((ulong)seed);
        var second = await RunSequenceAsync((ulong)seed);
        Assert.Equal(first, second);
    }

    private static async Task<List<string>> RunSequenceAsync(ulong seed)
    {
        var rng = new Random(unchecked((int)seed));
        var world = new TestWorld(seed: seed);
        await world.InitializeAsync();
        var trace = new List<string>();
        var liveIds = new List<EntityId>();
        long lastTick = -1;

        const int operations = 2000;
        for (var step = 0; step < operations; step++)
        {
            var outcome = await ExecuteAsync(
                rng.Next(16), rng, world, liveIds, step, seed, lastTick);
            trace.Add(outcome);

            if (outcome == "restore:ok")
            {
                // A restore rewinds to the save point: resync instead of
                // reading a legitimate rollback as non-determinism.
                lastTick = world.Session.LastCompletedTickIndex ?? lastTick;
            }
            else
            {
                var tick = world.Session.LastCompletedTickIndex;
                if (tick is { } current)
                {
                    Assert.True(current >= lastTick,
                        $"seed {seed} étape {step} : tick {current} < {lastTick}");
                    lastTick = current;
                }
            }

            Assert.True(Enum.IsDefined(world.Session.State),
                $"seed {seed} étape {step} : état {world.Session.State}");
        }

        // Store coherence after two thousand abuse steps.
        var all = world.Store.All();
        Assert.Equal(world.Store.Count, all.Length);
        Assert.Equal(all.Length, all.Distinct().Count());
        return trace;
    }

    private static async Task<string> ExecuteAsync(
        int op, Random rng, TestWorld world, List<EntityId> liveIds,
        int step, ulong seed, long lastTick)
    {
        try
        {
            return await ExecuteOpAsync(
                op, rng, world, liveIds, step, seed, lastTick);
        }
        catch (Exception exception)
            when (exception is not Xunit.Sdk.XunitException)
        {
            Assert.Fail(
                $"seed {seed} étape {step} op {op} : "
                + $"{exception.GetType().Name} : {exception.Message}");
            throw; // Unreachable, keeps the compiler about the return path.
        }
    }

    private static async Task<string> ExecuteOpAsync(
        int op, Random rng, TestWorld world, List<EntityId> liveIds,
        int step, ulong seed, long lastTick)
    {
        var store = world.Store;
        var anyId = liveIds.Count > 0
            ? liveIds[rng.Next(liveIds.Count)]
            : EntityId.New();

        switch (op)
        {
            case 0:
            {
                var created = store.Create();
                if (created.IsSuccess)
                    liveIds.Add(created.Value);
                return $"create:{Outcome(created)}";
            }
            case 1:
            {
                if (liveIds.Count == 0)
                    return "remove:empty";
                var index = rng.Next(liveIds.Count);
                var removed = store.Remove(liveIds[index]);
                if (removed.IsSuccess)
                    liveIds.RemoveAt(index);
                return $"remove:{Outcome(removed)}";
            }
            case 2:
            {
                var result = rng.Next(5) switch
                {
                    0 => store.Set(anyId, new Needs(
                        rng.Next(0, 101), rng.Next(0, 101))),
                    1 => store.Set(anyId, new Location(
                        new WorldPosition(
                            rng.Next(-200, 201), rng.Next(-200, 201)))),
                    2 => store.Set(anyId, new Walker(
                        new WorldPosition(
                            rng.Next(-200, 201), rng.Next(-200, 201)),
                        rng.NextInt64(0, Walker.MaxSpeedPerSecond + 1),
                        rng.NextInt64(0, 10_000))),
                    3 => store.Set(anyId, new VitalAttributes(rng.Next(0, 101))),
                    _ => Appearances.Set(store, anyId, Outfit,
                        Pick(rng, "red", "blue", "", "x", Huge(rng))),
                };
                return $"set:{Outcome(result)}";
            }
            case 3:
            {
                var result = rng.Next(4) switch
                {
                    0 => store.RemoveComponent<Needs>(anyId),
                    1 => store.RemoveComponent<Location>(anyId),
                    2 => store.RemoveComponent<Walker>(anyId),
                    _ => store.RemoveComponent<VitalAttributes>(anyId),
                };
                return $"removeComponent:{Outcome(result)}";
            }
            case 4:
            {
                var got = rng.Next(3) switch
                {
                    0 => store.Get<Needs>(anyId).IsSuccess,
                    1 => store.Get<Appearance>(anyId).IsSuccess,
                    _ => store.Get<Zone>(anyId).IsFailure,
                };
                return $"get:{got}";
            }
            case 5:
            {
                var count = rng.Next(3) switch
                {
                    0 => store.With<Needs>().Length,
                    1 => store.With<Walker>().Length,
                    _ => store.With<Zone>().Length,
                };
                Assert.True(count <= store.Count,
                    $"seed {seed} : With() {count} > Count {store.Count}");
                return $"with:{count}";
            }
            case 6:
            {
                var elapsed = TimeSpan.FromSeconds(rng.NextDouble() * 2);
                var update = world.Session.Update(elapsed);
                if (update.IsFailure
                    && string.IsNullOrEmpty(update.Error?.Code))
                    Assert.Fail($"seed {seed} étape {step} : Update sans code");
                return $"update:{Outcome(update)}";
            }
            case 7:
            {
                var bounds = new ZoneBounds(
                    rng.Next(-50, 51), rng.Next(-50, 51),
                    rng.Next(-50, 51), rng.Next(-50, 51));
                var parent = liveIds.Count > 0 && rng.Next(2) == 0
                    ? liveIds[rng.Next(liveIds.Count)]
                    : default;
                var created = Zones.Create(
                    store, $"fuzz.{rng.Next(1000)}", bounds, parent);
                return $"zone:{Outcome(created)}";
            }
            case 8:
            {
                var at = Zones.At(store, new WorldPosition(
                    rng.NextInt64(-1_000_000, 1_000_001),
                    rng.NextInt64(-1_000_000, 1_000_001)));
                if (at.IsFailure && string.IsNullOrEmpty(at.Error?.Code))
                    Assert.Fail($"seed {seed} étape {step} : At sans code");
                return $"at:{Outcome(at)}";
            }
            case 9:
            {
                var set = Appearances.Set(store, anyId, Outfit,
                    Pick(rng, "red", "", Huge(rng), "   ", "blue"));
                return $"appearance:{Outcome(set)}";
            }
            case 10:
            {
                ContentId.TryParse(Huge(rng), out _);
                ContentId.TryParse(Pick(
                    rng, "a..b", "UPPER", "", "ok.id"), out _);
                return "parse:ok";
            }
            case 11:
            {
                var created = CharacterFactory.Create(
                    store,
                    Pick(rng, "", "   ", "fuzz"),
                    new SimulationInstant(rng.NextInt64(-10, 11)),
                    rng.Next(-5, 106));
                return $"factory:{Outcome(created)}";
            }
            case 12:
            {
                if (step % 50 != 0)
                    return "save:skipped";
                var save = await world.Session.SaveAsync();
                if (save.IsSuccess)
                    Assert.NotNull(world.Writer.Last);
                return $"save:{Outcome(save)}";
            }
            case 13:
            {
                var result = rng.Next(2) == 0
                    ? await world.Session.PauseAsync()
                    : await world.Session.ResumeAsync();
                if (result.IsFailure
                    && string.IsNullOrEmpty(result.Error?.Code))
                    Assert.Fail($"seed {seed} étape {step} : pause sans code");
                return $"pause:{Outcome(result)}";
            }
            case 14:
            {
                if (step % 400 != 399)
                    return "restore:skipped";
                if (world.Writer.Last is null)
                    return "restore:no-capture"; // Saves can be refused in
                    // a faulted or stopped state: no capture, no restore.
                await world.RestoreFromLastCaptureAsync();
                return "restore:ok";
            }
            default:
            {
                var components = store.GetComponents(anyId);
                if (components.IsFailure
                    && string.IsNullOrEmpty(components.Error?.Code))
                    Assert.Fail($"seed {seed} étape {step} : components sans code");
                return $"components:{Outcome(components)}";
            }
        }
    }

    private static string Outcome(Result result)
        => result.IsSuccess ? "ok" : $"fail:{result.Error?.Code}";

    private static string Outcome<T>(Result<T> result)
        => result.IsSuccess ? "ok" : $"fail:{result.Error?.Code}";

    private static string Pick(Random rng, params string[] values)
        => values[rng.Next(values.Length)];

    private static string Huge(Random rng)
    {
        var length = rng.Next(0, 600);
        var buffer = new char[length];
        for (var i = 0; i < length; i++)
            buffer[i] = (char)('a' + rng.Next(26));
        return new string(buffer);
    }

    private static ContentId Outfit
        => ContentId.Parse("player.outfit");
}
