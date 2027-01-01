using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Randomness;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition;

/// <summary>
/// JSON form of a <see cref="SessionCapture" /> for a snapshot payload.
/// It carries the capture metadata and the state of every system, which is
/// enough to restore a session in a new context.
/// Property names are part of the payload format and must not change.
/// </summary>
public sealed record SessionCapturePayload(
    Guid SessionId,
    string Kind,
    string State,
    long SimulationInstantTicks,
    long? LastCompletedTickIndex,
    long StepTicks,
    decimal SpeedFactor,
    long PendingDurationTicks,
    decimal PendingFractionalTicks)
{
    /// <summary>Serializes a capture. The caller must have validated it.</summary>
    public static string ToJson(SessionCapture capture)
    {
        var document = new JsonObject
        {
            ["sessionId"] = capture.SessionId.Value.ToString("D"),
            ["kind"] = capture.Kind.ToString(),
            ["state"] = capture.State.ToString(),
            ["simulationInstantTicks"] = capture.Instant.Ticks,
            ["lastCompletedTickIndex"] = capture.LastCompletedTickIndex is { } index
                ? JsonValue.Create(index)
                : null,
            ["stepTicks"] = capture.Step.Ticks,
            ["speedFactor"] = capture.Speed.Factor,
            ["pendingDurationTicks"] = capture.PendingDuration.Ticks,
            ["pendingFractionalTicks"] = capture.PendingFractionalTicks,
            ["systems"] = new JsonArray(capture.Systems
                .Select(system => (JsonNode?)new JsonObject
                {
                    ["systemId"] = system.SystemId.Value,
                    ["contractVersion"] = system.ContractVersion,
                    ["state"] = system.State is { } state
                        ? JsonValue.Create(state)
                        : null,
                    ["nextDueTicks"] = system.NextDue is { } due
                        ? JsonValue.Create(due.Ticks)
                        : null,
                    ["handledUntilTicks"] = system.HandledUntil is { } handled
                        ? JsonValue.Create(handled.Ticks)
                        : null,
                    ["lifecycle"] = system.Lifecycle is { } lifecycle
                        ? JsonValue.Create(lifecycle.ToString())
                        : null
                }).ToArray()),
            ["randomness"] = capture.Randomness is { } randomness
                ? new JsonObject
                {
                    ["sessionSeed"] = randomness.SessionSeed,
                    ["streams"] = new JsonArray(randomness.Streams
                        .Select(stream => (JsonNode?)new JsonObject
                        {
                            ["streamId"] = stream.StreamId.Value,
                            ["algorithm"] = stream.Algorithm,
                            ["algorithmVersion"] = stream.AlgorithmVersion,
                            ["state0"] = stream.State0,
                            ["state1"] = stream.State1,
                            ["state2"] = stream.State2,
                            ["state3"] = stream.State3
                        }).ToArray())
                }
                : null
        };

        // Only an explicitly marked session writes this envelope field. An
        // unmarked legacy capture remains unmarked when it is saved again.
        if (capture.NpcSimulationVersion is { } npcSimulationVersion)
        {
            if (npcSimulationVersion <= 0)
                throw new InvalidOperationException(
                    "The NPC simulation marker must be a positive integer.");
            document["npcSimulationVersion"] = npcSimulationVersion;
        }

        if (capture.ContentVersions is { } contentVersions)
        {
            document["contentVersions"] = new JsonArray(contentVersions
                .OrderBy(pair => pair.Key.Value, StringComparer.Ordinal)
                .Select(pair => (JsonNode?)new JsonObject
                {
                    ["id"] = pair.Key.Value,
                    ["version"] = pair.Value
                }).ToArray());
        }

        return document.ToJsonString();
    }

    /// <summary>
    /// Reads a payload back into a capture, rejecting anything that was not
    /// written as a capture payload: unknown fields, missing fields, wrong
    /// types, unknown enum names or out-of-range values.
    /// </summary>
    public static Result<SessionCapture> FromJson(string payloadJson)
    {
        try
        {
            using var document = JsonDocument.Parse(payloadJson,
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return Failure("The capture payload must be a JSON object.");

            var expectedFields = new HashSet<string>
            {
                "sessionId", "kind", "state", "simulationInstantTicks",
                "lastCompletedTickIndex", "stepTicks", "speedFactor",
                "pendingDurationTicks", "pendingFractionalTicks", "systems",
                "randomness"
            };
            var contentVersionsSeen = false;
            var npcSimulationVersionSeen = false;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name == "contentVersions")
                {
                    if (contentVersionsSeen)
                        return Failure("Capture payload field 'contentVersions' appears twice.");
                    contentVersionsSeen = true;
                    continue;
                }
                if (property.Name == "npcSimulationVersion")
                {
                    if (npcSimulationVersionSeen)
                        return Failure("Capture payload field 'npcSimulationVersion' appears twice.");
                    npcSimulationVersionSeen = true;
                    continue;
                }
                if (!expectedFields.Remove(property.Name))
                    return Failure($"Unknown capture payload field '{property.Name}'.");
            }

            if (expectedFields.Count > 0)
                return Failure($"Capture payload is missing field '{expectedFields.First()}'.");

            var root = document.RootElement;
            ImmutableDictionary<ContentId, int>? contentVersions = null;
            if (root.TryGetProperty("contentVersions", out var versionsElement))
            {
                if (versionsElement.ValueKind != JsonValueKind.Array)
                    return Failure("Capture payload field 'contentVersions' must be an array.");

                var versions = ImmutableDictionary.CreateBuilder<ContentId, int>();
                foreach (var element in versionsElement.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.Object)
                        return Failure("Each content version must be a JSON object.");

                    var fields = new HashSet<string> { "id", "version" };
                    foreach (var property in element.EnumerateObject())
                    {
                        if (!fields.Remove(property.Name))
                            return Failure($"Unknown content version field '{property.Name}'.");
                    }
                    if (fields.Count > 0)
                        return Failure($"Content version is missing '{fields.First()}'.");

                    if (!ContentId.TryParse(GetString(element, "id"), out var contentId))
                        return Failure("A content version has an invalid content ID.");
                    var version = element.GetProperty("version").GetInt32();
                    if (version <= 0 || !versions.TryAdd(contentId, version))
                        return Failure("Content versions must be positive and unique.");
                }
                contentVersions = versions.ToImmutable();
            }

            int? npcSimulationVersion = null;
            if (root.TryGetProperty("npcSimulationVersion", out var migrationElement))
            {
                if (migrationElement.ValueKind != JsonValueKind.Number
                    || !migrationElement.TryGetInt32(out var migrationVersion)
                    || migrationVersion <= 0)
                    return Failure("Capture payload field 'npcSimulationVersion' must be a positive integer.");
                npcSimulationVersion = migrationVersion;
            }
            if (!Guid.TryParseExact(GetString(root, "sessionId"), "D", out var sessionId))
                return Failure("Capture payload has an invalid session ID.");
            if (!TryParseEnum(root, "kind", out SnapshotKind kind))
                return Failure("Capture payload has an unknown snapshot kind.");
            if (!TryParseEnum(root, "state", out SessionState state))
                return Failure("Capture payload has an unknown session state.");

            var instantTicks = GetInt64(root, "simulationInstantTicks");
            long? lastCompletedTickIndex =
                root.GetProperty("lastCompletedTickIndex").ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.Number => GetInt64(root, "lastCompletedTickIndex"),
                    _ => throw new FormatException(
                        "lastCompletedTickIndex must be a number or null.")
                };
            var stepTicks = GetInt64(root, "stepTicks");
            var speedFactor = GetDecimal(root, "speedFactor");
            var pendingDurationTicks = GetInt64(root, "pendingDurationTicks");
            var pendingFractionalTicks = GetDecimal(root, "pendingFractionalTicks");

            if (instantTicks < 0 || lastCompletedTickIndex < 0
                || lastCompletedTickIndex == long.MaxValue || stepTicks <= 0 ||
                speedFactor < 0m || pendingDurationTicks < 0 ||
                pendingFractionalTicks < 0m || pendingFractionalTicks >= 1m ||
                pendingDurationTicks + pendingFractionalTicks
                    > long.MaxValue - instantTicks)
            {
                return Failure("Capture payload contains out-of-range values.");
            }

            var systemsElement = root.GetProperty("systems");
            if (systemsElement.ValueKind != JsonValueKind.Array)
                return Failure("Capture payload field 'systems' must be an array.");

            var systems = ImmutableArray.CreateBuilder<SystemStateCapture>();
            var seenSystems = new HashSet<ContentId>();
            foreach (var element in systemsElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                    return Failure("Each system entry must be a JSON object.");

                // 'lifecycle' is optional: a capture written before it existed
                // reads back as unknown, which the restore takes as "leave the
                // system alone".
                var systemFields = new HashSet<string>
                {
                    "systemId", "contractVersion", "state",
                    "nextDueTicks", "handledUntilTicks"
                };
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Name == "lifecycle")
                        continue;
                    if (!systemFields.Remove(property.Name))
                        return Failure($"Unknown system field '{property.Name}'.");
                }
                if (systemFields.Count > 0)
                    return Failure($"System entry is missing '{systemFields.First()}'.");

                if (!ContentId.TryParse(GetString(element, "systemId"), out var systemId))
                    return Failure("A system entry has an invalid system ID.");
                if (!seenSystems.Add(systemId))
                    return Failure($"System '{systemId}' appears twice in the capture.");

                var contractVersion = element.GetProperty("contractVersion").GetInt32();
                string? systemState = element.GetProperty("state").ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.String => GetString(element, "state"),
                    _ => throw new FormatException("A system state must be a string or null.")
                };
                var nextDueTicks = GetNullableInt64(element, "nextDueTicks");
                var handledUntilTicks = GetNullableInt64(element, "handledUntilTicks");

                if (contractVersion <= 0 || nextDueTicks < 0 || handledUntilTicks < 0
                    || (systemState is not null && string.IsNullOrWhiteSpace(systemState)))
                    return Failure("Capture payload contains out-of-range values.");

                systems.Add(new SystemStateCapture(
                    systemId,
                    contractVersion,
                    systemState,
                    nextDueTicks is { } due ? new SimulationInstant(due) : null,
                    handledUntilTicks is { } handled
                        ? new SimulationInstant(handled)
                        : null)
                {
                    Lifecycle = GetNullableLifecycle(element)
                });
            }

            RandomnessCapture? randomness = null;
            var randomnessElement = root.GetProperty("randomness");
            if (randomnessElement.ValueKind == JsonValueKind.Object)
            {
                var randomnessFields = new HashSet<string> { "sessionSeed", "streams" };
                foreach (var property in randomnessElement.EnumerateObject())
                {
                    if (!randomnessFields.Remove(property.Name))
                        return Failure($"Unknown randomness field '{property.Name}'.");
                }
                if (randomnessFields.Count > 0)
                    return Failure($"Randomness is missing '{randomnessFields.First()}'.");

                var seedElement = randomnessElement.GetProperty("sessionSeed");
                if (seedElement.ValueKind != JsonValueKind.Number)
                    return Failure("Capture payload field 'sessionSeed' must be a number.");

                var streamsElement = randomnessElement.GetProperty("streams");
                if (streamsElement.ValueKind != JsonValueKind.Array)
                    return Failure("Capture payload field 'streams' must be an array.");

                var streams = ImmutableArray.CreateBuilder<RandomStateCapture>();
                var seenStreams = new HashSet<ContentId>();
                foreach (var element in streamsElement.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.Object)
                        return Failure("Each random stream must be a JSON object.");

                    var streamFields = new HashSet<string>
                    {
                        "streamId", "algorithm", "algorithmVersion",
                        "state0", "state1", "state2", "state3"
                    };
                    foreach (var property in element.EnumerateObject())
                    {
                        if (!streamFields.Remove(property.Name))
                            return Failure($"Unknown random stream field '{property.Name}'.");
                    }
                    if (streamFields.Count > 0)
                        return Failure($"Random stream is missing '{streamFields.First()}'.");

                    if (!ContentId.TryParse(GetString(element, "streamId"), out var streamId))
                        return Failure("A random stream has an invalid stream ID.");
                    if (!seenStreams.Add(streamId))
                        return Failure($"Random stream '{streamId}' appears twice.");

                    var algorithm = GetString(element, "algorithm");
                    var algorithmVersion = element.GetProperty("algorithmVersion").GetInt32();
                    if (algorithm.Length == 0 || algorithmVersion <= 0)
                        return Failure("Capture payload contains out-of-range values.");

                    streams.Add(new RandomStateCapture(
                        streamId, algorithm, algorithmVersion,
                        element.GetProperty("state0").GetUInt64(),
                        element.GetProperty("state1").GetUInt64(),
                        element.GetProperty("state2").GetUInt64(),
                        element.GetProperty("state3").GetUInt64()));
                }

                randomness = new RandomnessCapture(seedElement.GetUInt64(), streams.ToImmutable());
            }
            else if (randomnessElement.ValueKind != JsonValueKind.Null)
            {
                return Failure("Capture payload field 'randomness' must be an object or null.");
            }

            return Result<SessionCapture>.Success(new SessionCapture(
                new SessionId(sessionId),
                kind,
                state,
                new SimulationInstant(instantTicks),
                lastCompletedTickIndex,
                new SimulationDuration(stepTicks),
                new SimulationSpeed(speedFactor),
                new SimulationDuration(pendingDurationTicks),
                pendingFractionalTicks)
            {
                Systems = systems.ToImmutable(),
                Randomness = randomness,
                ContentVersions = contentVersions,
                NpcSimulationVersion = npcSimulationVersion
            });
        }
        catch (Exception exception) when (
            exception is JsonException or FormatException or InvalidOperationException
                or ArgumentException or OverflowException)
        {
            return Result<SessionCapture>.Failure(Error.FromException(
                "composition.invalid_capture_payload",
                "The capture payload is not valid", ErrorSeverity.Error, exception));
        }
    }

    private static bool TryParseEnum<TEnum>(JsonElement root, string name, out TEnum value)
        where TEnum : struct, Enum
    {
        value = default;
        return Enum.TryParse(GetString(root, name), ignoreCase: false, out value)
            && Enum.IsDefined(value);
    }

    private static string GetString(JsonElement root, string name)
        => root.GetProperty(name).GetString()
            ?? throw new FormatException($"Capture payload field '{name}' must be a string.");

    private static long GetInt64(JsonElement root, string name)
        => root.GetProperty(name).GetInt64();

    private static long? GetNullableInt64(JsonElement root, string name)
        => root.GetProperty(name).ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.Number => root.GetProperty(name).GetInt64(),
            _ => throw new FormatException(
                $"Capture payload field '{name}' must be a number or null.")
        };

    private static decimal GetDecimal(JsonElement root, string name)
        => root.GetProperty(name).GetDecimal();

    /// <summary>
    /// Lifecycle of one captured system, null when the payload predates it.
    /// Only the states a running session can be in between two ticks are read:
    /// anything else is a payload that was not written by this build.
    /// </summary>
    private static SystemLifecycleState? GetNullableLifecycle(JsonElement entry)
    {
        if (!entry.TryGetProperty("lifecycle", out var element)
            || element.ValueKind == JsonValueKind.Null)
            return null;

        if (element.ValueKind != JsonValueKind.String)
            throw new FormatException("A system lifecycle must be a string or null.");

        var text = element.GetString();
        if (!Enum.TryParse<SystemLifecycleState>(text, ignoreCase: false, out var lifecycle)
            || !Enum.IsDefined(lifecycle))
            throw new FormatException($"Unknown system lifecycle '{text}'.");

        if (lifecycle is not (SystemLifecycleState.Active
            or SystemLifecycleState.Disabled
            or SystemLifecycleState.Faulted))
            throw new FormatException($"System lifecycle '{lifecycle}' cannot be saved.");

        return lifecycle;
    }

    private static Result<SessionCapture> Failure(string message)
        => Result<SessionCapture>.Failure(new Error(
            "composition.invalid_capture_payload", message, ErrorSeverity.Error));
}
