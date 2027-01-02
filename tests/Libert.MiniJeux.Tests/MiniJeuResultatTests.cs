using Xunit;

namespace Libert.MiniJeux.Tests;

/// <summary>Règles de récompense : elles alimentent le monde principal, donc elles doivent être exactes.</summary>
public sealed class MiniJeuResultatTests
{
    private static MiniJeuDefinition Fiche(bool avecProduit = true)
    {
        var fiche = MiniJeuFixtures.FicheMinimale();
        if (avecProduit)
        {
            fiche["produit"] = "Galette d'amidon";
        }
        return MiniJeuFixtures.Lire(fiche);
    }

    private static MiniJeuResultat Resultat(MiniJeuDefinition fiche, double score) =>
        MiniJeuResultat.Construire(fiche, [new EtapeScore("etape", score, score >= 0.5, 1.0)], 1.0);

    [Fact]
    public void Une_reussite_donne_la_pleine_recompense_et_le_produit()
    {
        MiniJeuResultat resultat = Resultat(Fiche(), 1.0);

        Assert.True(resultat.Reussite);
        Assert.Equal(100.0, resultat.Qualite, precision: 9);
        Assert.Equal(2.0, resultat.Fatigue, precision: 9);
        Assert.Equal(1.0, resultat.Reputation, precision: 9);
        Assert.Equal(3.0, resultat.Revenus, precision: 9);
        Assert.Equal(4.0, resultat.Competences["essai"], precision: 9);
        Assert.Equal(new[] { "Galette d'amidon" }, resultat.Objets);
    }

    [Fact]
    public void Un_echec_reduit_la_reputation_et_ne_livre_pas_le_produit()
    {
        MiniJeuResultat resultat = Resultat(Fiche(), 0.2);

        Assert.False(resultat.Reussite);
        Assert.Equal(0.4, resultat.Reputation, precision: 9);
        Assert.Empty(resultat.Objets);
    }

    [Fact]
    public void Les_revenus_et_competences_suivent_la_qualite()
    {
        MiniJeuResultat resultat = Resultat(Fiche(), 0.5);

        Assert.Equal(1.5, resultat.Revenus, precision: 9);
        Assert.Equal(2.0, resultat.Competences["essai"], precision: 9);
    }

    [Fact]
    public void Sans_etape_la_qualite_est_nulle()
    {
        MiniJeuResultat resultat = MiniJeuResultat.Construire(Fiche(), [], 0.0);

        Assert.Equal(0.0, resultat.Qualite);
        Assert.False(resultat.Reussite);
    }
}
