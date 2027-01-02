namespace Libert.MiniJeux;

/// <summary>
/// Contenu de mini-jeu refusé. Le code est stable et sert aux tests et aux journaux ;
/// le message, en français, décrit la cause pour l'auteur du contenu.
/// </summary>
public sealed class MiniJeuContenuException : Exception
{
    public MiniJeuContenuException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}
