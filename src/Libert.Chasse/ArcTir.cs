namespace Libert.Chasse;

/// <summary>
/// Tir à l'arc : la tension monte pendant que le joueur maintient la corde, et le relâchement
/// donne une puissance et une déviation. La précision est maximale à la tension idéale et baisse
/// quand on s'en écarte. La stabilité (0 à 1, par exemple selon l'allure à cheval) réduit la
/// précision. Réglages provisoires, à valider par le design.
/// </summary>
public sealed class ArcTir
{
    /// <summary>Tension idéale, dans [0 ; 1].</summary>
    public const double TensionIdeale = 0.7;

    /// <summary>Écart de tension à partir duquel la précision tombe à zéro.</summary>
    public const double EcartMaximal = 0.3;

    /// <summary>Déviation maximale d'une flèche mal tendue, en degrés.</summary>
    public const double DeviationMaximaleDegres = 6.0;

    /// <summary>Crée un arc. La tension augmente de <paramref name="vitesseTension"/> par seconde.</summary>
    public ArcTir(double vitesseTension = 0.5)
    {
        if (!(vitesseTension > 0) || !double.IsFinite(vitesseTension))
        {
            throw new ArgumentOutOfRangeException(nameof(vitesseTension));
        }

        VitesseTension = vitesseTension;
    }

    /// <summary>Vitesse de montée de la tension, par seconde.</summary>
    public double VitesseTension { get; }

    /// <summary>Tension courante, dans [0 ; 1].</summary>
    public double Tension { get; private set; }

    /// <summary>Fait monter la tension pendant <paramref name="dt"/> secondes, jusqu'à 1.</summary>
    public void Tendre(double dt)
    {
        if (!(dt >= 0) || !double.IsFinite(dt))
        {
            throw new ArgumentOutOfRangeException(nameof(dt));
        }

        Tension = Math.Min(1.0, Tension + VitesseTension * dt);
    }

    /// <summary>Relâche la corde et renvoie la précision et la déviation du tir.</summary>
    public (double Precision, double DeviationDegres) Relacher(double stabilite, Random aleatoire)
    {
        ArgumentNullException.ThrowIfNull(aleatoire);
        if (!double.IsFinite(stabilite))
        {
            throw new ArgumentOutOfRangeException(nameof(stabilite));
        }

        double ecart = Math.Abs(Tension - TensionIdeale);
        double precisionTension = Math.Clamp(1.0 - ecart / EcartMaximal, 0.0, 1.0);
        double precision = precisionTension * Math.Clamp(stabilite, 0.0, 1.0);

        double amplitude = (1.0 - precision) * DeviationMaximaleDegres;
        double deviation = (aleatoire.NextDouble() * 2.0 - 1.0) * amplitude;

        Tension = 0.0;
        return (precision, deviation);
    }
}
