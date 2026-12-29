using Godot;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.World;

namespace Libert.Host;

/// <summary>
/// The world hook: the ground is what it says it is, a node can be gathered, a node
/// gathered out leaves the ground, and a node left alone fills up again.
/// </summary>
/// <remarks>
/// Driven by ticks like the other hooks, through the same store the game uses, so what
/// it proves is what a player would meet.
/// </remarks>
public partial class Main
{
    private bool _worldTest;
    private long _worldLastTick = -1;
    private EntityId _worldFilled = default;
    private int _worldFilledBefore;

    private void RunWorldTest(long tick)
    {
        if (_store is null || _habitant == default || tick == _worldLastTick)
            return;
        _worldLastTick = tick;

        switch (tick)
        {
            case 1:
                Log("monde : début de la vérification");
                break;

            case 2:
                CheckTerrain("plaine", TerrainKind.Plain);
                CheckTerrain("camp", TerrainKind.Camp);
                CheckTerrain("eau", TerrainKind.Water);
                CheckTerrain("forêt", TerrainKind.Forest);
                CheckTerrain("bord_nord", TerrainKind.Rock);
                CheckBushDefinitions();
                break;

            case 3:
            {
                // Gather one node dry and watch the ground and the stock agree.
                // The test installs the player next to a real node first: the normal
                // spawn is deliberately away from every bush.
                if (!BringNextNodeIntoReach() || NearestNode() is not { } node)
                {
                    _hooks.Check(false, "un gisement doit être à portée du joueur");
                    break;
                }

                var units = Harvesting.Remaining(_store!, node);
                var resource = _store!.Get<ResourceNode>(node);
                if (resource.IsFailure)
                {
                    _hooks.Check(false, "le gisement sélectionné doit avoir un ResourceNode");
                    break;
                }
                var item = resource.Value.Item;
                var before = Stock(item);
                for (var press = 0; press < units; press++)
                {
                    var gathered = Harvesting.Take(_store!, _habitant, node);
                    if (gathered.IsFailure)
                    {
                        _hooks.Check(false,
                            $"récolte {press + 1} refusée : {gathered.Error?.Code}");
                        break;
                    }
                }

                _hooks.Check(!_store!.Contains(node), "un gisement vidé doit quitter le sol");
                _hooks.Check(Harvesting.Remaining(_store, node) == 0,
                    "un gisement vidé ne doit rien laisser");
                _hooks.Check(Stock(item) == before + units,
                    $"la réserve {item} doit gagner {units} unité(s)"
                    + $" (vue {Stock(item) - before})");
                Log($"monde : gisement vidé de {units} unité(s) de {item},"
                    + $" réserve {Stock(item)}");
                break;
            }

            case 4:
            {
                // Leave one node with something and let the regrowth system find it.
                if (!BringNextNodeIntoReach() || NearestNode() is not { } node)
                {
                    _hooks.Check(false, "un second gisement doit rester à portée");
                    FinishWorldTest();
                    break;
                }

                _worldFilled = node;
                _worldFilledBefore = Harvesting.Remaining(_store!, node);
                var taken = Harvesting.Take(_store!, _habitant, node);
                _hooks.Check(taken.IsSuccess, "récolter une unité d'un gisement plein");
                Log($"monde : gisement laissé à {Harvesting.Remaining(_store!, node)}"
                    + $" sur {_worldFilledBefore}, on attend la repousse");
                break;
            }

            default:
                // The era regrows every ten simulated seconds: give it twenty ticks.
                if (tick < 24)
                    break;

                if (_worldFilled == default)
                    _hooks.Check(false, "le hook monde doit atteindre son étape de repousse");
                else
                {
                    var now = Harvesting.Remaining(_store!, _worldFilled);
                    _hooks.Check(now > _worldFilledBefore - 1,
                        $"le gisement doit repousser au-dessus de {_worldFilledBefore - 1}"
                        + $" (vu {now})");
                    Log($"monde : repousse, le gisement porte {now}"
                        + $" sur {_worldFilledBefore}");
                }

                CheckFlintHarvest();

                FinishWorldTest();
                break;
        }
    }

    /// <summary>The neolithic item is not merely present: the real interaction
    /// path must harvest it and update both the node and the player's stock.</summary>
    private void CheckFlintHarvest()
    {
        var flint = ContentId.Parse($"{_eraName}.item.flint");
        if (_store is null)
        {
            _hooks.Check(false, "le magasin doit être disponible pour le silex");
            return;
        }
        if (_catalog?.Get(flint).IsSuccess != true)
            return;

        var node = _store.With<ResourceNode>().FirstOrDefault(id =>
            _store.Get<ResourceNode>(id) is { IsSuccess: true } resource
            && resource.Value.Item == flint);
        var location = node == default ? default : _store.Get<Location>(node);
        if (node == default || location.IsFailure)
        {
            _hooks.Check(false, "un gisement de silex doit être présent dans cette ère");
            return;
        }

        _hooks.Check(_store.Set(_habitant, location.Value).IsSuccess,
            "le joueur doit pouvoir rejoindre le silex");
        var before = Stock(flint);
        var remaining = Harvesting.Remaining(_store, node);
        var harvested = TryHarvest();
        _hooks.Check(harvested, "la touche E doit récolter le silex");
        _hooks.Check(Stock(flint) == before + 1,
            $"le silex doit ajouter une unité à la réserve ({Stock(flint) - before})");
        _hooks.Check(Harvesting.Remaining(_store, node) == remaining - 1,
            "le gisement de silex doit perdre une unité");
        Log($"monde : silex récolté via TryHarvest, réserve {Stock(flint)}");
    }

    private void FinishWorldTest()
    {
        Log($"monde : {_hooks.Summary()}");
        GetTree().Quit(_hooks.Passed ? 0 : 1);
    }

    /// <summary>Places the test player on the first remaining node, so the normal
    /// proximity rule selects a real resource instead of failing at the spawn point.</summary>
    private bool BringNextNodeIntoReach()
    {
        if (_store is null)
            return false;

        foreach (var id in _store.With<ResourceNode>())
        {
            var location = _store.Get<Location>(id);
            if (location.IsFailure)
                continue;

            var placed = _store.Set(_habitant, new Location(location.Value.Position));
            if (placed.IsSuccess)
            {
                Log($"monde : joueur placé en ({location.Value.Position.X},"
                    + $" {location.Value.Position.Y}) pour atteindre un gisement");
                return true;
            }

            _hooks.Check(false, $"le joueur doit pouvoir atteindre un gisement ({placed.Error?.Code})");
            return false;
        }

        return false;
    }

    /// <summary>Every resource entity must be a real node stamped with a
    /// definition and version from the active catalog; no ghost creations.</summary>
    private void CheckBushDefinitions()
    {
        if (_store is null || _catalog is null)
        {
            _hooks.Check(false, "le catalogue doit être disponible");
            return;
        }

        var nodes = _store.With<ResourceNode>();
        _hooks.Check(nodes.Length == _bushes.Count,
            $"chaque gisement doit avoir une vue, sans création fantôme"
            + $" (nœuds {nodes.Length}, vues {_bushes.Count})");

        foreach (var id in nodes)
        {
            var info = _store.GetEntity(id);
            if (info.IsFailure || info.Value.DefinitionId is not { } definition
                || !_catalog.DefinitionVersions.TryGetValue(definition, out var expectedVersion))
            {
                _hooks.Check(false, $"le gisement {id} doit avoir une définition du catalogue");
                continue;
            }
            _hooks.Check(info.Value.DefinitionVersion == expectedVersion,
                $"le gisement {id} doit utiliser la définition v{expectedVersion}"
                + $" (vu v{info.Value.DefinitionVersion})");
            _hooks.Check(_store.Get<ResourceNode>(id).IsSuccess,
                $"chaque entité de gisement doit porter un ResourceNode ({id})");
        }
    }

    private void CheckTerrain(string zoneName, TerrainKind expected)
    {
        var zone = Zones.Named(_store!, zoneName);
        if (zone.IsFailure)
        {
            _hooks.Check(false, $"la zone {zoneName} doit exister ({zone.Error?.Code})");
            return;
        }

        var component = _store!.Get<Zone>(zone.Value);
        _hooks.Check(component.IsSuccess && component.Value.Terrain == expected,
            $"la zone {zoneName} doit être {expected}"
            + $" (vue {component.Value?.Terrain})");
        Log($"monde : terrain de {zoneName} = {component.Value?.Terrain}");
    }

    /// <summary>The requested resource in the player's stock; fruit remains the default.</summary>
    private long Stock(ContentId? item = null)
    {
        var resource = item ?? FruitId;
        return resource is { } id && _store is not null
            ? Stocks.Quantity(_store, _habitant, id).Value
            : 0L;
    }
}
