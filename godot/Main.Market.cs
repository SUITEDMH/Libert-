using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Host;

public partial class Main
{
    /// <summary>
    /// Materializes the market for a fresh world, or only validates it when a
    /// capture is restored. A missing state in a capture is a refusal unless
    /// the caller explicitly supplied --market-legacy-init. The host must never
    /// turn an old save into a new market behind the player's back.
    /// </summary>
    private void MaterializeMarket(
        EntityStore store, bool allowCreate, bool initializeLegacy = false,
        bool isComplete = true)
    {
        if (initializeLegacy && allowCreate)
            throw new InvalidOperationException(
                "L'initialisation legacy ne peut pas être combinée à la création d'un monde neuf.");

        var catalog = _catalog
            ?? throw new InvalidOperationException("Catalogue de contenus non chargé.");
        var era = ContentId.Parse(EraId);
        var materialized = initializeLegacy
            ? MarketContentFactory.InitializeLegacy(store, catalog, era, isComplete)
            : MarketContentFactory.Materialize(store, catalog, era, allowCreate);
        if (materialized.IsFailure)
        {
            throw new InvalidOperationException(
                $"Marché {(initializeLegacy ? "legacy explicite" : allowCreate ? "nouveau" : "restauré")} impossible : "
                + $"{materialized.Error?.Code} - {materialized.Error?.Message}");
        }

        if (materialized.Value.Entity is { } entity)
        {
            var operation = initializeLegacy
                ? "initialisé ou validé explicitement"
                : allowCreate ? "créé ou réutilisé" : "repris";
            Log($"marché : état technique {entity} pour l'ère {_eraName} ({operation})");
        }
        else
        {
            Log($"marché : aucun bloc de troc pour l'ère {_eraName}");
        }
    }
}
