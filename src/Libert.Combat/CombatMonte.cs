namespace Libert.Combat;

/// <summary>
/// Combat monté : stabilité de l'attaquant selon l'allure du cheval. Règle pure, réglages provisoires.
/// Au pas, la stabilité est maximale ; au galop, elle baisse, ce qui allonge la dispersion des tirs
/// et réduit la précision des frappes.
/// </summary>
public static class CombatMonte
{
    /// <summary>Allure du cheval, du plus lent au plus rapide.</summary>
    public enum Allure
    {
        /// <summary>Immobile.</summary>
        Arret,

        /// <summary>Au pas.</summary>
        Pas,

        /// <summary>Au trot.</summary>
        Trot,

        /// <summary>Au galop.</summary>
        Galop,
    }

    /// <summary>
    /// Stabilité dans [0 ; 1] : 1 à l'arrêt ou au pas, 0,7 au trot, 0,4 au galop (réglage provisoire).
    /// </summary>
    public static double Stabilite(Allure allure) => allure switch
    {
        Allure.Arret => 1.0,
        Allure.Pas => 1.0,
        Allure.Trot => 0.7,
        Allure.Galop => 0.4,
        _ => throw new ArgumentOutOfRangeException(nameof(allure)),
    };

    /// <summary>
    /// Qualité effective d'une frappe ou d'un tir monté : qualité de base × stabilité.
    /// </summary>
    public static double QualiteEffective(double qualiteBase, Allure allure)
    {
        if (!double.IsFinite(qualiteBase))
        {
            throw new ArgumentOutOfRangeException(nameof(qualiteBase));
        }

        return Math.Clamp(qualiteBase, 0.0, 1.0) * Stabilite(allure);
    }
}
