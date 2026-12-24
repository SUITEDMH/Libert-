using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.World;

namespace Libert.AI;

/// <summary>
/// Serialization contract of <see cref="Walker"/> under the stable key
/// "ai.walker". The reader re-checks the speed and the carry, so a tampered
/// save cannot carry arithmetic the system would run away with; the writer
/// refuses the same values for the same reason, now and not at restore.
/// </summary>
public sealed class WalkerCodec : IComponentCodec<Walker>
{
    public ContentId Key { get; } = ContentId.Parse("ai.walker");

    public string Write(Walker component)
    {
        if (component.SpeedPerSecond is <= 0 or > Walker.MaxSpeedPerSecond)
            throw new InvalidOperationException(
                $"A walker speed of {component.SpeedPerSecond} is out of range.");
        if (component.CarryUnitTicks is < 0 or >= TimeSpan.TicksPerSecond)
            throw new InvalidOperationException(
                $"A walker carry of {component.CarryUnitTicks} is out of range.");

        return new JsonObject
        {
            ["targetX"] = component.Target.X,
            ["targetY"] = component.Target.Y,
            ["speedPerSecond"] = component.SpeedPerSecond,
            ["carryUnitTicks"] = component.CarryUnitTicks
        }.ToJsonString();
    }

    public Result<Walker> Read(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException exception)
        {
            return Invalid(exception.Message);
        }

        if (node is not JsonObject obj)
            return Invalid("The walker must be a JSON object.");
        if (obj["targetX"] is not JsonValue targetXValue
            || !targetXValue.TryGetValue<long>(out var targetX))
            return Invalid("Target X must be a whole number.");
        if (obj["targetY"] is not JsonValue targetYValue
            || !targetYValue.TryGetValue<long>(out var targetY))
            return Invalid("Target Y must be a whole number.");
        if (obj["speedPerSecond"] is not JsonValue speedValue
            || !speedValue.TryGetValue<long>(out var speed)
            || speed is <= 0 or > Walker.MaxSpeedPerSecond)
            return Invalid(
                $"Speed must be between 1 and {Walker.MaxSpeedPerSecond}.");
        if (obj["carryUnitTicks"] is not JsonValue carryValue
            || !carryValue.TryGetValue<long>(out var carry)
            || carry is < 0 or >= TimeSpan.TicksPerSecond)
            return Invalid(
                $"Carry must be between 0 and {TimeSpan.TicksPerSecond - 1}.");

        return Result<Walker>.Success(
            new Walker(new WorldPosition(targetX, targetY), speed, carry));
    }

    private static Result<Walker> Invalid(string message)
        => Result<Walker>.Failure(new Error(
            "ai.walker_invalid", message, ErrorSeverity.Error));
}
