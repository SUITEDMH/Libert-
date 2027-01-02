namespace Libert.Conduite;

/// <summary>
/// Boîte automatique à rapports discrets. Règle pure : elle ne lit ni le temps ni la physique.
/// Le changement de rapport utilise deux seuils de régime (montée et descente) et refuse une
/// rétrogradation qui ferait dépasser le régime de coupure, pour éviter les va-et-vient.
/// </summary>
public sealed class BoiteAutomatique
{
    private readonly double[] _rapports;

    /// <summary>Crée une boîte avec les rapports (du premier au dernier, décroissants).</summary>
    public BoiteAutomatique(
        IReadOnlyList<double> rapports,
        double regimeMontee = 5500,
        double regimeDescente = 2200,
        double regimeCoupure = 6500)
    {
        ArgumentNullException.ThrowIfNull(rapports);
        if (rapports.Count < 2)
        {
            throw new ArgumentException("Une boîte automatique a au moins deux rapports.", nameof(rapports));
        }

        for (int i = 0; i < rapports.Count; i++)
        {
            if (!(rapports[i] > 0) || double.IsInfinity(rapports[i]))
            {
                throw new ArgumentOutOfRangeException(nameof(rapports), "Chaque rapport doit être strictement positif et fini.");
            }

            if (i > 0 && rapports[i] >= rapports[i - 1])
            {
                throw new ArgumentException("Les rapports doivent décroître strictement.", nameof(rapports));
            }
        }

        if (!(regimeDescente > 0) || !(regimeMontee > regimeDescente) || !(regimeCoupure > regimeMontee))
        {
            throw new ArgumentOutOfRangeException(nameof(regimeMontee), "Les régimes doivent respecter descente < montée < coupure.");
        }

        _rapports = rapports.ToArray();
        RegimeMontee = regimeMontee;
        RegimeDescente = regimeDescente;
        RegimeCoupure = regimeCoupure;
    }

    /// <summary>Nombre de rapports, marche arrière exclue.</summary>
    public int NombreRapports => _rapports.Length;

    /// <summary>Régime (tr/min) au-delà duquel on passe au rapport supérieur.</summary>
    public double RegimeMontee { get; }

    /// <summary>Régime (tr/min) en dessous duquel on passe au rapport inférieur.</summary>
    public double RegimeDescente { get; }

    /// <summary>Régime (tr/min) de coupure moteur.</summary>
    public double RegimeCoupure { get; }

    /// <summary>
    /// Renvoie le rapport à engager (index, 0 = premier). Entrées : rapport actuel et régime moteur.
    /// </summary>
    public int Choisir(int rapportActuel, double regime)
    {
        if (rapportActuel < 0 || rapportActuel >= _rapports.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(rapportActuel));
        }

        if (!double.IsFinite(regime) || regime < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(regime), "Le régime doit être un nombre fini positif.");
        }

        if (regime >= RegimeMontee && rapportActuel < _rapports.Length - 1)
        {
            return rapportActuel + 1;
        }

        if (regime <= RegimeDescente && rapportActuel > 0)
        {
            // Régime projeté après rétrogradation : il ne doit pas toucher la coupure.
            double projete = regime * _rapports[rapportActuel - 1] / _rapports[rapportActuel];
            if (projete < RegimeMontee && projete < RegimeCoupure)
            {
                return rapportActuel - 1;
            }
        }

        return rapportActuel;
    }
}
