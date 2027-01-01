using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>Versioned strict codec for <see cref="CareerProgress"/>.</summary>
public sealed class CareerProgressCodec : IComponentCodec<CareerProgress>
{
    public ContentId Key { get; } = ContentId.Parse("character.career_progress");

    public string Write(CareerProgress component)
    {
        var valid = component.Validate();
        if (valid.IsFailure)
            throw new InvalidOperationException(valid.Error!.Message);
        var entries = new JsonArray();
        if (!component.Experience.IsDefaultOrEmpty)
        {
            foreach (var entry in component.Experience)
                entries.Add(new JsonObject { ["job"] = entry.Job.Value, ["xp"] = entry.Xp });
        }
        return new JsonObject { ["version"] = 1, ["experience"] = entries }.ToJsonString();
    }

    public Result<CareerProgress> Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json,
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.EnumerateObject().Count() != 2
                || !root.TryGetProperty("version", out var version)
                || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var versionNumber) || versionNumber != 1
                || !root.TryGetProperty("experience", out var experience)
                || experience.ValueKind != JsonValueKind.Array)
                return Invalid("The career fields are invalid.");
            var values = System.Collections.Immutable.ImmutableArray.CreateBuilder<CareerExperience>();
            foreach (var element in experience.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object
                    || element.EnumerateObject().Count() != 2
                    || !element.TryGetProperty("job", out var job)
                    || job.ValueKind != JsonValueKind.String
                    || !ContentId.TryParse(job.GetString(), out var jobId)
                    || !element.TryGetProperty("xp", out var xp)
                    || xp.ValueKind != JsonValueKind.Number
                    || !xp.TryGetInt64(out var amount) || amount < 0)
                    return Invalid("A career entry is invalid.");
                values.Add(new CareerExperience(jobId, amount));
            }
            var progress = new CareerProgress(values.ToImmutable());
            var valid = progress.Validate();
            return valid.IsFailure
                ? Result<CareerProgress>.Failure(valid.Error!)
                : Result<CareerProgress>.Success(progress);
        }
        catch (Exception exception) when (exception is JsonException
            or ArgumentNullException or InvalidOperationException)
        {
            return Invalid(exception.Message);
        }
    }

    private static Result<CareerProgress> Invalid(string message)
        => Result<CareerProgress>.Failure(new Error(
            "character.career_invalid", message, ErrorSeverity.Error));
}
