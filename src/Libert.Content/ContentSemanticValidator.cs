using Libert.Core.Results;

namespace Libert.Content;

/// <summary>Validates executable semantics without changing legacy catalog reading.</summary>
public static class ContentSemanticValidator
{
    public static Result Validate(ContentCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        foreach (var era in catalog.Entries.Where(entry => entry.Category == ContentCategory.Era))
        {
            var market = MarketContentRules.FromEra(catalog, era.Id);
            if (market.IsFailure)
                return Result.Failure(market.Error!);
        }
        foreach (var entry in catalog.Entries)
        {
            Result? semantic = entry.Category switch
            {
                ContentCategory.Job => ContentJobDefinition.FromEntry(
                    entry, catalog.Version, catalog).ToResult(),
                ContentCategory.Activity => ContentActivityDefinition.FromEntry(
                    entry, catalog.Version, catalog).ToResult(),
                ContentCategory.Habit => ContentHabitDefinition.FromEntry(
                    entry, catalog.Version, catalog).ToResult(),
                _ => null
            };
            if (semantic is { IsFailure: true })
                return Result.Failure(semantic.Value.Error!);
        }
        return Result.Success();
    }
}

internal static class ContentSemanticResultExtensions
{
    public static Result ToResult<T>(this Result<T> result)
        => result.IsSuccess
            ? Result.Success()
            : Result.Failure(result.Error!);
}
