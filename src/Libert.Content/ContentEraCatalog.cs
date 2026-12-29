using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Content;

/// <summary>A shipped, standalone content document and the single era it declares.</summary>
public sealed record ContentEraDefinition(
    string Name,
    string DocumentPath,
    ContentId EraId);

/// <summary>
/// The safe names accepted by the host when it selects an era. A document path is
/// never built from arbitrary command-line text: only these shipped entries can
/// be selected, which also makes an unknown era a deterministic refusal.
/// </summary>
public static class ContentEraCatalog
{
    public const string DefaultName = "prehistoire";

    public static ImmutableArray<ContentEraDefinition> Available { get; } =
    [
        new ContentEraDefinition(
            "prehistoire", "content/prehistoire.json",
            ContentId.Parse("prehistoire.era.base")),
        new ContentEraDefinition(
            "neolithique", "content/neolithique.json",
            ContentId.Parse("neolithique.era.base"))
    ];

    /// <summary>Selects a shipped era; null means the default prehistoric document.</summary>
    public static Result<ContentEraDefinition> Select(string? name)
    {
        if (name is null)
            name = DefaultName;

        var selected = Available.FirstOrDefault(era =>
            string.Equals(era.Name, name, StringComparison.OrdinalIgnoreCase));
        if (selected is not null)
            return Result<ContentEraDefinition>.Success(selected);

        return Result<ContentEraDefinition>.Failure(new Error(
            "content.unknown_era",
            $"Ère inconnue : '{name}'. Ères disponibles : "
            + string.Join(", ", Available.Select(era => era.Name)) + ".",
            ErrorSeverity.Error));
    }
}
