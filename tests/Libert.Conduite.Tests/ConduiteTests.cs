using Libert.Conduite;
using Xunit;

namespace Libert.Conduite.Tests;

public sealed class BoiteAutomatiqueTests
{
    private static BoiteAutomatique Boite() =>
        new(new double[] { 3.6, 2.1, 1.4, 1.0, 0.8 });

    [Fact]
    public void Monte_au_rapport_superieur_a_partir_du_seuil_de_montee()
    {
        var boite = Boite();

        Assert.Equal(1, boite.Choisir(0, 5500));
        Assert.Equal(0, boite.Choisir(0, 5499));
    }

    [Fact]
    public void Ne_depasse_pas_le_dernier_rapport()
    {
        var boite = Boite();

        Assert.Equal(4, boite.Choisir(4, 9000));
    }

    [Fact]
    public void Descend_quand_le_regime_projete_reste_sous_la_montee()
    {
        var boite = Boite();

        // 2000 tr/min en 2e (2,1) vers la 1re (3,6) : projeté 2000 × 3,6 / 2,1 ≈ 3429, sous la montée.
        Assert.Equal(0, boite.Choisir(1, 2000));
    }

    [Fact]
    public void Accepte_une_retrogradation_dont_le_regime_projete_reste_sous_la_montee()
    {
        var boite = Boite();

        // 2200 tr/min en 4e (0,8) vers la 3e (1,0) : projeté 2200 × 1,0 / 0,8 = 2750, accepté.
        Assert.Equal(3, boite.Choisir(4, 2200));
    }

    [Fact]
    public void Refuse_une_retrogradation_qui_ferait_depasser_la_montee()
    {
        // Deux rapports seulement : 2200 tr/min en 2e (1,0) vers la 1re (3,0) projette 6600,
        // au-delà de la montée (5500) : la boîte reste en 2e au lieu de se mettre à hurler.
        var boiteSerree = new BoiteAutomatique(new double[] { 3.0, 1.0 }, regimeMontee: 5500, regimeDescente: 2200);

        Assert.Equal(1, boiteSerree.Choisir(1, 2200));
    }

    [Fact]
    public void Ne_change_pas_sans_raison_dans_la_plage_de_travail()
    {
        var boite = Boite();

        Assert.Equal(2, boite.Choisir(2, 3500));
    }

    [Fact]
    public void Rejette_des_rapports_mal_ordonnes_ou_invalides()
    {
        Assert.Throws<ArgumentException>(() => new BoiteAutomatique(new double[] { 1.0 }));
        Assert.Throws<ArgumentException>(() => new BoiteAutomatique(new double[] { 1.0, 2.0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoiteAutomatique(new double[] { 2.0, 0.0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoiteAutomatique(new double[] { 2.0, 1.0 }, regimeMontee: 2000, regimeDescente: 2200));
    }

    [Fact]
    public void Rejette_un_rapport_ou_un_regime_hors_limites()
    {
        var boite = Boite();

        Assert.Throws<ArgumentOutOfRangeException>(() => boite.Choisir(5, 3000));
        Assert.Throws<ArgumentOutOfRangeException>(() => boite.Choisir(0, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => boite.Choisir(0, -1));
    }
}

public sealed class AidesConduiteTests
{
    [Fact]
    public void Sans_glissement_le_freinage_passe_tel_quel()
    {
        var aides = new AidesConduite();

        Assert.Equal(0.8, aides.FiltrerFreinage(0.8, 0.0), 6);
        Assert.Equal(0.8, aides.FiltrerFreinage(0.8, AidesConduite.GlissementAbsDebut), 6);
    }

    [Fact]
    public void Un_glissement_fort_relache_le_freinage_sans_jamais_le_supprimer()
    {
        var aides = new AidesConduite();

        Assert.Equal(1.0 * AidesConduite.FreinageMinimal, aides.FiltrerFreinage(1.0, 0.9), 6);
        Assert.Equal(0.0, aides.FiltrerFreinage(0.0, 0.9), 6);
    }

    [Fact]
    public void Le_freinage_decroit_de_facon_monotone_avec_le_glissement()
    {
        var aides = new AidesConduite();
        double precedent = double.PositiveInfinity;

        for (double g = 0.0; g <= 1.0; g += 0.01)
        {
            double sortie = aides.FiltrerFreinage(1.0, g);
            Assert.True(sortie <= precedent + 1e-12);
            precedent = sortie;
        }
    }

    [Fact]
    public void Sans_ABS_le_freinage_n_est_jamais_module()
    {
        var aides = new AidesConduite(absActif: false);

        Assert.Equal(1.0, aides.FiltrerFreinage(1.0, 1.0), 6);
    }

    [Fact]
    public void Les_gaz_sont_coupes_quand_les_roues_motrices_patinent()
    {
        var aides = new AidesConduite();

        Assert.Equal(1.0, aides.FiltrerGaz(1.0, 0.1), 6);
        Assert.Equal(0.0, aides.FiltrerGaz(1.0, AidesConduite.GlissementTractionFin), 6);
        Assert.Equal(0.0, aides.FiltrerGaz(1.0, 1.0), 6);
    }

    [Fact]
    public void Sans_antipatinage_les_gaz_passent_tels_quels()
    {
        var aides = new AidesConduite(tractionActive: false);

        Assert.Equal(1.0, aides.FiltrerGaz(1.0, 1.0), 6);
    }

    [Fact]
    public void Les_entrees_hors_bornes_sont_ramenees_dans_0_1_et_les_valeurs_non_finies_refusees()
    {
        var aides = new AidesConduite(absActif: false, tractionActive: false);

        Assert.Equal(1.0, aides.FiltrerFreinage(3.0, 0.0), 6);
        Assert.Equal(0.0, aides.FiltrerGaz(-2.0, 0.0), 6);
        Assert.Throws<ArgumentOutOfRangeException>(() => aides.FiltrerFreinage(double.NaN, 0.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => aides.FiltrerGaz(0.5, double.PositiveInfinity));
    }
}
