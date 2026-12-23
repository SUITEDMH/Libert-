using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="CharacterIdentity"/>: the stable key
/// "character.identity" and a strict reader that refuses any shape it does
/// not know.
/// </summary>
public sealed class CharacterIdentityCodec : IComponentCodec<CharacterIdentity>
{
    public ContentId Key { get; } = ContentId.Parse("character.identity");

    public string Write(CharacterIdentity component)
    {
        if (string.IsNullOrWhiteSpace(component.Name))
            throw new InvalidOperationException(
                "A character identity needs a non-empty name.");
        if (component.BornAt.Ticks < 0)
            throw new InvalidOperationException(
                "A character identity needs a birth instant that is not negative.");

        return new JsonObject
        {
            ["name"] = component.Name,
            ["bornAtTicks"] = component.BornAt.Ticks
        }.ToJsonString();
    }

    public Result<CharacterIdentity> Read(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return Invalid("The identity is not valid JSON.");
        }

        if (node is not JsonObject obj)
            return Invalid("The identity must be a JSON object.");
        if (obj["name"] is not JsonValue nameValue
            || !nameValue.TryGetValue<string>(out var name)
            || string.IsNullOrWhiteSpace(name))
            return Invalid("The identity needs a non-empty name.");
        if (obj["bornAtTicks"] is not JsonValue ticksValue
            || !ticksValue.TryGetValue<long>(out var ticks)
            || ticks < 0)
            return Invalid("The identity needs a valid birth instant.");

        // The factory stores trimmed names; keep the reader on the same rule.
        return Result<CharacterIdentity>.Success(
            new CharacterIdentity(name.Trim(), new SimulationInstant(ticks)));
    }

    private static Result<CharacterIdentity> Invalid(string message)
        => Result<CharacterIdentity>.Failure(
            new Error("character.identity_invalid", message, ErrorSeverity.Error));
}
