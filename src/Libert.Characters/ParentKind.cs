namespace Libert.Characters;

/// <summary>
/// Nature of a parent link toward a child. Filiation, adoption and
/// guardianship stay distinct notions (ARCH-001 §9); custody and
/// succession rules come with the era-specific systems, later.
/// </summary>
public enum ParentKind : byte
{
    Biological = 0,
    Adoptive = 1,
    Guardian = 2,
}
