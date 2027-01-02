namespace Libert.Chasse;

/// <summary>
/// Piège à animaux. Règle pure : chaque visite d'un animal est un tirage sur un <see cref="Random"/>
/// injecté. La chance de capture dépend de l'appât, et elle baisse avec le temps passé depuis la pose.
/// Le piège s'use à chaque capture. Réglages provisoires, à valider par le design.
/// </summary>
public sealed class Piege
{
    /// <summary>Durée, en secondes, au-delà de laquelle un appât n'attire plus.</summary>
    public const double DureeAppat = 600.0;

    /// <summary>Crée un piège. La chance de base est une probabilité dans ]0 ; 1].</summary>
    public Piege(double chanceDeBase, int durabilite)
    {
        if (!(chanceDeBase > 0) || chanceDeBase > 1 || !double.IsFinite(chanceDeBase))
        {
            throw new ArgumentOutOfRangeException(nameof(chanceDeBase), "La chance de base doit être dans ]0 ; 1].");
        }

        if (durabilite <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(durabilite));
        }

        ChanceDeBase = chanceDeBase;
        DurabiliteMax = durabilite;
        Durabilite = durabilite;
        Etat = EtatPiege.Vide;
    }

    /// <summary>États possibles d'un piège.</summary>
    public enum EtatPiege
    {
        /// <summary>Posé sans appât : il n'attire rien.</summary>
        Vide,

        /// <summary>Armé avec un appât : il peut capturer.</summary>
        Arme,

        /// <summary>Usé jusqu'à la casse : il ne peut plus être armé.</summary>
        Use,
    }

    /// <summary>Issue d'une visite du piège.</summary>
    public enum ResultatVisite
    {
        /// <summary>L'animal est passé sans se faire prendre.</summary>
        Passage,

        /// <summary>L'animal est capturé.</summary>
        Capture,

        /// <summary>Le piège n'est pas armé : aucune chance.</summary>
        PiegeInactif,
    }

    /// <summary>Chance de base d'une capture, dans ]0 ; 1].</summary>
    public double ChanceDeBase { get; }

    /// <summary>Durabilité maximale, en captures.</summary>
    public int DurabiliteMax { get; }

    /// <summary>Durabilité restante.</summary>
    public int Durabilite { get; private set; }

    /// <summary>État courant du piège.</summary>
    public EtatPiege Etat { get; private set; }

    /// <summary>Instant de la pose de l'appât, en secondes.</summary>
    public double InstantArmement { get; private set; }

    /// <summary>Qualité de l'appât, dans [0 ; 1].</summary>
    public double QualiteAppat { get; private set; }

    /// <summary>Arme le piège avec un appât de qualité donnée (0 à 1). Refusé si le piège est usé.</summary>
    public bool Armer(double maintenant, double qualiteAppat)
    {
        if (!double.IsFinite(maintenant))
        {
            throw new ArgumentOutOfRangeException(nameof(maintenant));
        }

        if (!double.IsFinite(qualiteAppat))
        {
            throw new ArgumentOutOfRangeException(nameof(qualiteAppat));
        }

        if (Etat == EtatPiege.Use)
        {
            return false;
        }

        QualiteAppat = Math.Clamp(qualiteAppat, 0.0, 1.0);
        InstantArmement = maintenant;
        Etat = EtatPiege.Arme;
        return true;
    }

    /// <summary>
    /// Probabilité de capture à l'instant donné : chance de base × qualité de l'appât × fraîcheur de
    /// l'appât. La fraîcheur baisse linéairement sur <see cref="DureeAppat"/>.
    /// </summary>
    public double ProbabiliteCapture(double maintenant)
    {
        if (Etat != EtatPiege.Arme)
        {
            return 0.0;
        }

        double ecoule = Math.Max(0.0, maintenant - InstantArmement);
        double fraicheur = Math.Max(0.0, 1.0 - ecoule / DureeAppat);
        return ChanceDeBase * QualiteAppat * fraicheur;
    }

    /// <summary>
    /// Un animal visite le piège. Capture tirée au sort ; une capture use le piège d'un cran.
    /// </summary>
    public ResultatVisite Visiter(double maintenant, Random aleatoire)
    {
        ArgumentNullException.ThrowIfNull(aleatoire);
        if (Etat != EtatPiege.Arme)
        {
            return ResultatVisite.PiegeInactif;
        }

        if (aleatoire.NextDouble() >= ProbabiliteCapture(maintenant))
        {
            return ResultatVisite.Passage;
        }

        Durabilite--;
        Etat = Durabilite <= 0 ? EtatPiege.Use : EtatPiege.Vide;
        return ResultatVisite.Capture;
    }
}
