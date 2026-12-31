using Godot;
using Libert.AI;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.Host;

// The player figure: which outfit, which avatar nodes, and what the workshop
// file adds to them. The look itself is settled; this only applies it.
public partial class Main
{
    /// <summary>Palette des tenues lue dans le catalogue, triée par ordre.</summary>
    private Color OutfitColor(int index) => new(
        (float)RequireNumber(_outfits[index], "color_r"),
        (float)RequireNumber(_outfits[index], "color_g"),
        (float)RequireNumber(_outfits[index], "color_b"),
        1f);
    /// <summary>Libellé français de la tenue affiché dans le statut.</summary>
    private string OutfitLabel(int index)
        => RequireText(_outfits[index], "label");
    /// <summary>Current outfit index read back from the engine component:
    /// the store, not a host field, stays the source of truth.</summary>
    private int CurrentOutfitIndex()
    {
        if (_store is null)
            return 0;
        var features = Appearances.FeaturesOf(_store, _habitant);
        if (features.IsSuccess)
        {
            foreach (var feature in features.Value)
            {
                if (feature.Feature != _outfitFeature)
                    continue;
                for (var index = 0; index < _outfits.Count; index++)
                {
                    if (_outfits[index].Id.Value == feature.Value)
                        return index;
                }
            }
        }

        return 0;
    }
    /// <summary>Pushes the engine appearance to both views: the 2D square
    /// and the 3D cube of the room, one state two renderings.</summary>
    private void ApplyPlayerAppearance()
    {
        var color = OutfitColor(CurrentOutfitIndex());
        if (_player is not null)
            _player.Color = color;
        if (_room is not null)
        {
            _room.SetAvatarColor(color);
            Log($"tenue appliquée en 3D : {OutfitLabel(CurrentOutfitIndex())}");
        }
    }
    /// <summary>Cycles the outfit through the palette: engine write first,
    /// then both views follow the component.</summary>
    private void CycleOutfit()
    {
        if (_store is null)
            return;
        var next = (CurrentOutfitIndex() + 1) % _outfits.Count;
        var set = Appearances.Set(
            _store, _habitant, _outfitFeature, _outfits[next].Id.Value);
        if (set.IsFailure)
        {
            Log($"changement de tenue refusé : {set.Error?.Code}");
            return;
        }

        ApplyPlayerAppearance();
        // With the sprite avatar on screen, the colour change only reaches
        // the 3D cube: the workshop layers carry no catalogue outfit yet.
        Log(_avatar is null
            ? $"tenue changée : {OutfitLabel(next)} (vues 2D et 3D)"
            : $"tenue changée : {OutfitLabel(next)} (vue 3D seulement,"
                + " les couches d'atelier ne portent pas la tenue du catalogue)");
    }
    /// <summary>
    /// Direction and walk frame of the 2D avatar, read from the very keys
    /// that move the character. The engine stores the position and knows
    /// nothing about frames; the view only chooses which cell of the sheet
    /// to show. Standing still resets the cycle and shows the still pose.
    /// </summary>
    private void UpdateAvatarAnimation(double delta)
    {
        if (_avatar is null)
            return;

        var (x, y) = ReadMoveKeys();
        if (x == 0 && y == 0)
        {
            _walkSeconds = 0d;
            _avatar.Idle();
            return;
        }

        _direction = CharacterAvatar.DirectionOf(x, y);
        _walkSeconds += delta;
        _avatar.Walk(_direction, _walkSeconds);
    }
    /// <summary>
    /// Reads the default CHAR-001 workshop state from the shipped content,
    /// records it through the engine bridge, then builds the 2D avatar from
    /// the extracted sprites. A refusal anywhere leaves the placeholder
    /// square: the host shows what the engine accepted, never an appearance
    /// it had to guess.
    /// </summary>
    private void LoadWorkshopAppearance()
    {
        if (_store is null)
            return;

        var state = ReadWorkshopState("res://content/appearance-default.json");
        if (state is null)
        {
            Log("apparence par défaut inutilisable : carré de secours");
            return;
        }

        var applied = WorkshopAppearance.ApplyJson(_store, _habitant, state);
        if (applied.IsFailure)
        {
            Log($"apparence d'atelier refusée : {applied.Error?.Code}"
                + $" - {applied.Error?.Message}");
            return;
        }

        BuildAvatar();
    }
    /// <summary>
    /// Text of the workshop state inside a versioned content document, or
    /// null with a reason in the journal. The document wraps its state under
    /// "state" so that "version" and "date" stay beside it, like every other
    /// content file of the project, and an unknown version is refused rather
    /// than guessed (ARCH-001 section 11).
    /// </summary>
    private string? ReadWorkshopState(string path)
    {
        using var file = Godot.FileAccess.Open(
            path, Godot.FileAccess.ModeFlags.Read);
        if (file is null)
        {
            Log($"contenu absent : {path}");
            return null;
        }

        var text = file.GetAsText();
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                Log($"contenu qui n'est pas un objet : {path}");
                return null;
            }

            if (!root.TryGetProperty("version", out var version)
                || version.ValueKind != System.Text.Json.JsonValueKind.Number
                || !version.TryGetInt32(out var number)
                || number != AppearanceDocumentVersion)
            {
                Log($"version de contenu inconnue (attendu {AppearanceDocumentVersion}) : {path}");
                return null;
            }

            if (!root.TryGetProperty("state", out var state)
                || state.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                Log($"contenu sans état d'atelier : {path}");
                return null;
            }

            return state.GetRawText();
        }
        catch (System.Text.Json.JsonException)
        {
            Log($"contenu illisible : {path}");
            return null;
        }
    }
    /// <summary>
    /// Builds the sprite avatar of the inhabitant from the appearance
    /// features the engine holds: the body key comes from lineage, sex and
    /// age stage, the layers from the appearance.layer.* features, in the
    /// order the bridge recorded them.
    /// </summary>
    private void BuildAvatar()
    {
        if (_store is null)
            return;

        var sprites = _sprites ?? WorkshopSpriteSet.TryLoad();
        if (sprites is null)
        {
            Log("sprites CHAR-001 introuvables : carré de secours");
            return;
        }

        _sprites = sprites;

        var features = Appearances.FeaturesOf(_store, _habitant);
        if (features.IsFailure)
        {
            Log($"apparence illisible : {features.Error?.Code}");
            return;
        }

        string? age = null;
        string? lineage = null;
        string? sex = null;
        var layers = new List<(string Name, string Color)>();
        foreach (var feature in features.Value)
        {
            var key = feature.Feature.Value;
            switch (key)
            {
                case "appearance.age_stage":
                    age = feature.Value;
                    break;
                case "appearance.lineage":
                    lineage = feature.Value;
                    break;
                case "appearance.sex":
                    sex = feature.Value;
                    break;
                default:
                    if (key.StartsWith("appearance.layer.", StringComparison.Ordinal))
                        layers.Add((key["appearance.layer.".Length..], feature.Value));
                    break;
            }
        }

        if (age is null || layers.Count == 0)
        {
            Log("apparence d'atelier incomplète : carré de secours");
            return;
        }

        // A body key is either a baby age stage on its own, or lineage, sex
        // and age stage together. Anything else would build a key such as
        // "-homme-adulte" that no manifest entry carries.
        var isBaby = age is "nouveau_ne" or "quatre_pattes";
        if (!isBaby && (lineage is null || sex is null))
        {
            Log("apparence sans lignée ou sans sexe : carré de secours");
            return;
        }

        var body = isBaby ? age : $"{lineage}-{sex}-{age}";
        var avatar = CharacterAvatar.Build(sprites, body, layers);
        if (avatar is null)
        {
            Log($"corps {body} absent des sprites : carré de secours");
            return;
        }

        if (_avatar is not null)
        {
            _avatar.Visible = false;
            _avatar.Root.QueueFree();
            _avatar = null;
        }

        _avatar = avatar;
        AddChild(_avatar.Root);
        _player?.Hide();
        UpdatePlayerVisual();
        Log($"CHAR-001 : corps {body}, {avatar.LayerCount} couches"
            + $", {avatar.ShadowCount} ombres, sprites dans {sprites.SpriteRoot}");
    }
}
