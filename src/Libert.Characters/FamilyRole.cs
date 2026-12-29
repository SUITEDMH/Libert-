namespace Libert.Characters;

/// <summary>
/// Role of a character inside a family. Head carries authority and Guardian
/// carries family custody/guard. Guardian here is deliberately distinct from
/// <see cref="ParentKind.Guardian"/>, which describes tutelle in a lineage.
/// </summary>
public enum FamilyRole : byte
{
    Member = 0,
    Head = 1,
    Guardian = 2,
}
