using Xunit;

namespace Libert.MiniJeux.Tests;

/// <summary>
/// Parties complètes : chaque fiche jouable doit pouvoir être gagnée, être reproductible,
/// et échouer quand le joueur ne fait rien.
/// </summary>
public sealed class MiniJeuPartieTests
{
    [Fact]
    public void Chaque_fiche_jouable_se_gagne_avec_un_joueur_parfait()
    {
        foreach (MiniJeuDefinition definition in MiniJeuFixtures.FichesJouables())
        {
            MiniJeuResultat resultat = MiniJeuJoueurAutomatique.JouerParfaitement(definition, new Random(2027));

            Assert.True(resultat.Reussite, $"{definition.Id} : qualité {resultat.Qualite:F1} sous le seuil {definition.SeuilReussite}");
            Assert.Equal(definition.Etapes.Count, resultat.Etapes.Count);
            Assert.True(resultat.Qualite >= 90.0, $"{definition.Id} : qualité trop basse pour un joueur parfait ({resultat.Qualite:F1})");
        }
    }

    [Fact]
    public void Une_meme_graine_donne_exactement_le_meme_resultat()
    {
        foreach (MiniJeuDefinition definition in MiniJeuFixtures.FichesJouables())
        {
            MiniJeuResultat premier = MiniJeuJoueurAutomatique.JouerParfaitement(definition, new Random(99));
            MiniJeuResultat second = MiniJeuJoueurAutomatique.JouerParfaitement(definition, new Random(99));

            Assert.Equal(premier.Qualite, second.Qualite);
            Assert.Equal(premier.Temps, second.Temps);
            Assert.Equal(premier.Etapes, second.Etapes);
        }
    }

    [Fact]
    public void Sans_aucune_action_la_partie_finit_a_zero()
    {
        MiniJeuDefinition definition = MiniJeuFixtures.FichesJouables().First(d => d.Id == "fabrication_cuisine");
        var partie = new MiniJeuPartie(definition, new Random(3));
        partie.Demarrer();

        int garde = 0;
        while (partie.Etat == MiniJeuEtatPartie.EnCours && ++garde < 100_000)
        {
            partie.Avancer(0.1);
        }

        Assert.Equal(MiniJeuEtatPartie.Terminee, partie.Etat);
        MiniJeuResultat resultat = partie.Resultat();
        Assert.False(resultat.Reussite);
        Assert.Equal(0.0, resultat.Qualite);
    }

    [Fact]
    public void Une_mauvaise_option_de_diagnostic_compte_zero()
    {
        MiniJeuDefinition definition = MiniJeuFixtures.FichesJouables().First(d => d.Id == "fabrication_cuisine");
        var partie = new MiniJeuPartie(definition, new Random(5));
        partie.Demarrer();
        MiniJeuEtape derniere = definition.Etapes[^1];
        Assert.Equal(MiniJeuEtapeType.Diagnostic, derniere.Type);

        // Atteindre le diagnostic en jouant le reste parfaitement.
        while (partie.EtapeCourante != derniere)
        {
            JouerEtapeParfaite(partie);
        }
        int mauvaise = derniere.Options.ToList().FindIndex(o => o != derniere.Bonne);

        Assert.True(partie.Choisir(mauvaise));
        Assert.Equal(0.0, partie.Scores[^1].Score);
        Assert.False(partie.Scores[^1].Reussite);
    }

    [Fact]
    public void Le_budget_d_examens_est_respecte()
    {
        MiniJeuDefinition soins = MiniJeuFixtures.FichesJouables().First(d => d.Id == "soins");
        var partie = new MiniJeuPartie(soins, new Random(8));
        partie.Demarrer();
        while (partie.EtapeCourante!.Type != MiniJeuEtapeType.Examens)
        {
            JouerEtapeParfaite(partie);
        }

        MiniJeuEtape etape = partie.EtapeCourante!;
        Assert.True(partie.BasculerExamen(etape.Examens[0]));
        Assert.True(partie.BasculerExamen(etape.Examens[1]));
        Assert.False(partie.BasculerExamen(etape.Examens[2]));
        Assert.Equal(etape.Budget, partie.ExamensChoisis.Count);
    }

    [Fact]
    public void Un_examen_inutile_sans_le_bon_vaut_moins_qu_un_bon_choix()
    {
        MiniJeuDefinition soins = MiniJeuFixtures.FichesJouables().First(d => d.Id == "soins");
        MiniJeuEtape etape = soins.Etapes.First(e => e.Type == MiniJeuEtapeType.Examens);
        string autre = etape.Examens.First(e => e != etape.BonExamen);

        double sansBon = ScoreExamens(soins, new[] { autre });
        double avecBon = ScoreExamens(soins, new[] { etape.BonExamen! });

        // Un examen inutile coûte 0,34 ; sans le bon examen, le score est multiplié par 0,4.
        Assert.Equal((1.0 - 0.34) * 0.4, sansBon, precision: 9);
        Assert.Equal(1.0, avecBon, precision: 9);
    }

    [Fact]
    public void Une_reaction_avant_le_signal_est_un_faux_depart()
    {
        MiniJeuDefinition agriculture = MiniJeuFixtures.FichesJouables().First(d => d.Id == "agriculture_elevage");
        var partie = new MiniJeuPartie(agriculture, new Random(11));
        partie.Demarrer();
        while (partie.EtapeCourante!.Mode != MiniJeuObservationMode.Reaction)
        {
            JouerEtapeParfaite(partie);
        }

        Assert.False(partie.SignalActif);
        Assert.True(partie.Valider());
        Assert.Equal(0.0, partie.Scores[^1].Score);
    }

    [Fact]
    public void Le_resultat_n_est_pas_disponible_avant_la_fin()
    {
        MiniJeuDefinition definition = MiniJeuFixtures.FichesJouables().First();
        var partie = new MiniJeuPartie(definition, new Random(1));

        Assert.Throws<InvalidOperationException>(() => partie.Resultat());
        partie.Demarrer();
        Assert.Throws<InvalidOperationException>(() => partie.Resultat());
    }

    [Fact]
    public void La_conduite_en_version_2d_se_gagne_sans_faute()
    {
        MiniJeuDefinition conduite = MiniJeuFixtures.FichesDuDepot()
            .Select(f => MiniJeuLecteur.Lire(File.ReadAllText(f)))
            .First(d => d.Id == "conduite_pilotage");
        var partie = new MiniJeuPartie(conduite, new Random(3));
        partie.Demarrer();

        while (partie.Etat == MiniJeuEtatPartie.EnCours)
        {
            JouerEtapeParfaite(partie);
        }

        Assert.True(partie.Resultat().Reussite);
        Assert.Equal(5, partie.Scores.Count);
        Assert.All(partie.Scores, s => Assert.True(s.Reussite, $"étape ratée : {s.EtapeId}"));
    }

    [Fact]
    public void Une_fiche_non_jouable_ne_demarre_pas()
    {
        MiniJeuDefinition exploration = MiniJeuFixtures.FichesDuDepot()
            .Select(f => MiniJeuLecteur.Lire(File.ReadAllText(f)))
            .First(d => d.Id == "exploration_3d");

        Assert.Throws<InvalidOperationException>(() => new MiniJeuPartie(exploration, new Random(1)));
    }

    private static double ScoreExamens(MiniJeuDefinition definition, IEnumerable<string> choix)
    {
        var partie = new MiniJeuPartie(definition, new Random(2));
        partie.Demarrer();
        while (partie.EtapeCourante!.Type != MiniJeuEtapeType.Examens)
        {
            JouerEtapeParfaite(partie);
        }
        foreach (string examen in choix)
        {
            partie.BasculerExamen(examen);
        }
        partie.TerminerExamens();
        return partie.Scores[^1].Score;
    }

    /// <summary>Joue une étape de façon parfaite, sans passer par le joueur automatique complet.</summary>
    private static void JouerEtapeParfaite(MiniJeuPartie partie)
    {
        MiniJeuEtape etape = partie.EtapeCourante!;
        int index = partie.IndexEtape;
        for (int i = 0; i < 200_000 && partie.IndexEtape == index && partie.Etat == MiniJeuEtatPartie.EnCours; i++)
        {
            switch (etape.Type)
            {
                case MiniJeuEtapeType.Preparation:
                case MiniJeuEtapeType.Observation when etape.Mode == MiniJeuObservationMode.Lecture:
                    partie.Valider();
                    break;
                case MiniJeuEtapeType.Precision when partie.Jauge!.Score() >= 0.99:
                    partie.Valider();
                    break;
                case MiniJeuEtapeType.Sequence:
                    partie.Direction(etape.Sequence[partie.Sequence!.Index]);
                    break;
                case MiniJeuEtapeType.Diagnostic:
                    partie.Choisir(etape.Options.ToList().IndexOf(etape.Bonne!));
                    break;
                case MiniJeuEtapeType.Examens:
                    partie.BasculerExamen(etape.BonExamen!);
                    partie.TerminerExamens();
                    break;
                case MiniJeuEtapeType.Observation when etape.Mode == MiniJeuObservationMode.Reaction:
                    if (partie.SignalActif)
                    {
                        partie.Valider();
                    }
                    break;
                case MiniJeuEtapeType.Observation:
                    partie.Maintenir(partie.Tension!.Marqueur < etape.Jauge!.Centre);
                    break;
            }
            partie.Avancer(0.01);
        }
    }
}
