using System.Text.Json;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="PlayerCharacter"/> under the stable key
/// "character.player". The marker is deliberately a value, not a name: saving and
/// restoring it preserves the identity even when two characters share a name.
/// </summary>
public sealed class PlayerCharacterCodec : IComponentCodec<PlayerCharacter>
{
    public ContentId Key { get; } = ContentId.Parse("character.player");

    public string Write(PlayerCharacter component)
        => "{\"player\":true}";

    public Result<PlayerCharacter> Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json,
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.EnumerateObject().Count() != 1
                || !root.TryGetProperty("player", out var player)
                || player.ValueKind != JsonValueKind.True)
            {
                return Invalid("The player marker must contain only 'player': true.");
            }

            return Result<PlayerCharacter>.Success(new PlayerCharacter());
        }
        catch (Exception exception) when (exception is JsonException
            or InvalidOperationException or ArgumentException)
        {
            return Invalid(exception.Message);
        }
    }

    private static Result<PlayerCharacter> Invalid(string message)
        => Result<PlayerCharacter>.Failure(new Error(
            "character.player_invalid", message, ErrorSeverity.Error));
}
