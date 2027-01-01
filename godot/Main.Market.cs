using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Host;

public partial class Main
{
    /// <summary>
    /// Materializes the market for a fresh world, or only validates it when a
    /// capture is restored. A missing state in a capture is a refusal: the host
    /// must never turn an old save into a new market behind the player's back.
    /// </summary>
    private void MaterializeMarket(EntityStore store, bool allowCreate)
    {
        var catalog = _catalog
            ?? throw new InvalidOperationException("Catalogue de contenus non chargé.");
        var materialized = MarketContentFactory.Materialize(
            store, catalog, ContentId.Parse(EraId), allowCreate);
        if (materialized.IsFailure)
        {
            throw new InvalidOperationException(
                $"Marché {(allowCreate ? "nouveau" : "restauré")} impossible : "
                + $"{materialized.Error?.Code} - {materialized.Error?.Message}");
        }

        if (materialized.Value.Entity is { } entity)
        {
            Log($"marché : état technique {entity} pour l'ère {_eraName}"
                + $" ({(allowCreate ? "créé ou réutilisé" : "repris")})");
        }
        else
        {
            Log($"marché : aucun bloc de troc pour l'ère {_eraName}");
        }
    }
}
