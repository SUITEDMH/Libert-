using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Libert.MiniJeux;

/// <summary>
/// Lecture stricte des fiches de mini-jeu. Le lecteur refuse tout ce qu'il ne comprend pas :
/// version inconnue, champ inconnu, type d'étape inconnu, référence incohérente.
/// Il ne corrige jamais un contenu en silence.
/// </summary>
public static partial class MiniJeuLecteur
{
    /// <summary>Plus haute version de format que ce lecteur sait interpréter.</summary>
    public const int VersionMaximale = 1;

    private static readonly string[] ChampsRacine =
    [
        "version", "date", "id", "nom", "description", "categorie", "jouable", "raison_non_jouable",
        "seuil_reussite", "produit", "recompenses", "etapes", "tags",
    ];

    private static readonly string[] ChampsEtape =
    [
        "id", "type", "titre", "instruction", "duree", "seuil", "mode", "centre", "largeur",
        "vitesse", "tolerance", "sequence", "options", "bonne", "examens", "budget", "bon_examen",
        "informations",
    ];

    private static readonly string[] Directions = ["gauche", "haut", "droite", "bas"];

    [GeneratedRegex("^[a-z0-9_]+$", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifiantValide();

    [GeneratedRegex("^[a-z][a-z_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CleRecompense();

    /// <summary>Lit une fiche JSON. Lève <see cref="MiniJeuContenuException"/> si elle est refusée.</summary>
    public static MiniJeuDefinition Lire(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
            });
        }
        catch (JsonException erreur)
        {
            throw new MiniJeuContenuException("minijeu.json_invalide", "JSON invalide : " + erreur.Message);
        }

        using (document)
        {
            JsonElement racine = document.RootElement;
            if (racine.ValueKind != JsonValueKind.Object)
            {
                throw new MiniJeuContenuException("minijeu.racine", "La fiche doit être un objet JSON.");
            }

            VerifierChamps(racine, ChampsRacine, "fiche");

            int version = LireEntierPositif(racine, "version", "fiche");
            if (version > VersionMaximale)
            {
                throw new MiniJeuContenuException(
                    "minijeu.version_inconnue",
                    $"Version {version} inconnue : ce lecteur interprète jusqu'à la version {VersionMaximale}.");
            }

            string date = LireTexte(racine, "date", "fiche");
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                throw new MiniJeuContenuException("minijeu.date", $"Date ISO 8601 attendue (AAAA-MM-JJ) : « {date} ».");
            }

            string id = LireIdentifiant(racine, "id", "fiche");
            string nom = LireTexte(racine, "nom", id);
            string description = LireTexte(racine, "description", id);
            string categorie = LireTexte(racine, "categorie", id);
            bool jouable = LireBooleen(racine, "jouable", id);

            string? raison = null;
            if (racine.TryGetProperty("raison_non_jouable", out JsonElement raisonElement))
            {
                raison = LireTexteDirect(raisonElement, "raison_non_jouable", id);
            }
            if (!jouable && raison is null)
            {
                throw new MiniJeuContenuException("minijeu.raison", $"{id} : une fiche non jouable doit donner sa raison.");
            }

            double seuil = LireNombre(racine, "seuil_reussite", id);
            if (seuil < 0 || seuil > 100)
            {
                throw new MiniJeuContenuException("minijeu.seuil", $"{id} : seuil_reussite hors de 0 à 100.");
            }

            string? produit = null;
            if (racine.TryGetProperty("produit", out JsonElement produitElement))
            {
                produit = LireTexteDirect(produitElement, "produit", id);
            }

            if (racine.TryGetProperty("tags", out JsonElement tags))
            {
                _ = LireListeTextesDirect(tags, "tags", id);
            }

            IReadOnlyDictionary<string, double> recompenses = LireRecompenses(racine, id);
            IReadOnlyList<MiniJeuEtape> etapes = LireEtapes(racine, id);

            return new MiniJeuDefinition(
                version, date, id, nom, description, categorie, jouable, raison,
                seuil, produit, recompenses, etapes);
        }
    }

    private static IReadOnlyDictionary<string, double> LireRecompenses(JsonElement racine, string id)
    {
        var resultat = new Dictionary<string, double>(StringComparer.Ordinal);
        if (!racine.TryGetProperty("recompenses", out JsonElement elements) || elements.ValueKind != JsonValueKind.Object)
        {
            throw new MiniJeuContenuException("minijeu.recompenses", $"{id} : recompenses doit être un objet.");
        }

        foreach (JsonProperty propriete in elements.EnumerateObject())
        {
            if (!CleRecompense().IsMatch(propriete.Name))
            {
                throw new MiniJeuContenuException("minijeu.cle", $"{id} : clé de récompense invalide « {propriete.Name} ».");
            }
            if (propriete.Value.ValueKind != JsonValueKind.Number)
            {
                throw new MiniJeuContenuException("minijeu.nombre", $"{id} : la récompense « {propriete.Name} » doit être un nombre.");
            }
            resultat[propriete.Name] = propriete.Value.GetDouble();
        }

        return resultat;
    }

    private static IReadOnlyList<MiniJeuEtape> LireEtapes(JsonElement racine, string id)
    {
        if (!racine.TryGetProperty("etapes", out JsonElement elements) || elements.ValueKind != JsonValueKind.Array)
        {
            throw new MiniJeuContenuException("minijeu.etapes", $"{id} : etapes doit être une liste.");
        }

        var etapes = new List<MiniJeuEtape>();
        var identifiants = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement element in elements.EnumerateArray())
        {
            MiniJeuEtape etape = LireEtape(element, id);
            if (!identifiants.Add(etape.Id))
            {
                throw new MiniJeuContenuException("minijeu.etape_doublon", $"{id} : identifiant d'étape en double « {etape.Id} ».");
            }
            etapes.Add(etape);
        }

        if (etapes.Count == 0 || etapes.Count > 12)
        {
            throw new MiniJeuContenuException("minijeu.etapes_nombre", $"{id} : une fiche a entre 1 et 12 étapes.");
        }

        return etapes;
    }

    private static MiniJeuEtape LireEtape(JsonElement element, string id)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new MiniJeuContenuException("minijeu.etape", $"{id} : chaque étape doit être un objet.");
        }

        VerifierChamps(element, ChampsEtape, id);

        string identifiant = LireIdentifiant(element, "id", id);
        string contexte = id + "/" + identifiant;
        MiniJeuEtapeType type = LireTypeEtape(element, contexte);
        string titre = LireTexte(element, "titre", contexte);
        string instruction = LireTexte(element, "instruction", contexte);
        double duree = LireNombre(element, "duree", contexte);
        if (duree <= 0 || duree > 120)
        {
            throw new MiniJeuContenuException("minijeu.duree", $"{contexte} : durée entre 0 et 120 secondes.");
        }
        double seuil = LireNombre(element, "seuil", contexte);
        if (seuil < 0 || seuil > 1)
        {
            throw new MiniJeuContenuException("minijeu.seuil_etape", $"{contexte} : seuil entre 0 et 1.");
        }

        MiniJeuObservationMode mode = MiniJeuObservationMode.Lecture;
        if (type == MiniJeuEtapeType.Observation)
        {
            mode = LireModeObservation(element, contexte);
        }

        JaugeParametres? jauge = null;
        if (type == MiniJeuEtapeType.Precision || (type == MiniJeuEtapeType.Observation && mode == MiniJeuObservationMode.Tension))
        {
            jauge = new JaugeParametres(
                LireFraction(element, "centre", contexte),
                LireFraction(element, "largeur", contexte),
                LireNombreOptionnel(element, "vitesse", contexte, 0.5, 0.05, 5.0),
                LireNombreOptionnel(element, "tolerance", contexte, 0.3, 0.02, 1.0));
            if (jauge.Largeur < 0.02)
            {
                throw new MiniJeuContenuException("minijeu.largeur", $"{contexte} : largeur de zone trop petite.");
            }
        }

        IReadOnlyList<string> sequence = [];
        if (type == MiniJeuEtapeType.Sequence)
        {
            sequence = LireListeTextes(element, "sequence", contexte);
            if (sequence.Count < 2 || sequence.Count > 12 || sequence.Any(direction => !Directions.Contains(direction)))
            {
                throw new MiniJeuContenuException(
                    "minijeu.sequence",
                    $"{contexte} : une séquence compte 2 à 12 directions parmi {string.Join(", ", Directions)}.");
            }
        }

        IReadOnlyList<string> options = [];
        string? bonne = null;
        if (type == MiniJeuEtapeType.Diagnostic)
        {
            options = LireListeTextes(element, "options", contexte);
            bonne = LireTexte(element, "bonne", contexte);
            if (options.Count < 2 || !options.Contains(bonne))
            {
                throw new MiniJeuContenuException("minijeu.options", $"{contexte} : il faut au moins deux options, dont la bonne.");
            }
        }

        IReadOnlyList<string> examens = [];
        int budget = 0;
        string? bonExamen = null;
        if (type == MiniJeuEtapeType.Examens)
        {
            examens = LireListeTextes(element, "examens", contexte);
            budget = (int)LireNombreOptionnel(element, "budget", contexte, 1, 1, 10);
            bonExamen = LireTexte(element, "bon_examen", contexte);
            if (examens.Count < 2 || !examens.Contains(bonExamen) || budget > examens.Count)
            {
                throw new MiniJeuContenuException("minijeu.examens", $"{contexte} : examens, budget et bon examen incohérents.");
            }
        }

        IReadOnlyList<string> informations = [];
        if (element.TryGetProperty("informations", out JsonElement infos))
        {
            informations = LireListeTextesDirect(infos, "informations", contexte);
        }

        return new MiniJeuEtape(
            identifiant, type, titre, instruction, duree, seuil, mode, jauge,
            sequence, options, bonne, examens, budget, bonExamen, informations);
    }

    private static MiniJeuEtapeType LireTypeEtape(JsonElement element, string contexte)
    {
        string type = LireTexte(element, "type", contexte);
        return type switch
        {
            "preparation" => MiniJeuEtapeType.Preparation,
            "precision" => MiniJeuEtapeType.Precision,
            "sequence" => MiniJeuEtapeType.Sequence,
            "observation" => MiniJeuEtapeType.Observation,
            "diagnostic" => MiniJeuEtapeType.Diagnostic,
            "examens" => MiniJeuEtapeType.Examens,
            _ => throw new MiniJeuContenuException("minijeu.type_etape", $"{contexte} : type d'étape inconnu « {type} »."),
        };
    }

    private static MiniJeuObservationMode LireModeObservation(JsonElement element, string contexte)
    {
        string mode = LireTexte(element, "mode", contexte);
        return mode switch
        {
            "lecture" => MiniJeuObservationMode.Lecture,
            "reaction" => MiniJeuObservationMode.Reaction,
            "tension" => MiniJeuObservationMode.Tension,
            _ => throw new MiniJeuContenuException("minijeu.mode", $"{contexte} : mode d'observation inconnu « {mode} »."),
        };
    }

    private static void VerifierChamps(JsonElement objet, string[] champsConnus, string contexte)
    {
        foreach (JsonProperty propriete in objet.EnumerateObject())
        {
            if (Array.IndexOf(champsConnus, propriete.Name) < 0)
            {
                throw new MiniJeuContenuException("minijeu.champ_inconnu", $"{contexte} : champ inconnu « {propriete.Name} ».");
            }
        }
    }

    private static int LireEntierPositif(JsonElement objet, string champ, string contexte)
    {
        double valeur = LireNombre(objet, champ, contexte);
        if (valeur < 1 || valeur != Math.Floor(valeur))
        {
            throw new MiniJeuContenuException("minijeu.version", $"{contexte} : {champ} doit être un entier strictement positif.");
        }
        return (int)valeur;
    }

    private static string LireIdentifiant(JsonElement objet, string champ, string contexte)
    {
        string valeur = LireTexte(objet, champ, contexte);
        if (!IdentifiantValide().IsMatch(valeur))
        {
            throw new MiniJeuContenuException("minijeu.identifiant", $"{contexte} : identifiant « {valeur} » invalide (minuscules, chiffres, _).");
        }
        return valeur;
    }

    private static string LireTexte(JsonElement objet, string champ, string contexte)
    {
        if (!objet.TryGetProperty(champ, out JsonElement element))
        {
            throw new MiniJeuContenuException("minijeu.manquant", $"{contexte} : champ obligatoire « {champ} » absent.");
        }
        return LireTexteDirect(element, champ, contexte);
    }

    private static string LireTexteDirect(JsonElement element, string champ, string contexte)
    {
        if (element.ValueKind != JsonValueKind.String)
        {
            throw new MiniJeuContenuException("minijeu.texte", $"{contexte} : « {champ} » doit être un texte.");
        }
        string valeur = element.GetString() ?? string.Empty;
        if (valeur.Trim().Length == 0)
        {
            throw new MiniJeuContenuException("minijeu.texte_vide", $"{contexte} : « {champ} » ne doit pas être vide.");
        }
        return valeur;
    }

    private static bool LireBooleen(JsonElement objet, string champ, string contexte)
    {
        if (!objet.TryGetProperty(champ, out JsonElement element) || element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new MiniJeuContenuException("minijeu.booleen", $"{contexte} : « {champ} » doit être vrai ou faux.");
        }
        return element.GetBoolean();
    }

    private static double LireNombre(JsonElement objet, string champ, string contexte)
    {
        if (!objet.TryGetProperty(champ, out JsonElement element) || element.ValueKind != JsonValueKind.Number)
        {
            throw new MiniJeuContenuException("minijeu.nombre", $"{contexte} : « {champ} » doit être un nombre.");
        }
        return element.GetDouble();
    }

    private static double LireNombreOptionnel(JsonElement objet, string champ, string contexte, double defaut, double min, double max)
    {
        if (!objet.TryGetProperty(champ, out JsonElement element))
        {
            return defaut;
        }
        if (element.ValueKind != JsonValueKind.Number)
        {
            throw new MiniJeuContenuException("minijeu.nombre", $"{contexte} : « {champ} » doit être un nombre.");
        }
        double valeur = element.GetDouble();
        if (valeur < min || valeur > max)
        {
            throw new MiniJeuContenuException("minijeu.borne", $"{contexte} : « {champ} » hors de {min} à {max}.");
        }
        return valeur;
    }

    private static double LireFraction(JsonElement objet, string champ, string contexte)
    {
        double valeur = LireNombre(objet, champ, contexte);
        if (valeur < 0 || valeur > 1)
        {
            throw new MiniJeuContenuException("minijeu.fraction", $"{contexte} : « {champ} » doit être entre 0 et 1.");
        }
        return valeur;
    }

    private static IReadOnlyList<string> LireListeTextes(JsonElement objet, string champ, string contexte)
    {
        if (!objet.TryGetProperty(champ, out JsonElement element))
        {
            throw new MiniJeuContenuException("minijeu.liste", $"{contexte} : « {champ} » doit être une liste.");
        }
        return LireListeTextesDirect(element, champ, contexte);
    }

    private static IReadOnlyList<string> LireListeTextesDirect(JsonElement element, string champ, string contexte)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new MiniJeuContenuException("minijeu.liste", $"{contexte} : « {champ} » doit être une liste.");
        }

        var resultat = new List<string>();
        foreach (JsonElement item in element.EnumerateArray())
        {
            resultat.Add(LireTexteDirect(item, champ, contexte));
        }
        return resultat;
    }
}
