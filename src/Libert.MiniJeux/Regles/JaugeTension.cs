namespace Libert.MiniJeux.Regles;

/// <summary>
/// Marqueur de tension : maintenu, il monte ; relâché, il descend. Une dérive aléatoire
/// (tirée du générateur fourni, donc reproductible) le fait aussi bouger.
/// Le score est la part du temps passée dans la zone cible.
/// </summary>
public sealed class JaugeTension
{
    private const double VitesseMonter = 0.55;
    private const double VitesseDescendre = 0.45;
    private const double Derive = 0.12;
    private const double ProbabiliteInversionDerive = 0.01;

    private readonly Random _aleatoire;
    private double _sensDerive = 1.0;

    public JaugeTension(JaugeParametres zone, double duree, Random aleatoire)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(aleatoire);
        if (duree <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(duree), "La durée de tension doit être positive.");
        }

        Zone = zone;
        Duree = duree;
        _aleatoire = aleatoire;
    }

    public JaugeParametres Zone { get; }

    public double Duree { get; }

    /// <summary>Position du marqueur, entre 0 et 1.</summary>
    public double Marqueur { get; private set; } = 0.5;

    /// <summary>Vrai tant que le joueur maintient l'action.</summary>
    public bool Maintenue { get; set; }

    /// <summary>Temps écoulé, plafonné à la durée.</summary>
    public double Temps { get; private set; }

    /// <summary>Temps passé dans la zone, en secondes.</summary>
    public double TempsDansZone { get; private set; }

    public bool Terminee => Temps >= Duree;

    public void Avancer(double dt)
    {
        if (dt <= 0 || Terminee)
        {
            return;
        }

        double pas = Math.Min(dt, Duree - Temps);
        double deplacement = (Maintenue ? VitesseMonter : -VitesseDescendre) + _sensDerive * Derive;
        Marqueur = Math.Clamp(Marqueur + deplacement * pas, 0.0, 1.0);

        if (Marqueur >= 1.0)
        {
            _sensDerive = -1.0;
        }
        else if (Marqueur <= 0.0)
        {
            _sensDerive = 1.0;
        }
        else if (_aleatoire.NextDouble() < ProbabiliteInversionDerive)
        {
            _sensDerive = -_sensDerive;
        }

        Temps += pas;
        if (Math.Abs(Marqueur - Zone.Centre) <= Zone.Largeur / 2.0)
        {
            TempsDansZone += pas;
        }
    }

    /// <summary>Score : part du temps passée dans la zone, entre 0 et 1.</summary>
    public double Score() => Math.Clamp(TempsDansZone / Duree, 0.0, 1.0);
}
