using Libert.MiniJeux.Regles;
using Xunit;

namespace Libert.MiniJeux.Tests;

/// <summary>Règles élémentaires : jauge de précision, tension et séquence de gestes.</summary>
public sealed class RegulesTests
{
    private static readonly JaugeParametres Zone = new(Centre: 0.5, Largeur: 0.2, Vitesse: 0.5, Tolerance: 0.3);

    [Fact]
    public void Jauge_vaut_un_au_centre_et_zero_loin_de_la_zone()
    {
        Assert.Equal(1.0, JaugeOscillante.ScorePosition(0.5, Zone));
        Assert.Equal(1.0, JaugeOscillante.ScorePosition(0.59, Zone), precision: 9);
        Assert.Equal(0.0, JaugeOscillante.ScorePosition(0.0, Zone));
    }

    [Fact]
    public void Jauge_decroit_lineairement_dans_la_tolerance()
    {
        // Bord de zone à 0,6 ; la tolérance de 0,3 va jusqu'à 0,9 : à 0,75 on est à mi-chemin.
        Assert.Equal(0.5, JaugeOscillante.ScorePosition(0.75, Zone), precision: 9);
    }

    [Fact]
    public void Jauge_rebondit_aux_bords_et_reste_entre_zero_et_un()
    {
        var jauge = new JaugeOscillante(Zone);

        for (int i = 0; i < 1000; i++)
        {
            jauge.Avancer(0.05);
            Assert.InRange(jauge.Position, 0.0, 1.0);
        }
    }

    [Fact]
    public void Tension_est_reproductible_avec_la_meme_graine()
    {
        double premier = JouerTension(seed: 42, maintenir: pos => pos < 0.5);
        double second = JouerTension(seed: 42, maintenir: pos => pos < 0.5);

        Assert.Equal(premier, second);
    }

    [Fact]
    public void Tension_tenue_au_centre_donne_un_score_eleve_et_s_arrete_a_la_duree()
    {
        var tension = new JaugeTension(Zone, duree: 8, new Random(7));

        while (!tension.Terminee)
        {
            tension.Maintenue = tension.Marqueur < 0.5;
            tension.Avancer(0.02);
        }

        Assert.True(tension.Score() > 0.8, $"score trop faible : {tension.Score()}");
        Assert.Equal(8.0, tension.Temps, precision: 9);
    }

    [Fact]
    public void Tension_relachee_ne_marque_pas_de_temps_dans_la_zone()
    {
        var tension = new JaugeTension(new JaugeParametres(0.9, 0.05, 0.5, 0.3), duree: 4, new Random(1));

        while (!tension.Terminee)
        {
            tension.Avancer(0.05);
        }

        Assert.Equal(0.0, tension.Score(), precision: 9);
    }

    [Fact]
    public void Sequence_juste_vaut_un()
    {
        var sequence = new SequenceGestes(["gauche", "haut", "droite"]);

        Assert.True(sequence.Appuyer("gauche"));
        Assert.True(sequence.Appuyer("haut"));
        Assert.True(sequence.Appuyer("droite"));

        Assert.True(sequence.Terminee);
        Assert.Equal(1.0, sequence.Score());
    }

    [Fact]
    public void Sequence_perd_une_fraction_par_erreur_sans_avancer()
    {
        var sequence = new SequenceGestes(["gauche", "haut", "droite", "bas"]);

        Assert.False(sequence.Appuyer("haut"));
        Assert.Equal(0, sequence.Index);
        Assert.Equal(1, sequence.Erreurs);
        Assert.Equal(0.75, sequence.Score(), precision: 9);
    }

    [Fact]
    public void Sequence_refuse_les_directions_apres_la_fin()
    {
        var sequence = new SequenceGestes(["bas"]);
        sequence.Appuyer("bas");

        Assert.False(sequence.Appuyer("bas"));
        Assert.Equal(0, sequence.Erreurs);
    }

    private static double JouerTension(int seed, Func<double, bool> maintenir)
    {
        var tension = new JaugeTension(Zone, duree: 8, new Random(seed));
        while (!tension.Terminee)
        {
            tension.Maintenue = maintenir(tension.Marqueur);
            tension.Avancer(0.02);
        }
        return tension.Score();
    }
}
