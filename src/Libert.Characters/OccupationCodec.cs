using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="Occupation"/> under the stable
/// key "character.occupation". The strict reader requires one valid job id
/// and refuses duplicate or unknown fields.
/// </summary>
public sealed class OccupationCodec : IComponentCodec<Occupation>
{
    public ContentId Key { get; } = ContentId.Parse("character.occupation");

    public string Write(Occupation component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (string.IsNullOrWhiteSpace(component.Job.Value)
            || !ContentId.TryParse(component.Job.Value, out _))
            throw new InvalidOperationException(
                "An occupation needs a valid job id.");

        // ContentId validation limits the value to ASCII letters, digits,
        // dots, '_' and '-': no JSON escaping is needed on this hot path.
        return $"{{\"job\":\"{component.Job.Value}\"}}";
    }

    public Result<Occupation> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The occupation is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["job"])
                || !ComponentCodecJson.TryGetString(root, "job", out var jobText)
                || string.IsNullOrWhiteSpace(jobText)
                || !ContentId.TryParse(jobText, out var job))
                return Invalid("An occupation needs a single valid job id.");

            return Result<Occupation>.Success(new Occupation(job));
        }
    }

    private static Result<Occupation> Invalid(string message)
        => Result<Occupation>.Failure(
            new Error("job.occupation_invalid", message, ErrorSeverity.Error));
}
