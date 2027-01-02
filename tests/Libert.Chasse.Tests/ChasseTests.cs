using Xunit;

namespace Libert.Chasse.Tests;

public sealed class PiegeTests
{
    [Fact]
    public void Un_piege_non_arme_ne_capture_jamais()
    {
        var piege = new Piege(1.0, durabilite: 3);
        var hasard = new Random(1);

        Assert.Equal(Piege.ResultatVisite.PiegeInactif, piege.Visiter(0, hasard));
        Assert.Equal(0.0, piege.ProbabiliteCapture(0), 6);
    }

    [Fact]
    public void La_probabilite_vaut_chance_fois_qualite_d_appat_au_moment_de_la_pose()
    {
        var piege = new Piege(0.8, durabilite: 3);
        piege.Armer(100, qualiteAppat: 0.5);

        Assert.Equal(0.4, piege.ProbabiliteCapture(100), 6);
    }

    [Fact]
    public void L_appat_perd_sa_fraicheur_et_n_attire_plus_au_dela_de_sa_duree()
    {
        var piege = new Piege(1.0, durabilite: 3);
        piege.Armer(0, qualiteAppat: 1.0);

        Assert.True(piege.ProbabiliteCapture(Piege.DureeAppat / 2) < piege.ProbabiliteCapture(0));
        Assert.Equal(0.0, piege.ProbabiliteCapture(Piege.DureeAppat + 1), 6);
    }

    [Fact]
    public void Une_capture_use_le_piege_et_il_faut_le_rearmer()
    {
        var piege = new Piege(1.0, durabilite: 2);
        piege.Armer(0, qualiteAppat: 1.0);

        Assert.Equal(Piege.ResultatVisite.Capture, piege.Visiter(0, new Random(1)));
        Assert.Equal(1, piege.Durabilite);
        Assert.Equal(Piege.EtatPiege.Vide, piege.Etat);
        Assert.Equal(Piege.ResultatVisite.PiegeInactif, piege.Visiter(1, new Random(1)));
    }

    [Fact]
    public void Un_piege_use_jusqu_a_la_casse_ne_peut_plus_etre_arme()
    {
        var piege = new Piege(1.0, durabilite: 1);
        piege.Armer(0, qualiteAppat: 1.0);
        piege.Visiter(0, new Random(1));

        Assert.Equal(Piege.EtatPiege.Use, piege.Etat);
        Assert.False(piege.Armer(10, qualiteAppat: 1.0));
    }

    [Fact]
    public void Le_meme_germe_donne_les_memes_passages_et_captures()
    {
        Piege Nouveau()
        {
            var p = new Piege(0.5, durabilite: 100);
            p.Armer(0, qualiteAppat: 1.0);
            return p;
        }

        var a = Nouveau();
        var b = Nouveau();
        var ra = new Random(99);
        var rb = new Random(99);

        for (int i = 0; i < 20; i++)
        {
            Assert.Equal(a.Visiter(i, ra), b.Visiter(i, rb));
        }
    }

    [Fact]
    public void Des_parametres_invalides_sont_refuses()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Piege(0.0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Piege(1.5, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Piege(0.5, 0));
    }
}

public sealed class ArcTirTests
{
    [Fact]
    public void La_tension_monte_puis_se_plafonne_a_un()
    {
        var arc = new ArcTir(vitesseTension: 0.5);

        arc.Tendre(1.0);
        Assert.Equal(0.5, arc.Tension, 6);
        arc.Tendre(10.0);
        Assert.Equal(1.0, arc.Tension, 6);
    }

    [Fact]
    public void La_precision_est_maximale_a_la_tension_ideale()
    {
        var hasard = new Random(1);

        var arc = new ArcTir();
        arc.Tendre(ArcTir.TensionIdeale / 0.5);
        var (precisionIdeale, _) = arc.Relacher(1.0, hasard);

        arc.Tendre(1.0);
        var (precisionTrop, _) = arc.Relacher(1.0, hasard);

        Assert.Equal(1.0, precisionIdeale, 6);
        Assert.True(precisionTrop < precisionIdeale);
    }

    [Fact]
    public void La_stabilite_reduit_la_precision_du_tir()
    {
        var arc = new ArcTir();
        arc.Tendre(ArcTir.TensionIdeale / 0.5);
        var (precisionStable, _) = arc.Relacher(1.0, new Random(1));

        arc.Tendre(ArcTir.TensionIdeale / 0.5);
        var (precisionGalop, _) = arc.Relacher(0.4, new Random(1));

        Assert.True(precisionGalop < precisionStable);
        Assert.Equal(0.4, precisionGalop, 6);
    }

    [Fact]
    public void La_deviation_reste_dans_l_amplitude_maximale()
    {
        var arc = new ArcTir();
        var hasard = new Random(5);

        for (int i = 0; i < 100; i++)
        {
            arc.Tendre(2.0);
            var (_, deviation) = arc.Relacher(0.0, hasard);
            Assert.InRange(deviation, -ArcTir.DeviationMaximaleDegres, ArcTir.DeviationMaximaleDegres);
        }
    }

    [Fact]
    public void Relacher_remet_la_tension_a_zero()
    {
        var arc = new ArcTir();
        arc.Tendre(1.0);
        arc.Relacher(1.0, new Random(1));

        Assert.Equal(0.0, arc.Tension, 6);
    }
}
