namespace Libert.MiniJeux;

/// <summary>Types d'étapes reconnus par le moteur. Un type inconnu est refusé à la lecture.</summary>
public enum MiniJeuEtapeType
{
    /// <summary>Mise en place : un seul geste de validation.</summary>
    Preparation,

    /// <summary>Curseur qui oscille : le joueur valide dans la zone cible.</summary>
    Precision,

    /// <summary>Reproduction d'une suite de directions dans le bon ordre.</summary>
    Sequence,

    /// <summary>Lecture, réaction à un signal, ou maintien de tension selon le mode.</summary>
    Observation,

    /// <summary>Choix unique parmi des options.</summary>
    Diagnostic,

    /// <summary>Choix d'examens dans un budget limité, puis diagnostic.</summary>
    Examens,
}

/// <summary>Mode d'une étape d'observation.</summary>
public enum MiniJeuObservationMode
{
    /// <summary>Le joueur lit puis valide. Score plein.</summary>
    Lecture,

    /// <summary>Un signal apparaît à un instant aléatoire ; le score dépend du délai de réaction.</summary>
    Reaction,

    /// <summary>Le joueur maintient un marqueur dans la zone pendant la durée de l'étape.</summary>
    Tension,
}

/// <summary>Paramètres d'une zone cible : centre, largeur, vitesse de déplacement, tolérance.</summary>
public sealed record JaugeParametres(double Centre, double Largeur, double Vitesse, double Tolerance);

/// <summary>Étape validée d'un mini-jeu.</summary>
public sealed record MiniJeuEtape(
    string Id,
    MiniJeuEtapeType Type,
    string Titre,
    string Instruction,
    double Duree,
    double Seuil,
    MiniJeuObservationMode Mode,
    JaugeParametres? Jauge,
    IReadOnlyList<string> Sequence,
    IReadOnlyList<string> Options,
    string? Bonne,
    IReadOnlyList<string> Examens,
    int Budget,
    string? BonExamen,
    IReadOnlyList<string> Informations);
