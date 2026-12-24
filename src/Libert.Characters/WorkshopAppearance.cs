using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// One character state as exported by the CHAR-001 workshop. Field
/// names and values mirror the workshop state exactly, so an export
/// can be parsed without translation. The workshop "couches" field
/// is deliberately not part of this record: layers are recomputed
/// from the rules, never trusted from an export.
/// </summary>
public sealed record WorkshopState(
    string Periode,
    string Age,
    string Lignee,
    string Sexe,
    string Teint,
    int Mois,
    string Texture,
    string Cheveux,
    string Barbe,
    string Pagne,
    string CPagne,
    string Haut,
    string CHaut,
    string Collier,
    string Ocre);

/// <summary>
/// Bridges CHAR-001 workshop states to the <see cref="Appearance"/>
/// component. This re-implements the workshop composition rules
/// (PERIODES, couchesVoulues) as the single source of truth on the
/// engine side: babies are locked, beards only grow on adult or
/// elder men, hair length follows months uncut, and optional layers
/// appear only when chosen. Existing keys are not modified; the
/// bridge only adds its own <c>appearance.*</c> features.
/// </summary>
public static class WorkshopAppearance
{
    private static readonly HashSet<string> Periodes = ["paleo_moyen"];
    private static readonly HashSet<string> Ages =
        ["nouveau_ne", "quatre_pattes", "enfant", "ado", "adulte", "ancien"];
    private static readonly HashSet<string> Lineages =
        ["sapiens", "neandertal", "denisovien"];
    private static readonly HashSet<string> Sexes = ["homme", "femme"];
    private static readonly HashSet<string> Textures = ["boucles", "lisses"];
    private static readonly HashSet<string> Barbes = ["temps", "aucune"];
    private static readonly HashSet<string> Pagnes = ["court", "long", "lanieres"];
    private static readonly HashSet<string> Hauts =
        ["aucun", "epaule", "poitrine", "cape"];
    private static readonly HashSet<string> Colliers =
        ["aucun", "coquillage", "os", "pierre"];
    private static readonly HashSet<string> Ocres = ["aucune", "rouge", "jaune"];

    private const string EyeColor = "#1b100b";

    /// <summary>
    /// Parses a workshop JSON export. Refuses malformed JSON, missing
    /// or mistyped fields, bad hex colors, negative months and values
    /// outside the workshop rules. Extra fields, including the
    /// exported "couches" list, are ignored.
    /// </summary>
    public static Result<WorkshopState> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Failure<WorkshopState>("workshop.invalid_json",
                "A workshop export is required.");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return Failure<WorkshopState>("workshop.invalid_json",
                "The workshop export is not valid JSON.");
        }

        using var doc = document;
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return Failure<WorkshopState>("workshop.invalid_json",
                "A workshop export must be a JSON object.");

        if (!TryGetString(root, "periode", out var periode)
            || !TryGetString(root, "age", out var age)
            || !TryGetString(root, "lignee", out var lignee)
            || !TryGetString(root, "sexe", out var sexe)
            || !TryGetString(root, "teint", out var teint)
            || !root.TryGetProperty("mois", out var moisElement)
            || moisElement.ValueKind != JsonValueKind.Number
            || !moisElement.TryGetInt32(out var mois)
            || !TryGetString(root, "texture", out var texture)
            || !TryGetString(root, "cheveux", out var cheveux)
            || !TryGetString(root, "barbe", out var barbe)
            || !TryGetString(root, "pagne", out var pagne)
            || !TryGetString(root, "c_pagne", out var cPagne)
            || !TryGetString(root, "haut", out var haut)
            || !TryGetString(root, "c_haut", out var cHaut)
            || !TryGetString(root, "collier", out var collier)
            || !TryGetString(root, "ocre", out var ocre))
            return Failure<WorkshopState>("workshop.invalid_state",
                "The workshop export is missing a field or has a wrong type.");

        var state = new WorkshopState(periode, age, lignee, sexe, teint, mois,
            texture, cheveux, barbe, pagne, cPagne, haut, cHaut, collier, ocre);
        var error = Validate(state);
        return error is null
            ? Result<WorkshopState>.Success(state)
            : Result<WorkshopState>.Failure(error);
    }

    /// <summary>
    /// Computes the appearance features of a workshop state, in a
    /// stable order: identity, colors, hair, then one feature per
    /// composed layer (<c>appearance.layer.&lt;name&gt;</c>).
    /// </summary>
    public static Result<ImmutableArray<AppearanceFeature>> ToFeatures(
        WorkshopState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var error = Validate(state);
        if (error is not null)
            return Result<ImmutableArray<AppearanceFeature>>.Failure(error);

        var features = new List<AppearanceFeature>
        {
            Feature("appearance.period", state.Periode),
        };
        if (!IsBaby(state.Age))
        {
            features.Add(Feature("appearance.lineage", state.Lignee));
            features.Add(Feature("appearance.sex", state.Sexe));
        }

        features.Add(Feature("appearance.age_stage", state.Age));
        features.Add(Feature("appearance.skin_tone", state.Teint));
        features.Add(Feature("appearance.hair_growth_months",
            state.Mois.ToString(CultureInfo.InvariantCulture)));
        features.Add(Feature("appearance.hair_color", state.Cheveux));
        features.Add(Feature("appearance.hair_length", HairLength(state)));
        if (!IsBaby(state.Age))
            features.Add(Feature("appearance.hair_texture", state.Texture));

        foreach (var (name, color) in Layers(state))
            features.Add(Feature($"appearance.layer.{name}", color));

        return Result<ImmutableArray<AppearanceFeature>>.Success(
            features.ToImmutableArray());
    }

    /// <summary>
    /// Records every feature of a workshop state on a character,
    /// replacing features already present by key. Bridge-owned
    /// features absent from the new state (the fixed
    /// <c>appearance.*</c> keys and <c>appearance.layer.*</c> keys)
    /// are forgotten, so reapplying a different state leaves no
    /// stale layers behind. Other features, such as a catalogue
    /// outfit, are left untouched. The state is fully validated
    /// before anything is written.
    /// </summary>
    public static Result Apply(EntityStore store, EntityId character,
        WorkshopState state)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(state);

        if (!store.Contains(character))
            return Failure("entity.unknown",
                $"Entity '{character}' does not exist.");

        var features = ToFeatures(state);
        if (features.IsFailure)
            return Result.Failure(features.Error!);

        var current = Appearances.FeaturesOf(store, character);
        if (current.IsFailure)
            return Result.Failure(current.Error!);
        var wanted = features.Value
            .Select(feature => feature.Feature.Value)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var existing in current.Value)
        {
            if (wanted.Contains(existing.Feature.Value)
                || !IsBridgeOwned(existing.Feature))
                continue;
            var removed = Appearances.Remove(store, character,
                existing.Feature);
            if (removed.IsFailure)
                return removed;
        }

        foreach (var feature in features.Value)
        {
            var set = Appearances.Set(store, character,
                feature.Feature, feature.Value);
            if (set.IsFailure)
                return set;
        }

        return Result.Success();
    }

    private static bool IsBridgeOwned(ContentId feature)
        => feature.Value.StartsWith("appearance.layer.", StringComparison.Ordinal)
            || feature.Value is "appearance.period"
                or "appearance.lineage"
                or "appearance.sex"
                or "appearance.age_stage"
                or "appearance.skin_tone"
                or "appearance.hair_growth_months"
                or "appearance.hair_color"
                or "appearance.hair_length"
                or "appearance.hair_texture";

    /// <summary>Parses a workshop JSON export and applies it.</summary>
    public static Result ApplyJson(EntityStore store, EntityId character,
        string json)
    {
        ArgumentNullException.ThrowIfNull(store);
        var parsed = Parse(json);
        if (parsed.IsFailure)
            return Result.Failure(parsed.Error!);
        return Apply(store, character, parsed.Value);
    }

    private static bool TryGetString(JsonElement root, string name,
        out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(name, out var element)
            || element.ValueKind != JsonValueKind.String)
            return false;
        value = element.GetString()!.Trim();
        return value.Length > 0;
    }

    private static Error? Validate(WorkshopState state)
    {
        if (!Periodes.Contains(state.Periode))
            return InvalidValue("periode", state.Periode, Periodes);
        if (!Ages.Contains(state.Age))
            return InvalidValue("age", state.Age, Ages);
        if (!Lineages.Contains(state.Lignee))
            return InvalidValue("lignee", state.Lignee, Lineages);
        if (!Sexes.Contains(state.Sexe))
            return InvalidValue("sexe", state.Sexe, Sexes);
        if (!Textures.Contains(state.Texture))
            return InvalidValue("texture", state.Texture, Textures);
        if (!Barbes.Contains(state.Barbe))
            return InvalidValue("barbe", state.Barbe, Barbes);
        if (!Pagnes.Contains(state.Pagne))
            return InvalidValue("pagne", state.Pagne, Pagnes);
        if (!Hauts.Contains(state.Haut))
            return InvalidValue("haut", state.Haut, Hauts);
        if (!Colliers.Contains(state.Collier))
            return InvalidValue("collier", state.Collier, Colliers);
        if (!Ocres.Contains(state.Ocre))
            return InvalidValue("ocre", state.Ocre, Ocres);
        if (state.Mois < 0)
            return new Error("workshop.invalid_state",
                "Months of uncut hair cannot be negative.", ErrorSeverity.Error);
        if (!IsHexColor(state.Teint))
            return new Error("workshop.invalid_state",
                $"'teint' must be a #rrggbb color, got '{state.Teint}'.",
                ErrorSeverity.Error);
        if (!IsHexColor(state.Cheveux))
            return new Error("workshop.invalid_state",
                $"'cheveux' must be a #rrggbb color, got '{state.Cheveux}'.",
                ErrorSeverity.Error);
        if (!IsHexColor(state.CPagne))
            return new Error("workshop.invalid_state",
                $"'c_pagne' must be a #rrggbb color, got '{state.CPagne}'.",
                ErrorSeverity.Error);
        if (!IsHexColor(state.CHaut))
            return new Error("workshop.invalid_state",
                $"'c_haut' must be a #rrggbb color, got '{state.CHaut}'.",
                ErrorSeverity.Error);
        return null;
    }

    private static Error InvalidValue(string field, string value,
        HashSet<string> allowed)
        => new("workshop.invalid_value",
            $"'{field}' value '{value}' is not one of: " +
            string.Join(", ", allowed.OrderBy(v => v, StringComparer.Ordinal)) +
            ".",
            ErrorSeverity.Error);

    private static bool IsHexColor(string value)
    {
        if (value.Length != 7 || value[0] != '#')
            return false;
        foreach (var character in value.AsSpan(1))
        {
            var isHex = character is >= '0' and <= '9'
                or >= 'a' and <= 'f' or >= 'A' and <= 'F';
            if (!isHex)
                return false;
        }

        return true;
    }

    private static bool IsBaby(string age)
        => age is "nouveau_ne" or "quatre_pattes";

    private static string HairLength(WorkshopState state)
        => IsBaby(state.Age)
            ? "duvet"
            : state.Mois < 6 ? "court"
                : state.Mois < 18 ? "epaules"
                    : state.Mois < 48 ? "dos" : "taille";

    private static string? Beard(WorkshopState state)
    {
        if (IsBaby(state.Age) || state.Sexe != "homme"
            || state.Age is not ("adulte" or "ancien")
            || state.Barbe == "aucune" || state.Mois < 3)
            return null;
        return state.Mois < 12 ? "courte"
            : state.Mois < 48 ? "longue" : "tres_longue";
    }

    /// <summary>
    /// The composed layers, in the same order as the workshop
    /// couchesVoulues: body and eyes first, then optional layers,
    /// beard, and hair last.
    /// </summary>
    private static List<(string Name, string Color)> Layers(WorkshopState state)
    {
        var layers = new List<(string, string)>
        {
            ("corps", state.Teint),
            ("yeux", EyeColor),
        };

        if (state.Age == "nouveau_ne")
        {
            layers.Add(("lange", state.CPagne));
            layers.Add(("duvet", state.Cheveux));
            return layers;
        }
        if (state.Age == "quatre_pattes")
        {
            layers.Add(("pagne_court", state.CPagne));
            layers.Add(("duvet", state.Cheveux));
            return layers;
        }

        if (state.Ocre != "aucune")
            layers.Add(("ocre", state.Ocre == "rouge" ? "#c4461f" : "#d99a2b"));
        layers.Add(($"pagne_{state.Pagne}", state.CPagne));
        if (state.Haut != "aucun")
            layers.Add(($"haut_{state.Haut}", state.CHaut));
        if (state.Collier != "aucun")
            layers.Add(("collier", state.Collier switch
            {
                "coquillage" => "#f4e4c4",
                "os" => "#d9cdb0",
                _ => "#4a453f",
            }));
        var beard = Beard(state);
        if (beard is not null)
            layers.Add(($"barbe_{beard}", state.Cheveux));
        layers.Add(($"cheveux_{HairLength(state)}_{state.Texture}",
            state.Cheveux));
        return layers;
    }

    private static AppearanceFeature Feature(string key, string value)
        => new(ContentId.Parse(key), value);

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
