using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.World;

namespace Libert.Host;

// The status panel: the text a player reads, built in one place. Split out of
// Main.cs on 2026-12-22 because the host file had become the place where every
// concern of the game met; the class stays one class, this file only holds the
// lines it prints.
public partial class Main
{
    /// <summary>
    /// The whole status panel as one string: only <see cref="_Process"/> calls
    /// it, and only every <see cref="HudRefreshMs"/> milliseconds.
    /// </summary>
    private string BuildStatusText(string noticeLine)
    {
        if (_session is null || _store is null)
            return string.Empty;

        var needs = _store.Get<Needs>(_habitant);
        return "Libert - hôte Godot\n"
            + $"Tick : {_session.LastCompletedTickIndex?.ToString() ?? "-"}\n"
            + $"Monde : {WorldStatusLine()}\n"
            + $"Horloge : {_session.Clock.CurrentInstant.Ticks} ticks"
            + $" (vitesse {_session.Clock.Speed.Factor}×)\n"
            + (needs.IsSuccess
                ? $"Habitant - faim {needs.Value.Hunger}/100, énergie {needs.Value.Energy}/100"
                : $"Lecture des besoins impossible : {needs.Error?.Code}")
            + "\n"
            + PositionSummary()
            + $"\n{PlayerLine()}"
            + $"\nPersonnages sociaux : {_npcs.Count}"
                + $" (visibles : {_visibleNpcs})"
            + $"\n{SocialLine()}"
            + $"\n{JobLine()} - {StockLineText()}"
            + $"\n{ClimateLine()}"
            + $"\nOrigine : {ResumeSummary}"
            + $"\n{SaveLine()}"
            + "\nDéplacement : ZQSD / WASD / flèches"
            + " - P : changer la tenue"
            + " - J : gestes J06"
            + " - C : contenu"
            + " - H : famille - F : alliance - G : conflit - K : escalade - T : testament"
            + " - F5 : sauvegarder - F6 : checkpoint - F7 : historique - F8 : mondes"
            + (InteractionHint() is { } interaction
                ? $" - {interaction}"
                : string.Empty)
            + (_room is not null
                ? " - Échap : sortie 3D"
                : " - Entrée : salle 3D du camp")
            + noticeLine;
    }

    private string PositionSummary()
    {
        if (_store is null)
            return "Position inconnue";

        var location = _store.Get<Location>(_habitant);
        if (!location.IsSuccess)
            return $"Position illisible : {location.Error?.Code}";

        var position = location.Value.Position;
        var zone = Zones.At(_store, position);
        var zoneName = "hors zone";
        if (zone.IsSuccess)
        {
            var zoneData = _store.Get<Zone>(zone.Value);
            if (zoneData.IsSuccess)
                zoneName = zoneData.Value.Name;
        }

        return $"Position : ({position.X}, {position.Y}) - zone : {zoneName}";
    }

    private string PlayerPositionLine()
    {
        if (_store is null)
            return "(absent)";
        var location = _store.Get<Location>(_habitant);
        return location.IsSuccess
            ? $"({location.Value.Position.X}, {location.Value.Position.Y})"
            : "(illisible)";
    }

    /// <summary>One status line for the player: identity plus current
    /// outfit, read from the engine every time.</summary>
    private string PlayerLine()
        => $"Joueur : {PlayerName} - tenue {OutfitLabel(CurrentOutfitIndex())}";

    /// <summary>Job of the player for the status line, from the catalog
    /// label when the entry still exists.</summary>
    private string JobLine()
    {
        if (_store is null || _habitant == default || _catalog is null)
            return "Métier : sans métier";
        var occupation = _store.Get<Occupation>(_habitant);
        if (occupation.IsFailure)
            return "Métier : sans métier";

        var jobId = occupation.Value.Job;
        var fetched = _catalog.Get(jobId);
        if (fetched.IsFailure)
            return $"Métier : {jobId.Value}";

        var label = fetched.Value.Parameter("label");
        return "Métier : " + (label.IsSuccess
            ? label.Value.AsText("label").Value
            : jobId.Value);
    }

    /// <summary>Resources of the player for the status line, with the
    /// catalog labels when they exist.</summary>
    private string StockLineText()
    {
        if (_store is null || _habitant == default || _catalog is null)
            return "Réserve : vide";
        var stock = _store.Get<Stock>(_habitant);
        if (stock.IsFailure || stock.Value.Lines.IsEmpty)
            return "Réserve : vide";

        var parts = new List<string>();
        foreach (var line in stock.Value.Lines)
        {
            var name = line.Resource.Value;
            var fetched = _catalog.Get(line.Resource);
            if (fetched.IsSuccess)
            {
                var label = fetched.Value.Parameter("label");
                if (label.IsSuccess)
                    name = label.Value.AsText("label").Value;
            }

            parts.Add($"{name} ×{line.Quantity}");
        }

        return "Réserve : " + string.Join(", ", parts);
    }

    /// <summary>Season and weather of the world for the status line.</summary>
    private string ClimateLine()
    {
        if (_store is null)
            return "Saison : -";
        var climate = _store.Get<Climate>(_climate);
        if (climate.IsFailure)
            return "Saison : -";
        return $"Saison : {SeasonLabel(climate.Value.Season)}"
            + $" - Météo : {WeatherLabel(climate.Value.Weather)}";
    }

    private static string SeasonLabel(Season season) => season switch
    {
        Season.Spring => "printemps",
        Season.Summer => "été",
        Season.Autumn => "automne",
        _ => "hiver"
    };

    private static string WeatherLabel(WeatherKind weather) => weather switch
    {
        WeatherKind.Clear => "soleil",
        WeatherKind.Rain => "pluie",
        _ => "orage"
    };

    /// <summary>Hint for the status lines, null when nothing is close
    /// enough to interact with.</summary>
    private string? InteractionHint()
    {
        if (_store is null)
            return null;

        // What the hand finds first is what the key does: the ground before the stone.
        if (NearestNode() is { } node)
            return GetDeferredFruitHarvestRoute(node) switch
            {
                DeferredFruitHarvestRoute.Deferred => "E : planifier la récolte",
                DeferredFruitHarvestRoute.Refused => "E : récolte différée indisponible",
                _ => "E : récolter"
            };

        if (_stone == default)
            return null;
        if (StoneCarriedByPlayer)
            return $"E : déposer {_stoneLabel}";
        if (StoneCarried)
            return $"{_stoneLabel} : portée par une autre entité";

        var stone = _store.Get<Location>(_stone);
        if (stone.IsFailure)
            return null;
        return Interest.IsNear(EffectivePlayerPosition(), stone.Value.Position,
                _interactionReach)
            ? $"E : ramasser {_stoneLabel}"
            : null;
    }
}
