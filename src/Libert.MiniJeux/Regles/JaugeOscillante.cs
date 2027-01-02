namespace Libert.MiniJeux.Regles;

/// <summary>
/// Curseur qui va-et-vient entre 0 et 1. Le score vaut 1 dans la zone centrale,
/// décroît linéairement dans la tolérance, puis vaut 0.
/// </summary>
public sealed class JaugeOscillante
{
    private double _direction = 1.0;

    public JaugeOscillante(JaugeParametres parametres)
    {
        ArgumentNullException.ThrowIfNull(parametres);
        Parametres = parametres;
    }

    public JaugeParametres Parametres { get; }

    /// <summary>Position du curseur, entre 0 et 1.</summary>
    public double Position { get; private set; }

    /// <summary>Fait avancer le curseur de <paramref name="dt"/> secondes, avec rebond aux bords.</summary>
    public void Avancer(double dt)
    {
        if (dt <= 0)
        {
            return;
        }

        Position += _direction * Parametres.Vitesse * dt;
        if (Position >= 1.0)
        {
            Position = 1.0;
            _direction = -1.0;
        }
        else if (Position <= 0.0)
        {
            Position = 0.0;
            _direction = 1.0;
        }
    }

    /// <summary>Score courant si le joueur valide maintenant.</summary>
    public double Score() => ScorePosition(Position, Parametres);

    /// <summary>Score d'une position donnée pour une zone donnée.</summary>
    public static double ScorePosition(double position, JaugeParametres parametres)
    {
        double distance = Math.Abs(position - parametres.Centre);
        double marge = parametres.Largeur / 2.0;
        double depassement = (distance - marge) / Math.Max(parametres.Tolerance, 0.001);
        return 1.0 - Math.Clamp(depassement, 0.0, 1.0);
    }
}
