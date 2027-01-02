using Libert.Core.Results;

namespace Libert.Content;

/// <summary>
/// The words the editor shows to someone who does not read code: category and
/// parameter names in French, their unit, one line of help, and a plain sentence
/// for every refusal the catalog can produce.
/// </summary>
/// <remarks>
/// This lives in the content library rather than in the Godot panel for two
/// reasons: the CLI can show the same words, and a pure table of strings can be
/// tested without a running engine. Nothing here reads or writes a document; the
/// editor keeps deciding what is legal, this only says it in French.
/// </remarks>
public static class ContentVocabulary
{
    private static readonly Dictionary<string, string> Categories = new(StringComparer.Ordinal)
    {
        ["era"] = "Époque",
        ["item"] = "Objet",
        ["appearance"] = "Apparence",
        ["simulation"] = "Simulation",
        ["job"] = "Métier",
        ["skill"] = "Compétence",
        ["trait"] = "Trait",
        ["disease"] = "Maladie",
        ["event"] = "Événement",
        ["building"] = "Bâtiment",
        ["activity"] = "Activité"
    };

    // The entries the shipped documents hold without a label of their own. An
    // entry that carries a "label" parameter shows that label instead: someone
    // who renames "la pierre" in the editor must see the new name in the list.
    private static readonly Dictionary<string, string> Entries = new(StringComparer.Ordinal)
    {
        ["prehistoire.era.base"] = "Époque de base",
        ["prehistoire.appearance.outfit"] = "Tenue d'origine",
        ["prehistoire.simulation.needs"] = "Besoins des habitants",
        ["prehistoire.simulation.wander"] = "Déplacements des habitants",
        ["prehistoire.simulation.aging"] = "Vieillissement",
        ["prehistoire.simulation.weather"] = "Météo",
        ["prehistoire.simulation.incidents"] = "Incidents",
        ["neolithique.era.base"] = "Époque néolithique",
        ["neolithique.appearance.outfit"] = "Tenue d'origine",
        ["neolithique.simulation.needs"] = "Besoins des habitants",
        ["neolithique.simulation.wander"] = "Déplacements des habitants",
        ["neolithique.simulation.aging"] = "Vieillissement",
        ["neolithique.simulation.weather"] = "Météo",
        ["neolithique.simulation.incidents"] = "Incidents"
    };

    private static readonly Dictionary<string, string> Parameters = new(StringComparer.Ordinal)
    {
        ["label"] = "Nom affiché",
        ["color_r"] = "Couleur, rouge",
        ["color_g"] = "Couleur, vert",
        ["color_b"] = "Couleur, bleu",
        ["system_id"] = "Système",
        ["order"] = "Ordre",
        ["produces"] = "Produit",
        ["produces_any"] = "Productions multiples",
        ["output"] = "Produit obtenu",
        ["output_quantity"] = "Quantité obtenue",
        ["remainder"] = "Objet transformé",
        ["remainder_quantity"] = "Quantité transformée",
        ["tool"] = "Outil requis",
        ["consumable"] = "Consommable requis",
        ["byproduct"] = "Sous-produit",
        ["byproduct_quantity"] = "Quantité de sous-produit",
        ["success_chance"] = "Chance de réussite",
        ["state"] = "État de l'objet",
        ["quality"] = "Qualité de l'objet",
        ["interaction_reach_cells"] = "Distance d'interaction",
        ["wander_speed_per_second"] = "Vitesse de déplacement",
        ["lifespan_years"] = "Espérance de vie",
        ["days_per_season"] = "Durée d'une saison",
        ["storm_incident_chance"] = "Risque de tempête",
        ["simulation_radius_cells"] = "Rayon de simulation"
    };

    // A unit only when the number means something outside the document. A bound
    // is already printed next to the field, so a colour says "de 0 à 1" and not
    // "de 0 à 1 entre 0 et 1".
    private static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        ["interaction_reach_cells"] = "cellules",
        ["wander_speed_per_second"] = "cellules par seconde",
        ["lifespan_years"] = "années",
        ["days_per_season"] = "jours",
        ["simulation_radius_cells"] = "cellules"
    };

    private static readonly Dictionary<string, string> Helps = new(StringComparer.Ordinal)
    {
        ["label"] = "Le nom que le jeu affiche pour cet élément.",
        ["color_r"] = "Part de rouge de la tenue. 0 pour aucune, 1 pour le maximum.",
        ["color_g"] = "Part de vert de la tenue. 0 pour aucune, 1 pour le maximum.",
        ["color_b"] = "Part de bleu de la tenue. 0 pour aucune, 1 pour le maximum.",
        ["system_id"] = "La partie du monde que ce réglage fait tourner.",
        ["order"] = "Le rang de cette tenue dans la liste de choix.",
        ["produces"] = "L'objet que ce métier rapporte à chaque récolte.",
        ["produces_any"] = "Autorise ce métier à récolter tous les objets.",
        ["output"] = "L'objet ajouté au stock après le geste.",
        ["output_quantity"] = "Nombre d'unités ajoutées au stock.",
        ["remainder"] = "L'objet qui reste sur la cible après transformation.",
        ["remainder_quantity"] = "Nombre d'unités de l'objet transformé.",
        ["tool"] = "L'objet que l'acteur doit posséder pour réaliser le geste.",
        ["consumable"] = "L'objet consommé à chaque essai de chasse, pêche ou piégeage.",
        ["byproduct"] = "Un second objet obtenu en dépeçant la proie.",
        ["byproduct_quantity"] = "Nombre d'unités du sous-produit.",
        ["success_chance"] = "Probabilité de réussite d'un essai, entre 0 et 1.",
        ["state"] = "État utilisé par le tri : utilisable ou degrade.",
        ["quality"] = "Qualité numérique utilisée par le tri par état.",
        ["interaction_reach_cells"] = "À quelle distance on peut ramasser ou toucher.",
        ["wander_speed_per_second"] = "De combien un habitant se déplace en une seconde.",
        ["lifespan_years"] = "L'âge atteint par un habitant avant de disparaître.",
        ["days_per_season"] = "Combien de jours durent le printemps, l'été, et les autres.",
        ["storm_incident_chance"] = "La chance qu'une tempête arrive à chaque saison.",
        ["simulation_radius_cells"] = "La zone autour du joueur qui vit en détail."
    };

    private static readonly Dictionary<string, string> Refusals = new(StringComparer.Ordinal)
    {
        ["content.cycle"] = "Des éléments se renvoient l'un à l'autre sans fin.",
        ["content.duplicate_id"] = "Deux éléments portent le même identifiant.",
        ["content.duplicate_reference"] = "Une référence est déclarée deux fois dans le même élément.",
        ["content.incompatible_content"] = "Ces éléments de monde sont géométriquement ou logiquement incompatibles.",
        ["content.entry_exists"] = "Un élément porte déjà cet identifiant.",
        ["content.era_on_era"] = "Une époque ne peut pas dépendre d'une autre époque.",
        ["content.invalid_document"] = "Ce fichier n'a pas la forme d'un document de contenu.",
        ["content.import_conflict"] = "Le pack importé contredit une entrée ou un bloc world déjà présent.",
        ["content.destination_exists"] = "La destination existe déjà ; utilisez --force pour la remplacer explicitement.",
        ["content.read_failed"] = "Le fichier n'a pas pu être lu.",
        ["content.invalid_id"] = "Cet identifiant n'est pas valide : minuscules, chiffres et points seulement.",
        ["content.invalid_parameter"] = "Ce réglage n'a pas la forme attendue.",
        ["content.missing_parameter"] = "Un réglage obligatoire manque.",
        ["content.missing_reference"] = "Cet élément renvoie à un autre qui n'existe pas.",
        ["content.not_found"] = "Cet élément n'est pas dans le fichier.",
        ["content.out_of_range"] = "La valeur sort des bornes autorisées.",
        ["content.parse_error"] = "Le fichier n'est pas lisible : sa forme est abîmée.",
        ["content.repair_required"] = "Le fichier doit être réparé avant de pouvoir servir.",
        ["content.save_failed"] = "L'enregistrement a échoué : le fichier n'a pas été modifié.",
        ["content.unsupported_activity"] = "Cette activité utilise une action ou un paramètre non pris en charge.",
        ["content.unsupported_job"] = "Ce métier utilise un paramètre non pris en charge.",
        ["content.unsupported_habit"] = "Cette habitude utilise un type ou un paramètre non pris en charge.",
        ["content.unknown_category"] = "Cette catégorie n'existe pas.",
        ["content.unknown_era"] = "Cette époque n'existe pas.",
        ["content.version_too_high"] = "Ce fichier vient d'une version plus récente du jeu.",
        ["content.editor_closed"] = "Aucun fichier n'est ouvert."
    };

    /// <summary>French name of a category, or the raw name made readable.</summary>
    public static string CategoryName(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
            return "Sans catégorie";

        var name = Categories.TryGetValue(category, out var known)
            ? known
            : Humanize(category);
        return name.Length == 0 ? "Catégorie sans nom" : name;
    }

    /// <summary>
    /// Name of an entry as the list shows it: its own label when it has one,
    /// otherwise the French name of a known entry, otherwise its last segment.
    /// </summary>
    public static string EntryName(string? id, string? label = null)
    {
        // A label that carries no letter and no digit is not a name: prefer the
        // identifier, which at least says something.
        if (!string.IsNullOrWhiteSpace(label) && HasSomethingToRead(label))
        {
            var trimmed = label.Trim();
            return char.ToUpperInvariant(trimmed[0]) + trimmed[1..];
        }

        if (!string.IsNullOrWhiteSpace(id) && Entries.TryGetValue(id, out var known))
            return known;

        var humanised = Humanize(id);
        return humanised.Length == 0 ? "Sans nom" : humanised;
    }

    private static bool HasSomethingToRead(string text)
        => text.Any(character => char.IsLetterOrDigit(character));

    /// <summary>
    /// French name of a parameter, or the raw key made readable. Never empty: a
    /// key made only of separators would otherwise leave a blank line in the panel
    /// with a field next to it and nothing to say what it changes.
    /// </summary>
    public static string ParameterName(string key)
    {
        var name = Parameters.TryGetValue(key, out var known) ? known : Humanize(key);
        return name.Length == 0 ? "Réglage sans nom" : name;
    }

    /// <summary>Unit or bounds to show next to the field, empty when there is none.</summary>
    public static string ParameterUnit(string key)
        => Units.TryGetValue(key, out var unit) ? unit : string.Empty;

    /// <summary>One line saying what the parameter does, empty when unknown.</summary>
    public static string ParameterHelp(string key)
        => Helps.TryGetValue(key, out var help) ? help : string.Empty;

    /// <summary>True for the three colour components, which the panel shows as sliders.</summary>
    public static bool IsColourComponent(string key)
        => key is "color_r" or "color_g" or "color_b";

    /// <summary>
    /// Turns an identifier into something readable: the last segment, underscores
    /// turned into spaces, first letter in capitals. "wander_speed_per_second"
    /// gives "Wander speed per second", "prehistoire.item.stone" gives "Stone".
    /// </summary>
    public static string Humanize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var text = raw.Trim();
        var lastDot = text.LastIndexOf('.');
        // An identifier that ends with a dot has no last segment, so there is
        // nothing readable to show: better an empty name than a stray dot.
        if (lastDot == text.Length - 1)
            return string.Empty;
        if (lastDot >= 0)
            text = text[(lastDot + 1)..];

        var words = text.Replace('_', ' ').Replace('-', ' ').Trim();
        // Nothing to read means no name: "***" or an emoji is not something to
        // show in a list, and the callers each have a fallback that says so.
        if (!HasSomethingToRead(words))
            return string.Empty;

        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>
    /// A refusal in plain French, with the technical line kept apart so that the
    /// person editing reads the sentence and whoever debugs reads the code.
    /// </summary>
    public static Explanation Explain(Error? error)
    {
        if (error is null)
            return new Explanation("Le fichier a été refusé.", null);

        var sentence = Refusals.TryGetValue(error.Code, out var known)
            ? known
            : "Le fichier a été refusé.";
        return new Explanation(sentence, $"{error.Code} - {error.Message}");
    }

    /// <summary>
    /// A refusal seen from the delete button. Same words as <see cref="Explain"/>,
    /// except when the catalog says a reference is missing: after a removal that
    /// almost always means the entry is still used somewhere.
    /// </summary>
    public static Explanation ExplainRemoval(Error? error)
    {
        if (error?.Code == "content.missing_reference")
            return new Explanation(
                "Cet élément est encore utilisé ailleurs : supprimez d'abord celui qui le référence.",
                $"{error.Code} - {error.Message}");

        return Explain(error);
    }

    /// <summary>What the panel shows for a refusal: a sentence, and the raw line under it.</summary>
    public readonly record struct Explanation(string Sentence, string? Detail);
}
