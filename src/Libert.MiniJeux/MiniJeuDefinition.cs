namespace Libert.MiniJeux;

/// <summary>
/// Définition validée d'un mini-jeu, lue depuis un contenu versionné.
/// Un objet de ce type ne peut être obtenu que par <see cref="MiniJeuLecteur"/>,
/// qui refuse tout contenu incomplet ou inconnu.
/// </summary>
public sealed record MiniJeuDefinition(
    int Version,
    string Date,
    string Id,
    string Nom,
    string Description,
    string Categorie,
    bool Jouable,
    string? RaisonNonJouable,
    double SeuilReussite,
    string? Produit,
    IReadOnlyDictionary<string, double> Recompenses,
    IReadOnlyList<MiniJeuEtape> Etapes);
