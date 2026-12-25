using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// Serialization contract of <see cref="Climate"/> under the stable key
/// "world.climate". The reader re-checks the rules: both values defined.
/// </summary>
public sealed class ClimateCodec : IComponentCodec<Climate>
{
    public ContentId Key { get; } = ContentId.Parse("world.climate");

    public string Write(Climate component)
    {
        if (!Enum.IsDefined(component.Season)
            || !Enum.IsDefined(component.Weather))
            throw new InvalidOperationException(
                "The climate breaks the world rules.");

        return new JsonObject
        {
            ["season"] = (byte)component.Season,
            ["weather"] = (byte)component.Weather
        }.ToJsonString();
    }

    public Result<Climate> Read(string json)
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
            return Invalid("A climate must be a JSON object.");
        if (obj["season"] is not JsonValue seasonValue
            || !seasonValue.TryGetValue<byte>(out var seasonByte)
            || !Enum.IsDefined(typeof(Season), seasonByte)
            || obj["weather"] is not JsonValue weatherValue
            || !weatherValue.TryGetValue<byte>(out var weatherByte)
            || !Enum.IsDefined(typeof(WeatherKind), weatherByte))
            return Invalid("A climate needs a defined season and weather.");

        return Result<Climate>.Success(new Climate(
            (Season)seasonByte, (WeatherKind)weatherByte));
    }

    private static Result<Climate> Invalid(string message)
        => Result<Climate>.Failure(
            new Error("world.climate_invalid", message, ErrorSeverity.Error));
}
