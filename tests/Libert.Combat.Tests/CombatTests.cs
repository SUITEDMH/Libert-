using Xunit;

namespace Libert.Combat.Tests;

public sealed class FenetreFrappeTests
{
    [Fact]
    public void La_qualite_vaut_un_au_centre_et_zero_hors_de_la_fenetre()
    {
        var fenetre = new FenetreFrappe(0.4, 0.8);

        Assert.Equal(1.0, fenetre.Qualite(0.6), 6);
        Assert.Equal(0.0, fenetre.Qualite(0.39), 6);
        Assert.Equal(0.0, fenetre.Qualite(0.81), 6);
    }

    [Fact]
    public void La_qualite_decroit_de_part_et_d_autre_du_centre()
    {
        var fenetre = new FenetreFrappe(0.4, 0.8);

        Assert.True(fenetre.Qualite(0.5) > fenetre.Qualite(0.45));
        Assert.True(fenetre.Qualite(0.7) > fenetre.Qualite(0.78));
        Assert.Equal(fenetre.Qualite(0.5), fenetre.Qualite(0.7), 6);
    }

    [Fact]
    public void Une_fenetre_invalide_est_refusee()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FenetreFrappe(0.8, 0.4));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FenetreFrappe(-0.1, 0.4));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FenetreFrappe(0.4, double.NaN));
    }
}

public sealed class CombatMeleeTests
{
    private static readonly StyleCombat Sabre = new("sabre", 1.2, 1.0, 1.0);

    [Fact]
    public void Les_degats_suivent_la_qualite_du_timing()
    {
        Assert.Equal(20.0, CombatMelee.Degats(20, 1.0, Sabre, monte: false), 6);
        Assert.Equal(10.0, CombatMelee.Degats(20, 0.5, Sabre, monte: false), 6);
        Assert.Equal(0.0, CombatMelee.Degats(20, 0.0, Sabre, monte: false), 6);
    }

    [Fact]
    public void Le_bonus_monte_s_applique_seulement_a_cheval()
    {
        double pied = CombatMelee.Degats(20, 1.0, Sabre, monte: false);
        double monte = CombatMelee.Degats(20, 1.0, Sabre, monte: true);

        Assert.Equal(pied * CombatMelee.BonusMonte, monte, 6);
    }

    [Fact]
    public void La_qualite_hors_bornes_est_ramenee_dans_0_1()
    {
        Assert.Equal(20.0, CombatMelee.Degats(20, 3.0, Sabre, monte: false), 6);
        Assert.Equal(0.0, CombatMelee.Degats(20, -2.0, Sabre, monte: false), 6);
    }

    [Fact]
    public void Une_parade_parfaite_annule_l_attaque_et_une_parade_tardive_ne_fait_rien()
    {
        var parade = new FenetreFrappe(0.2, 0.4);

        Assert.Equal(0.0, CombatMelee.DegatsRecus(15, parade, 0.3), 6);
        Assert.Equal(15.0, CombatMelee.DegatsRecus(15, parade, 0.9), 6);
    }

    [Fact]
    public void Un_style_invalide_est_refuse()
    {
        Assert.Throws<ArgumentException>(() => new StyleCombat(" ", 1.0, 1.0, 1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new StyleCombat("x", 0.0, 1.0, 1.0));
    }
}

public sealed class ArmeAFeuTests
{
    private static ArmeAFeu Arme() => new(
        capaciteChargeur: 3,
        intervalleTirSecondes: 0.5,
        dureeRechargementSecondes: 2.0,
        dispersionDeBaseDegres: 1.0,
        recul: 2.0,
        recuperationRecul: 4.0);

    [Fact]
    public void Un_tir_ne_part_pas_avant_l_intervalle_de_cadence()
    {
        var arme = Arme();
        var hasard = new Random(1);

        Assert.Equal(ArmeAFeu.ResultatTir.Tire, arme.Tirer(10.0, hasard, out _));
        Assert.Equal(ArmeAFeu.ResultatTir.CadenceTropRapide, arme.Tirer(10.2, hasard, out _));
        Assert.Equal(ArmeAFeu.ResultatTir.Tire, arme.Tirer(10.5, hasard, out _));
    }

    [Fact]
    public void Le_chargeur_vide_bloque_le_tir_jusqu_au_rechargement()
    {
        var arme = Arme();
        var hasard = new Random(1);
        double t = 0;
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(ArmeAFeu.ResultatTir.Tire, arme.Tirer(t, hasard, out _));
            t += 0.5;
        }

        Assert.Equal(ArmeAFeu.ResultatTir.ChargeurVide, arme.Tirer(t, hasard, out _));
        double pret = arme.Recharger(t);
        Assert.Equal(t + 2.0, pret, 6);
        Assert.Equal(3, arme.Munitions);
        Assert.Equal(ArmeAFeu.ResultatTir.Tire, arme.Tirer(pret, hasard, out _));
    }

    [Fact]
    public void Le_recul_augmente_a_chaque_tir_et_retombe_entre_deux_tirs()
    {
        var arme = Arme();
        var hasard = new Random(7);

        arme.Tirer(0.0, hasard, out _);
        Assert.Equal(2.0, arme.ReculCourant, 6);

        // À 0,5 s, le recul a déjà baissé de 4 °/s × 0,5 s = 2 degrés, donc il est nul au moment du tir.
        // Le tir ajoute ensuite 2 degrés : le recul repart de 2, et non de 4.
        arme.Tirer(0.5, hasard, out _);
        Assert.Equal(2.0, arme.ReculCourant, 6);
    }

    [Fact]
    public void La_deviation_reste_dans_la_dispersion_maximale()
    {
        var arme = Arme();
        var hasard = new Random(3);
        double borne = arme.DispersionDeBase + arme.Recul + 1e-9;

        for (int i = 0; i < 50; i++)
        {
            double tempsTir = i * 0.5;
            if (arme.Munitions == 0)
            {
                arme.Recharger(tempsTir);
            }

            if (arme.Tirer(tempsTir, hasard, out double deviation) == ArmeAFeu.ResultatTir.Tire)
            {
                Assert.InRange(Math.Abs(deviation), 0.0, borne);
            }
        }
    }

    [Fact]
    public void Le_meme_germe_donne_la_meme_sequence_de_deviations()
    {
        var a = Arme();
        var b = Arme();
        var ra = new Random(42);
        var rb = new Random(42);

        for (int i = 0; i < 3; i++)
        {
            a.Tirer(i * 0.5, ra, out double da);
            b.Tirer(i * 0.5, rb, out double db);
            Assert.Equal(da, db);
        }
    }

    [Fact]
    public void Des_parametres_invalides_sont_refuses()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ArmeAFeu(0, 0.5, 2, 1, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ArmeAFeu(3, 0, 2, 1, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ArmeAFeu(3, 0.5, 2, -1, 1, 1));
    }
}

public sealed class CombatMonteTests
{
    [Fact]
    public void La_stabilite_baisse_avec_l_allure()
    {
        Assert.Equal(1.0, CombatMonte.Stabilite(CombatMonte.Allure.Pas), 6);
        Assert.True(CombatMonte.Stabilite(CombatMonte.Allure.Trot) < CombatMonte.Stabilite(CombatMonte.Allure.Pas));
        Assert.True(CombatMonte.Stabilite(CombatMonte.Allure.Galop) < CombatMonte.Stabilite(CombatMonte.Allure.Trot));
    }

    [Fact]
    public void La_qualite_effective_est_le_produit_de_la_qualite_et_de_la_stabilite()
    {
        Assert.Equal(0.4, CombatMonte.QualiteEffective(1.0, CombatMonte.Allure.Galop), 6);
        Assert.Equal(0.0, CombatMonte.QualiteEffective(0.0, CombatMonte.Allure.Pas), 6);
    }
}
