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
        ArgumentNullException.ThrowIfNull(component);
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The identity is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["name", "bornAtTicks"])
                || !ComponentCodecJson.TryGetString(root, "name", out var name)
                || string.IsNullOrWhiteSpace(name)
                || !ComponentCodecJson.TryGetInt64(root, "bornAtTicks", out var ticks)
                || ticks < 0)
                return Invalid("The identity needs a non-empty name and a valid birth instant.");

            // The factory stores trimmed names; keep the reader on the same rule.
            return Result<CharacterIdentity>.Success(
                new CharacterIdentity(name.Trim(), new SimulationInstant(ticks)));
        }
    }

    private static Result<CharacterIdentity> Invalid(string message)
        => Result<CharacterIdentity>.Failure(
            new Error("character.identity_invalid", message, ErrorSeverity.Error));
}
