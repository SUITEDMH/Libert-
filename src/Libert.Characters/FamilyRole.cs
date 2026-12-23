namespace Libert.Characters;

/// <summary>
/// Role of a character inside a family. The head role exists as the seed of
/// succession rules, which the era-specific systems will define later.
/// </summary>
public enum FamilyRole : byte
{
    Member = 0,
    Head = 1,
}
