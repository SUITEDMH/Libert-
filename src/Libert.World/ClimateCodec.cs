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
        ArgumentNullException.ThrowIfNull(component);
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The climate is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["season", "weather"])
                || !ComponentCodecJson.TryGetByte(root, "season", out var seasonByte)
                || !Enum.IsDefined(typeof(Season), seasonByte)
                || !ComponentCodecJson.TryGetByte(root, "weather", out var weatherByte)
                || !Enum.IsDefined(typeof(WeatherKind), weatherByte))
                return Invalid("A climate needs a defined season and weather.");

            return Result<Climate>.Success(new Climate(
                (Season)seasonByte, (WeatherKind)weatherByte));
        }
    }

    private static Result<Climate> Invalid(string message)
        => Result<Climate>.Failure(
            new Error("world.climate_invalid", message, ErrorSeverity.Error));
}
