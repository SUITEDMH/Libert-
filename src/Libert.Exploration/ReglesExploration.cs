namespace Libert.Exploration;

/// <summary>
/// Orientation : le joueur arrête un curseur qui oscille. La note vaut 1 au centre de la zone
/// cible et tombe linéairement à 0 à la tolérance. Le centre est dans [0 ; 1].
/// </summary>
public static class Orientation
{
    public static double Score(double position, double centre, double tolerance)
    {
        if (!double.IsFinite(position) || !double.IsFinite(centre) || !(tolerance > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance));
        }

        double ecart = Math.Abs(position - centre);
        return Math.Clamp(1.0 - ecart / tolerance, 0.0, 1.0);
    }
}

/// <summary>
/// Franchissement : le joueur reproduit une suite de gestes d'escalade. Chaque geste compte s'il
/// est à la bonne place. La note est la part des gestes justes. Un geste absent compte comme faux.
/// </summary>
public static class Franchissement
{
    public static double Score(IReadOnlyList<string> attendu, IReadOnlyList<string> saisi)
    {
        ArgumentNullException.ThrowIfNull(attendu);
        ArgumentNullException.ThrowIfNull(saisi);
        if (attendu.Count == 0)
        {
            throw new ArgumentException("La suite attendue est vide.", nameof(attendu));
        }

        int justes = 0;
        for (int i = 0; i < attendu.Count && i < saisi.Count; i++)
        {
            if (string.Equals(attendu[i], saisi[i], StringComparison.Ordinal))
            {
                justes++;
            }
        }

        return (double)justes / attendu.Count;
    }
}

/// <summary>
/// Abri : un seul choix parmi des options. La note vaut 1 si le choix est le bon, 0 sinon.
/// </summary>
public static class Abri
{
    public static double Score(IReadOnlyList<string> options, string bonne, string choisie)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.Contains(bonne, StringComparer.Ordinal))
        {
            throw new ArgumentException("La bonne réponse n'est pas une option.", nameof(bonne));
        }

        return string.Equals(choisie, bonne, StringComparison.Ordinal) ? 1.0 : 0.0;
    }
}
