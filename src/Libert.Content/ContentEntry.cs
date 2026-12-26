using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Content;

/// <summary>
/// One validated content definition: a stable id, a category, the era it
/// applies to when it is era-specific, its bounded parameters, its references
/// to other contents and, when declared, its publication metadata (ARCH-001 §11).
/// Entries are immutable once the catalog accepted them. A null Metadata marks
/// a legacy entry whose provenance and localization have not been declared yet.
/// </summary>
public sealed record ContentEntry(
    ContentId Id,
    ContentCategory Category,
    ContentId? Era,
    ImmutableDictionary<string, ContentParameter> Parameters,
    ImmutableArray<ContentId> References,
    ContentMetadata? Metadata = null)
{
    /// <summary>One parameter by name, refused when absent.</summary>
    public Result<ContentParameter> Parameter(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Parameters.TryGetValue(name, out var parameter))
            return Result<ContentParameter>.Success(parameter);
        return Result<ContentParameter>.Failure(new Error(
            "content.missing_parameter",
            $"Paramètre absent : '{name}'.",
            ErrorSeverity.Error));
    }
}
