namespace Libert.Combat;

/// <summary>
/// Fenêtre de frappe d'une attaque de mêlée. Le temps est mesuré depuis le début de l'attaque, en
/// secondes. Hors de la fenêtre, la frappe ne touche pas ; au centre, elle touche avec la qualité
/// maximale. Les valeurs sont des réglages provisoires, à valider par le design.
/// </summary>
public sealed class FenetreFrappe
{
    /// <summary>Crée une fenêtre de frappe. Le centre doit se trouver dans [debut ; fin].</summary>
    public FenetreFrappe(double debut, double fin)
    {
        if (!double.IsFinite(debut) || !double.IsFinite(fin) || debut < 0 || fin <= debut)
        {
            throw new ArgumentOutOfRangeException(nameof(debut), "La fenêtre doit être finie, positive, et fin > début.");
        }

        Debut = debut;
        Fin = fin;
    }

    /// <summary>Début de la fenêtre, en secondes depuis le début de l'attaque.</summary>
    public double Debut { get; }

    /// <summary>Fin de la fenêtre, en secondes depuis le début de l'attaque.</summary>
    public double Fin { get; }

    /// <summary>Qualité de la frappe dans [0 ; 1] : 1 au centre, 0 hors de la fenêtre.</summary>
    public double Qualite(double tempsDepuisAttaque)
    {
        if (!double.IsFinite(tempsDepuisAttaque))
        {
            throw new ArgumentOutOfRangeException(nameof(tempsDepuisAttaque));
        }

        if (tempsDepuisAttaque < Debut || tempsDepuisAttaque > Fin)
        {
            return 0.0;
        }

        double centre = (Debut + Fin) / 2.0;
        double demiLargeur = (Fin - Debut) / 2.0;
        return 1.0 - Math.Abs(tempsDepuisAttaque - centre) / demiLargeur;
    }
}

/// <summary>Style de combat : paramètres de données, jamais de code propre à un style.</summary>
public sealed class StyleCombat
{
    /// <summary>Crée un style après validation de ses paramètres.</summary>
    public StyleCombat(string identifiant, double porteeMetres, double multiplicateurDegats, double vitesseAttaque)
    {
        if (string.IsNullOrWhiteSpace(identifiant))
        {
            throw new ArgumentException("Un style doit avoir un identifiant.", nameof(identifiant));
        }

        if (!(porteeMetres > 0) || !double.IsFinite(porteeMetres))
        {
            throw new ArgumentOutOfRangeException(nameof(porteeMetres));
        }

        if (!(multiplicateurDegats > 0) || !double.IsFinite(multiplicateurDegats))
        {
            throw new ArgumentOutOfRangeException(nameof(multiplicateurDegats));
        }

        if (!(vitesseAttaque > 0) || !double.IsFinite(vitesseAttaque))
        {
            throw new ArgumentOutOfRangeException(nameof(vitesseAttaque));
        }

        Identifiant = identifiant;
        PorteeMetres = porteeMetres;
        MultiplicateurDegats = multiplicateurDegats;
        VitesseAttaque = vitesseAttaque;
    }

    /// <summary>Identifiant du style, utilisé par les fiches de contenu.</summary>
    public string Identifiant { get; }

    /// <summary>Portée d'une frappe, en mètres.</summary>
    public double PorteeMetres { get; }

    /// <summary>Multiplicateur appliqué aux dégâts de base.</summary>
    public double MultiplicateurDegats { get; }

    /// <summary>Vitesse relative d'attaque (1 = normale).</summary>
    public double VitesseAttaque { get; }
}

/// <summary>
/// Calcul des dégâts d'une frappe de mêlée. Pur : aucune lecture de l'état du monde.
/// </summary>
public static class CombatMelee
{
    /// <summary>Multiplicateur de dégâts quand l'attaquant est à cheval (réglage provisoire).</summary>
    public const double BonusMonte = 1.15;

    /// <summary>
    /// Dégâts d'une frappe : base × qualité du timing × style × bonus monté (si monté).
    /// La qualité est ramenée dans [0 ; 1]. Le résultat n'est jamais négatif.
    /// </summary>
    public static double Degats(double degatsBase, double qualiteTiming, StyleCombat style, bool monte)
    {
        ArgumentNullException.ThrowIfNull(style);
        if (!(degatsBase >= 0) || !double.IsFinite(degatsBase))
        {
            throw new ArgumentOutOfRangeException(nameof(degatsBase));
        }

        if (!double.IsFinite(qualiteTiming))
        {
            throw new ArgumentOutOfRangeException(nameof(qualiteTiming));
        }

        double qualite = Math.Clamp(qualiteTiming, 0.0, 1.0);
        double bonus = monte ? BonusMonte : 1.0;
        return degatsBase * qualite * style.MultiplicateurDegats * bonus;
    }

    /// <summary>
    /// Parade : une attaque adverse est parée si elle arrive dans la fenêtre de parade.
    /// Hors fenêtre, la part de dégâts reçue est entière.
    /// </summary>
    public static double DegatsRecus(double degatsAttaque, FenetreFrappe fenetreParade, double tempsDepuisAttaqueAdverse)
    {
        ArgumentNullException.ThrowIfNull(fenetreParade);
        if (!(degatsAttaque >= 0) || !double.IsFinite(degatsAttaque))
        {
            throw new ArgumentOutOfRangeException(nameof(degatsAttaque));
        }

        double qualite = fenetreParade.Qualite(tempsDepuisAttaqueAdverse);
        // Une parade parfaite annule l'attaque ; une parade limite réduit seulement ses dégâts.
        return degatsAttaque * (1.0 - qualite);
    }
}
