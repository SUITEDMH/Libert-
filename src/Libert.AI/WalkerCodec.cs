using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.World;

namespace Libert.AI;

/// <summary>
/// Serialization contract of <see cref="Walker"/> under the stable key
/// "ai.walker". The strict reader re-checks the speed and the carry and
/// refuses duplicate or unknown fields before the simulation uses them.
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The walker is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Invalid("The walker must be a JSON object.");

            // Read the closed schema in one pass. Besides avoiding four
            // TryGetProperty lookups, the bit mask rejects duplicate names
            // even when another required field is missing.
            long targetX = 0, targetY = 0, speed = 0, carry = 0;
            var seen = 0;
            var count = 0;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (count > 4)
                    return Invalid("The walker contains an unknown or duplicate field.");

                switch (property.Name)
                {
                    case "targetX":
                        if ((seen & 1) != 0 || !TryInt64(property.Value, out targetX))
                            return Invalid("Target X must be one whole number.");
                        seen |= 1;
                        break;
                    case "targetY":
                        if ((seen & 2) != 0 || !TryInt64(property.Value, out targetY))
                            return Invalid("Target Y must be one whole number.");
                        seen |= 2;
                        break;
                    case "speedPerSecond":
                        if ((seen & 4) != 0 || !TryInt64(property.Value, out speed))
                            return Invalid("Speed must be one whole number.");
                        seen |= 4;
                        break;
                    case "carryUnitTicks":
                        if ((seen & 8) != 0 || !TryInt64(property.Value, out carry))
                            return Invalid("Carry must be one whole number.");
                        seen |= 8;
                        break;
                    default:
                        return Invalid("The walker contains an unknown field.");
                }
            }

            if (seen != 15 || count != 4
                || speed is <= 0 or > Walker.MaxSpeedPerSecond
                || carry is < 0 or >= TimeSpan.TicksPerSecond)
                return Invalid("The walker contains an invalid or incomplete field set.");

            return Result<Walker>.Success(
                new Walker(new WorldPosition(targetX, targetY), speed, carry));
        }
    }

    private static bool TryInt64(JsonElement value, out long result)
    {
        result = default;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out result);
    }

    private static Result<Walker> Invalid(string message)
        => Result<Walker>.Failure(new Error(
            "ai.walker_invalid", message, ErrorSeverity.Error));
}
