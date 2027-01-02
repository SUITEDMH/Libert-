namespace Libert.MiniJeux.Regles;

/// <summary>
/// Suite de directions à reproduire dans l'ordre. Une mauvaise direction compte une erreur
/// et n'avance pas. Le score baisse d'une fraction de la suite par erreur.
/// </summary>
public sealed class SequenceGestes
{
    public SequenceGestes(IReadOnlyList<string> cible)
    {
        ArgumentNullException.ThrowIfNull(cible);
        if (cible.Count == 0)
        {
            throw new ArgumentException("Une séquence ne peut pas être vide.", nameof(cible));
        }

        Cible = cible;
    }

    public IReadOnlyList<string> Cible { get; }

    /// <summary>Nombre de directions déjà reproduites correctement.</summary>
    public int Index { get; private set; }

    public int Erreurs { get; private set; }

    public bool Terminee => Index >= Cible.Count;

    /// <summary>Enregistre une direction. Vrai si elle était attendue.</summary>
    public bool Appuyer(string direction)
    {
        ArgumentNullException.ThrowIfNull(direction);
        if (Terminee)
        {
            return false;
        }

        if (string.Equals(Cible[Index], direction, StringComparison.Ordinal))
        {
            Index++;
            return true;
        }

        Erreurs++;
        return false;
    }

    public double Score() => Math.Clamp(1.0 - (double)Erreurs / Cible.Count, 0.0, 1.0);
}
