using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="Occupation"/> under the stable
/// key "character.occupation". The reader re-checks the rules: a
/// non-empty job id.
/// </summary>
public sealed class OccupationCodec : IComponentCodec<Occupation>
{
    public ContentId Key { get; } = ContentId.Parse("character.occupation");

    public string Write(Occupation component)
    {
        if (string.IsNullOrWhiteSpace(component.Job.Value))
            throw new InvalidOperationException(
                "An occupation needs a non-empty job id.");

        return new JsonObject
        {
            ["job"] = component.Job.Value.ToString()
        }.ToJsonString();
    }

    public Result<Occupation> Read(string json)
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
            return Invalid("An occupation must be a JSON object.");
        if (obj["job"] is not JsonValue jobValue
            || !jobValue.TryGetValue<string>(out var jobText)
            || string.IsNullOrWhiteSpace(jobText)
            || !ContentId.TryParse(jobText, out var job))
            return Invalid("An occupation needs a non-empty job id.");

        return Result<Occupation>.Success(new Occupation(job));
    }

    private static Result<Occupation> Invalid(string message)
        => Result<Occupation>.Failure(
            new Error("job.occupation_invalid", message, ErrorSeverity.Error));
}
