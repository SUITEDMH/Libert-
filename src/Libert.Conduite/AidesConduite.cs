namespace Libert.Conduite;

/// <summary>
/// Aides de freinage (anti-blocage) et de traction (antipatinage). Règles pures, entrées et
/// sorties dans [0 ; 1]. Le glissement est le rapport entre la vitesse de roue et la vitesse
/// réelle, sans unité : 0 = adhérence pleine, 1 = roue bloquée ou patinant sur place.
/// </summary>
public sealed class AidesConduite
{
    /// <summary>Glissement au-dessous duquel l'ABS ne touche à rien.</summary>
    public const double GlissementAbsDebut = 0.15;

    /// <summary>Glissement à partir duquel l'ABS relâche au minimum.</summary>
    public const double GlissementAbsFin = 0.25;

    /// <summary>Part minimale de freinage conservée par l'ABS, pour ne jamais lâcher complètement.</summary>
    public const double FreinageMinimal = 0.3;

    /// <summary>Glissement au-dessous duquel l'antipatinage laisse passer les gaz.</summary>
    public const double GlissementTractionDebut = 0.2;

    /// <summary>Glissement à partir duquel l'antipatinage coupe les gaz.</summary>
    public const double GlissementTractionFin = 0.4;

    /// <summary>Crée les aides avec leur activation.</summary>
    public AidesConduite(bool absActif = true, bool tractionActive = true)
    {
        AbsActif = absActif;
        TractionActive = tractionActive;
    }

    /// <summary>ABS actif : module la pression de freinage en cas de glissement.</summary>
    public bool AbsActif { get; }

    /// <summary>Antipatinage actif : module les gaz en cas de glissement des roues motrices.</summary>
    public bool TractionActive { get; }

    /// <summary>Freinage réellement transmis aux roues, à partir de la demande du joueur.</summary>
    public double FiltrerFreinage(double demande, double glissement)
    {
        demande = Borne01(demande, nameof(demande));
        glissement = Borne01(glissement, nameof(glissement));
        if (!AbsActif || glissement <= GlissementAbsDebut)
        {
            return demande;
        }

        if (glissement >= GlissementAbsFin)
        {
            return demande * FreinageMinimal;
        }

        double t = (glissement - GlissementAbsDebut) / (GlissementAbsFin - GlissementAbsDebut);
        double facteur = 1.0 - t * (1.0 - FreinageMinimal);
        return demande * facteur;
    }

    /// <summary>Gaz réellement transmis aux roues motrices, à partir de la demande du joueur.</summary>
    public double FiltrerGaz(double demande, double glissementMotrices)
    {
        demande = Borne01(demande, nameof(demande));
        glissementMotrices = Borne01(glissementMotrices, nameof(glissementMotrices));
        if (!TractionActive || glissementMotrices <= GlissementTractionDebut)
        {
            return demande;
        }

        if (glissementMotrices >= GlissementTractionFin)
        {
            return 0.0;
        }

        double t = (glissementMotrices - GlissementTractionDebut) / (GlissementTractionFin - GlissementTractionDebut);
        return demande * (1.0 - t);
    }

    private static double Borne01(double valeur, string nom)
    {
        if (!double.IsFinite(valeur))
        {
            throw new ArgumentOutOfRangeException(nom, "La valeur doit être un nombre fini.");
        }

        return Math.Clamp(valeur, 0.0, 1.0);
    }
}
