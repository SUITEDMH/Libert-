namespace Libert.MiniJeux;

/// <summary>
/// Joueur scripté qui joue parfaitement une partie. Il sert aux tests automatiques et au test
/// headless de l'hôte Godot : il prouve qu'un contenu est jouable de bout en bout.
/// Il ne doit pas servir au jeu lui-même.
/// </summary>
public static class MiniJeuJoueurAutomatique
{
    private const double PasTemps = 0.01;
    private const int LimiteIterations = 200_000;

    /// <summary>Joue la partie jusqu'à son terme et renvoie le résultat.</summary>
    public static MiniJeuResultat JouerParfaitement(MiniJeuDefinition definition, Random aleatoire)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(aleatoire);

        var partie = new MiniJeuPartie(definition, aleatoire);
        partie.Demarrer();

        int iterations = 0;
        while (partie.Etat == MiniJeuEtatPartie.EnCours)
        {
            if (++iterations > LimiteIterations)
            {
                throw new InvalidOperationException($"Le joueur automatique ne termine pas « {definition.Id} ».");
            }

            MiniJeuEtape etape = partie.EtapeCourante!;
            switch (etape.Type)
            {
                case MiniJeuEtapeType.Preparation:
                    partie.Valider();
                    break;

                case MiniJeuEtapeType.Precision:
                    int indexPrecision = partie.IndexEtape;
                    AttendreZoneCible(partie);
                    if (partie.IndexEtape == indexPrecision)
                    {
                        partie.Valider();
                    }
                    break;

                case MiniJeuEtapeType.Sequence:
                    foreach (string direction in etape.Sequence)
                    {
                        partie.Direction(direction);
                    }
                    break;

                case MiniJeuEtapeType.Observation when etape.Mode == MiniJeuObservationMode.Lecture:
                    partie.Valider();
                    break;

                case MiniJeuEtapeType.Observation when etape.Mode == MiniJeuObservationMode.Reaction:
                    int indexReaction = partie.IndexEtape;
                    AttendreSignal(partie);
                    if (partie.IndexEtape == indexReaction)
                    {
                        partie.Valider();
                    }
                    break;

                case MiniJeuEtapeType.Observation:
                    TenirDansLaZone(partie, etape.Jauge!.Centre);
                    break;

                case MiniJeuEtapeType.Diagnostic:
                    partie.Choisir(etape.Options.ToList().IndexOf(etape.Bonne!));
                    break;

                case MiniJeuEtapeType.Examens:
                    partie.BasculerExamen(etape.BonExamen!);
                    partie.TerminerExamens();
                    break;
            }
        }

        return partie.Resultat();
    }

    private static void AttendreZoneCible(MiniJeuPartie partie)
    {
        int iterations = 0;
        while (partie.Jauge!.Score() < 0.99 && ++iterations < LimiteIterations)
        {
            partie.Avancer(PasTemps);
        }
    }

    private static void AttendreSignal(MiniJeuPartie partie)
    {
        int iterations = 0;
        while (!partie.SignalActif && ++iterations < LimiteIterations)
        {
            partie.Avancer(PasTemps);
        }
        // Réaction rapide : 0,1 s après le signal.
        for (int i = 0; i < 10; i++)
        {
            partie.Avancer(PasTemps);
        }
    }

    private static void TenirDansLaZone(MiniJeuPartie partie, double centre)
    {
        while (partie.Tension is { Terminee: false } tension)
        {
            partie.Maintenir(tension.Marqueur < centre);
            partie.Avancer(PasTemps);
        }
    }
}
