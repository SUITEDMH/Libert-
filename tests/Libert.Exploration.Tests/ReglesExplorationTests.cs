using System.Text.Json;
using Xunit;

namespace Libert.Exploration.Tests;

public sealed class ReglesExplorationTests
{
    // Valeurs de godot/content/minijeux/exploration_3d.json, lues au test pour éviter toute dérive.
    private static JsonElement Fiche()
    {
        string chemin = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "godot", "content", "minijeux", "exploration_3d.json");
        using var document = JsonDocument.Parse(File.ReadAllText(chemin));
        return document.RootElement.Clone();
    }

    private static JsonElement Etape(JsonElement fiche, string id)
        => fiche.GetProperty("etapes").EnumerateArray().Single(e => e.GetProperty("id").GetString() == id);

    [Fact]
    public void L_orientation_vaut_1_au_centre_et_0_a_la_tolerance()
    {
        Assert.Equal(1.0, Orientation.Score(0.5, 0.5, 0.28), 9);
        Assert.Equal(0.0, Orientation.Score(0.5 + 0.28, 0.5, 0.28), 9);
        Assert.Equal(0.0, Orientation.Score(0.0, 0.5, 0.28), 9);
    }

    [Fact]
    public void Le_score_d_orientation_est_borne_et_symetrique()
    {
        Assert.Equal(Orientation.Score(0.6, 0.5, 0.28), Orientation.Score(0.4, 0.5, 0.28), 9);
        Assert.Equal(0.0, Orientation.Score(0.99, 0.5, 0.28), 9);
    }

    [Fact]
    public void Une_tolerance_nulle_ou_une_valeur_non_finie_est_refusee()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Orientation.Score(0.5, 0.5, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Orientation.Score(double.NaN, 0.5, 0.28));
    }

    [Fact]
    public void Le_franchissement_compte_les_gestes_a_leur_place()
    {
        var attendu = new[] { "haut", "gauche", "haut", "droite" };

        Assert.Equal(1.0, Franchissement.Score(attendu, attendu), 9);
        Assert.Equal(0.75, Franchissement.Score(attendu, new[] { "haut", "gauche", "haut", "gauche" }), 9);
        Assert.Equal(0.5, Franchissement.Score(attendu, new[] { "haut", "droite", "droite", "droite" }), 9);
    }

    [Fact]
    public void Un_geste_manquant_compte_comme_faux()
    {
        var attendu = new[] { "haut", "gauche", "haut", "droite" };

        Assert.Equal(0.5, Franchissement.Score(attendu, new[] { "haut", "gauche" }), 9);
    }

    [Fact]
    public void Une_suite_attendue_vide_est_refusee()
    {
        Assert.Throws<ArgumentException>(() => Franchissement.Score(Array.Empty<string>(), Array.Empty<string>()));
    }

    [Fact]
    public void L_abri_n_accepte_que_la_bonne_option()
    {
        var options = new[] { "Paroi abritée", "Sous le vent", "À découvert" };

        Assert.Equal(1.0, Abri.Score(options, "Paroi abritée", "Paroi abritée"), 9);
        Assert.Equal(0.0, Abri.Score(options, "Paroi abritée", "À découvert"), 9);
        Assert.Throws<ArgumentException>(() => Abri.Score(options, "Grotte", "Grotte"));
    }

    [Fact]
    public void Les_regles_suivent_les_valeurs_de_la_fiche()
    {
        JsonElement fiche = Fiche();
        JsonElement orientation = Etape(fiche, "orientation");
        double centre = orientation.GetProperty("centre").GetDouble();
        double tolerance = orientation.GetProperty("tolerance").GetDouble();
        double seuil = orientation.GetProperty("seuil").GetDouble();

        // Le seuil de l'étape d'orientation correspond à un écart maximal autorisé.
        double ecartAcceptable = (1.0 - seuil) * tolerance;
        Assert.True(Orientation.Score(centre + ecartAcceptable, centre, tolerance) >= seuil - 1e-9);
        Assert.True(Orientation.Score(centre + ecartAcceptable + 0.01, centre, tolerance) < seuil);

        JsonElement franchir = Etape(fiche, "franchir");
        string[] sequence = franchir.GetProperty("sequence").EnumerateArray()
            .Select(s => s.GetString()!).ToArray();
        double seuilFranchir = franchir.GetProperty("seuil").GetDouble();
        int bonsMinimum = (int)Math.Ceiling(seuilFranchir * sequence.Length - 1e-9);

        var presqueJuste = (string[])sequence.Clone();
        for (int i = 0; i < sequence.Length - bonsMinimum; i++)
        {
            presqueJuste[i] = "bas";
        }

        Assert.True(Franchissement.Score(sequence, presqueJuste) >= seuilFranchir);
        Assert.True(bonsMinimum > 0 && bonsMinimum <= sequence.Length);
        Assert.Equal(1.0, Franchissement.Score(sequence, sequence), 9);

        JsonElement abri = Etape(fiche, "abri");
        string[] options = abri.GetProperty("options").EnumerateArray().Select(o => o.GetString()!).ToArray();
        string bonne = abri.GetProperty("bonne").GetString()!;
        Assert.Equal(1.0, Abri.Score(options, bonne, bonne), 9);
        Assert.All(options.Where(o => o != bonne), o => Assert.Equal(0.0, Abri.Score(options, bonne, o), 9));
    }
}
