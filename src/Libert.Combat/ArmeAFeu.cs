namespace Libert.Combat;

/// <summary>
/// Arme à feu : cadence, munitions, rechargement, recul et dispersion. Règles pures, temps en
/// secondes fourni par l'appelant. Le tirage aléatoire vient d'un <see cref="Random"/> injecté, pour
/// que le même scénario donne le même résultat. Réglages provisoires, à valider par le design.
/// </summary>
public sealed class ArmeAFeu
{
    /// <summary>Crée une arme. Les paramètres doivent être strictement positifs, sauf indication.</summary>
    public ArmeAFeu(
        int capaciteChargeur,
        double intervalleTirSecondes,
        double dureeRechargementSecondes,
        double dispersionDeBaseDegres,
        double recul,
        double recuperationRecul)
    {
        if (capaciteChargeur <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capaciteChargeur));
        }

        if (!(intervalleTirSecondes > 0) || !(dureeRechargementSecondes > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(intervalleTirSecondes), "Les durées doivent être strictement positives.");
        }

        if (!(dispersionDeBaseDegres >= 0) || !(recul >= 0) || !(recuperationRecul > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(dispersionDeBaseDegres), "Dispersion et recul ne sont pas négatifs ; la récupération est strictement positive.");
        }

        CapaciteChargeur = capaciteChargeur;
        IntervalleTir = intervalleTirSecondes;
        DureeRechargement = dureeRechargementSecondes;
        DispersionDeBase = dispersionDeBaseDegres;
        Recul = recul;
        RecuperationRecul = recuperationRecul;
        Munitions = capaciteChargeur;
        DernierTir = double.NegativeInfinity;
    }

    /// <summary>Capacité du chargeur, en cartouches.</summary>
    public int CapaciteChargeur { get; }

    /// <summary>Intervalle minimal entre deux tirs, en secondes.</summary>
    public double IntervalleTir { get; }

    /// <summary>Durée d'un rechargement complet, en secondes.</summary>
    public double DureeRechargement { get; }

    /// <summary>Dispersion de base, en degrés.</summary>
    public double DispersionDeBase { get; }

    /// <summary>Recul ajouté à la dispersion à chaque tir, en degrés.</summary>
    public double Recul { get; }

    /// <summary>Vitesse de retour du recul, en degrés par seconde.</summary>
    public double RecuperationRecul { get; }

    /// <summary>Cartouches restantes dans le chargeur.</summary>
    public int Munitions { get; private set; }

    /// <summary>Recul courant, en degrés.</summary>
    public double ReculCourant { get; private set; }

    private double DernierTir { get; set; }

    /// <summary>Instant du tir précédent, en secondes. Négatif infini avant le premier tir.</summary>
    public double InstantDernierTir => DernierTir;

    /// <summary>Résultat d'une tentative de tir.</summary>
    public enum ResultatTir
    {
        /// <summary>Le tir est parti.</summary>
        Tire,

        /// <summary>L'intervalle minimal n'est pas écoulé.</summary>
        CadenceTropRapide,

        /// <summary>Le chargeur est vide : il faut recharger.</summary>
        ChargeurVide,
    }

    /// <summary>
    /// Tente un tir à l'instant <paramref name="maintenant"/>. Si le tir part, renvoie la déviation
    /// tirée au hasard (en degrés, signée) dans la dispersion courante.
    /// </summary>
    public ResultatTir Tirer(double maintenant, Random aleatoire, out double deviationDegres)
    {
        ArgumentNullException.ThrowIfNull(aleatoire);
        if (!double.IsFinite(maintenant))
        {
            throw new ArgumentOutOfRangeException(nameof(maintenant));
        }

        deviationDegres = 0.0;
        if (Munitions <= 0)
        {
            return ResultatTir.ChargeurVide;
        }

        if (maintenant - DernierTir < IntervalleTir)
        {
            return ResultatTir.CadenceTropRapide;
        }

        ReculCourant = RecuperationCourante(maintenant);
        double dispersion = DispersionDeBase + ReculCourant;
        deviationDegres = (aleatoire.NextDouble() * 2.0 - 1.0) * dispersion;

        Munitions--;
        ReculCourant += Recul;
        DernierTir = maintenant;
        return ResultatTir.Tire;
    }

    /// <summary>Recharge le chargeur à partir de l'instant donné ; renvoie l'instant où il est prêt.</summary>
    public double Recharger(double maintenant)
    {
        if (!double.IsFinite(maintenant))
        {
            throw new ArgumentOutOfRangeException(nameof(maintenant));
        }

        Munitions = CapaciteChargeur;
        return maintenant + DureeRechargement;
    }

    /// <summary>Recul restant à l'instant donné : il redescend linéairement jusqu'à zéro.</summary>
    private double RecuperationCourante(double maintenant)
    {
        if (double.IsNegativeInfinity(DernierTir))
        {
            return 0.0;
        }

        double ecoule = Math.Max(0.0, maintenant - DernierTir);
        return Math.Max(0.0, ReculCourant - RecuperationRecul * ecoule);
    }
}
