using Libert.Core.Identity;

namespace Libert.Core.Activities;

/// <summary>
/// Stable identity and schema version of an activity definition.
/// Display text, scenes and executable behavior are deliberately separate
/// from this minimal contract.
/// </summary>
public sealed record ActivityDefinition
{
    public ActivityDefinition(ContentId id, int version)
    {
        if (string.IsNullOrWhiteSpace(id.Value))
            throw new ArgumentException("A non-empty activity content ID is required.", nameof(id));
        if (version <= 0)
            throw new ArgumentOutOfRangeException(nameof(version),
                "An activity definition version must be positive.");

        Id = id;
        Version = version;
    }

    public ContentId Id { get; }
    public int Version { get; }
}
