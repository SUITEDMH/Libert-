using Libert.AI;
using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using static Libert.Benchmarks.Program;

namespace Libert.Benchmarks;

/// <summary>
/// Measures the session and autonomous codecs changed by the persistence
/// hardening lot. These are local microbenchmarks, not timing assertions.
/// </summary>
internal static class SessionCodecBenchmarks
{
    private const string Id = "00000000-0000-0000-0000-000000000001";
    private const string ObjectiveJson =
        "{\"kind\":2,\"habitId\":\"npc.habit.wander\",\"target\":{\"x\":12,\"y\":-4},\"durationTicks\":4,\"remainingTicks\":3}";
    private const string StateJson =
        "{\"needs\":{\"hunger\":42,\"energy\":17},\"objective\":" + ObjectiveJson + "}";

    private static readonly (string Key, string Json)[] Payloads =
    [
        ("world.location", "{\"x\":1,\"y\":2}"),
        ("world.climate", "{\"season\":0,\"weather\":0}"),
        ("world.carried_by", $"{{\"carrier\":\"{Id}\"}}"),
        ("character.identity", "{\"name\":\"Ada\",\"bornAtTicks\":1}"),
        ("character.parentage", $"{{\"parents\":[{{\"parent\":\"{Id}\",\"kind\":0}}]}}"),
        ("family.name", "{\"name\":\"Dawn\"}"),
        ("character.family", $"{{\"family\":\"{Id}\",\"role\":0}}"),
        ("character.personality", "{\"traits\":[\"trait.calm\"]}"),
        ("ai.needs", "{\"hunger\":10,\"energy\":90}"),
        ("ai.walker", "{\"targetX\":1,\"targetY\":2,\"speedPerSecond\":3,\"carryUnitTicks\":4}"),
        ("ai.npc_objective_runtime", "{\"objective\":null,\"level\":0,\"pendingTicks\":0,\"engineRemainder\":0}"),
        ("world.zone", "{\"name\":\"Z\",\"minX\":0,\"minY\":0,\"maxX\":1,\"maxY\":1,\"parent\":null,\"blocksMovement\":false,\"terrain\":\"Plain\",\"worldUnitsPerCell\":1}"),
        ("world.region", "{\"name\":\"base\",\"minX\":0,\"minY\":0,\"maxX\":10,\"maxY\":10,\"parent\":null,\"zones\":[],\"simulation\":{\"lastCompletedInstantTicks\":0,\"randomState\":0}}"),
        ("character.appearance", "{\"features\":[{\"feature\":\"appearance.body\",\"value\":\"round\"}]}"),
        ("character.vitals", "{\"health\":80}"),
        ("character.skills", "{\"levels\":[{\"skill\":\"skill.farming\",\"level\":50}]}"),
        ("character.occupation", "{\"job\":\"job.farmer\"}"),
        ("family.succession", $"{{\"heir\":\"{Id}\",\"designatedAt\":1}}"),
    ];

    public static void Run()
    {
        var codecs = SessionCodecs.Build();
        Console.WriteLine("session and autonomous codecs (strict valid payloads)");
        foreach (var payload in Payloads)
        {
            if (!codecs.TryGetByKey(ContentId.Parse(payload.Key), out var codec))
                throw new InvalidOperationException($"Missing session codec '{payload.Key}'.");

            var initial = codec.Read(payload.Json);
            if (initial.IsFailure)
                throw new InvalidOperationException(
                    $"Benchmark payload for '{payload.Key}' is invalid: {initial.Error?.Message}");
            var written = codec.Write(initial.Value);
            var roundTrip = codec.Read(written);
            if (roundTrip.IsFailure)
                throw new InvalidOperationException(
                    $"Benchmark round-trip for '{payload.Key}' failed: {roundTrip.Error?.Message}");

            Measure(payload.Key, payload.Json, initial.Value, codec.Read, codec.Write);
        }

        var objectiveCodec = new NpcObjectiveCodec();
        var objective = objectiveCodec.Read(ObjectiveJson);
        if (objective.IsFailure)
            throw new InvalidOperationException(
                $"Benchmark objective payload is invalid: {objective.Error?.Message}");
        Measure("ai.npc_objective", ObjectiveJson,
            objective.Value, objectiveCodec.Read, objectiveCodec.Write);

        var stateCodec = new NpcObjectiveStateCodec();
        var state = stateCodec.Read(StateJson);
        if (state.IsFailure)
            throw new InvalidOperationException(
                $"Benchmark objective state payload is invalid: {state.Error?.Message}");
        Measure("ai.npc_objective_state", StateJson,
            state.Value, stateCodec.Read, stateCodec.Write);

        Console.WriteLine();
    }

    private static void Measure<T>(
        string key,
        string json,
        T value,
        Func<string, Result<T>> read,
        Func<T, string> write)
    {
        var readMedian = MedianOf(5_000, 100, () =>
        {
            var result = read(json);
            if (result.IsFailure)
                throw new InvalidOperationException(result.Error?.Message);
            _sink++;
        });
        var writeMedian = MedianOf(5_000, 100, () =>
            _sink += write(value).Length);

        Report($"  {key} read", readMedian, 1);
        Report($"  {key} write", writeMedian, 1);
    }
}
