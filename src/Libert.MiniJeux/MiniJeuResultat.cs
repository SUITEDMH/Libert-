namespace Libert.MiniJeux;

/// <summary>Score d'une étape terminée.</summary>
public sealed record EtapeScore(string EtapeId, double Score, bool Reussite, double Duree);

/// <summary>
/// Résultat d'une partie : ce que le monde principal lit pour appliquer les effets
/// (fatigue, réputation, revenus, objets, compétences). Le calcul est pur et reproductible.
/// </summary>
public sealed record MiniJeuResultat(
    string MiniJeuId,
    string Nom,
    bool Reussite,
    double Qualite,
    double Temps,
    double Fatigue,
    double Reputation,
    double Revenus,
    IReadOnlyList<string> Objets,
    IReadOnlyDictionary<string, double> Competences,
    IReadOnlyList<EtapeScore> Etapes,
    string Commentaire)
{
    /// <summary>Règles de récompense, appliquées à partir de la qualité (0 à 100).</summary>
    public static MiniJeuResultat Construire(MiniJeuDefinition definition, IReadOnlyList<EtapeScore> etapes, double tempsTotal)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(etapes);

        double qualite = etapes.Count == 0 ? 0.0 : etapes.Average(etape => Math.Clamp(etape.Score, 0.0, 1.0)) * 100.0;
        bool reussite = qualite >= definition.SeuilReussite;
        double facteurQualite = Math.Clamp(qualite / 100.0, 0.0, 1.5);

        double fatigue = 0.0;
        double reputation = 0.0;
        double revenus = 0.0;
        var competences = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (KeyValuePair<string, double> recompense in definition.Recompenses)
        {
            switch (recompense.Key)
            {
                case "fatigue":
                    fatigue = recompense.Value;
                    break;
                case "reputation":
                    reputation = recompense.Value * (reussite ? 1.0 : 0.4);
                    break;
                case "revenus":
                    revenus = recompense.Value * facteurQualite;
                    break;
                default:
                    competences[recompense.Key] = recompense.Value * facteurQualite;
                    break;
            }
        }

        var objets = new List<string>();
        if (reussite && !string.IsNullOrWhiteSpace(definition.Produit))
        {
            objets.Add(definition.Produit);
        }

        string commentaire = reussite
            ? "Travail de qualité : le geste et le jugement sont au niveau attendu."
            : "Le résultat est perfectible : le geste ou le jugement a manqué.";

        return new MiniJeuResultat(
            definition.Id,
            definition.Nom,
            reussite,
            qualite,
            tempsTotal,
            fatigue,
            reputation,
            revenus,
            objets,
            competences,
            etapes,
            commentaire);
    }
}
