using System.Text.Json.Nodes;
using Xunit;

namespace Libert.MiniJeux.Tests;

/// <summary>
/// Le lecteur est la porte d'entrée des contenus : il doit accepter les fiches valides du dépôt
/// et refuser, avec un code stable, tout ce qu'il ne comprend pas.
/// </summary>
public sealed class MiniJeuLecteurTests
{
    [Fact]
    public void Lit_les_douze_fiches_du_depot_avec_leurs_identifiants_de_fichier()
    {
        IReadOnlyList<string> fiches = MiniJeuFixtures.FichesDuDepot();

        Assert.Equal(12, fiches.Count);
        foreach (string fiche in fiches)
        {
            MiniJeuDefinition definition = MiniJeuLecteur.Lire(File.ReadAllText(fiche));
            Assert.Equal(Path.GetFileNameWithoutExtension(fiche), definition.Id);
            Assert.Equal(1, definition.Version);
            Assert.Equal("2027-01-02", definition.Date);
        }
    }

    [Fact]
    public void Dix_fiches_sont_jouables_et_les_deux_activites_3d_disent_pourquoi()
    {
        IReadOnlyList<MiniJeuDefinition> definitions = MiniJeuFixtures.FichesDuDepot()
            .Select(f => MiniJeuLecteur.Lire(File.ReadAllText(f)))
            .ToList();

        Assert.Equal(10, definitions.Count(d => d.Jouable));
        MiniJeuDefinition[] nonJouables = definitions.Where(d => !d.Jouable).ToArray();
        Assert.Equal(new[] { "conduite_pilotage", "exploration_3d" }, nonJouables.Select(d => d.Id).OrderBy(i => i, StringComparer.Ordinal));
        Assert.All(nonJouables, d => Assert.False(string.IsNullOrWhiteSpace(d.RaisonNonJouable)));
    }

    [Fact]
    public void Les_soins_gardent_leur_budget_d_examens_et_leurs_symptomes()
    {
        MiniJeuDefinition soins = MiniJeuLecteur.Lire(File.ReadAllText(Path.Combine(MiniJeuFixtures.DossierContenu(), "soins.json")));

        MiniJeuEtape examens = soins.Etapes.Single(e => e.Type == MiniJeuEtapeType.Examens);
        Assert.Equal(2, examens.Budget);
        Assert.Contains(examens.BonExamen, examens.Examens);
        Assert.Contains("Fièvre", soins.Etapes.Single(e => e.Id == "observer").Informations);
    }

    [Fact]
    public void Accepte_la_fiche_minimale_valide()
    {
        MiniJeuDefinition definition = MiniJeuFixtures.Lire(MiniJeuFixtures.FicheMinimale());

        Assert.Equal("essai", definition.Id);
        Assert.Equal(2, definition.Etapes.Count);
        Assert.Equal(MiniJeuEtapeType.Precision, definition.Etapes[1].Type);
        Assert.Equal(4, definition.Recompenses["essai"]);
    }

    [Fact]
    public void Refuse_une_version_plus_recente_que_le_lecteur()
    {
        JsonObject fiche = MiniJeuFixtures.FicheMinimale();
        fiche["version"] = 2;

        MiniJeuContenuException erreur = Assert.Throws<MiniJeuContenuException>(() => MiniJeuFixtures.Lire(fiche));
        Assert.Equal("minijeu.version_inconnue", erreur.Code);
    }

    [Theory]
    [InlineData("version", 0)]
    [InlineData("version", "1.0")]
    [InlineData("date", "02/01/2027")]
    [InlineData("id", "Essai Majuscule")]
    [InlineData("seuil_reussite", 150)]
    [InlineData("jouable", "oui")]
    public void Refuse_une_valeur_mal_formee(string champ, object valeur)
    {
        JsonObject fiche = MiniJeuFixtures.FicheMinimale();
        fiche[champ] = valeur is string s ? JsonValue.Create(s) : JsonValue.Create(valeur is int i ? i : valeur);

        Assert.ThrowsAny<MiniJeuContenuException>(() => MiniJeuFixtures.Lire(fiche));
    }

    [Fact]
    public void Refuse_un_champ_inconnu_a_la_racine()
    {
        JsonObject fiche = MiniJeuFixtures.FicheMinimale();
        fiche["parametres"] = new JsonObject();

        MiniJeuContenuException erreur = Assert.Throws<MiniJeuContenuException>(() => MiniJeuFixtures.Lire(fiche));
        Assert.Equal("minijeu.champ_inconnu", erreur.Code);
    }

    [Fact]
    public void Refuse_un_type_d_etape_inconnu()
    {
        JsonObject fiche = MiniJeuFixtures.FicheMinimale();
        fiche["etapes"]![0]!["type"] = "magie";

        MiniJeuContenuException erreur = Assert.Throws<MiniJeuContenuException>(() => MiniJeuFixtures.Lire(fiche));
        Assert.Equal("minijeu.type_etape", erreur.Code);
    }

    [Fact]
    public void Refuse_deux_etapes_de_meme_identifiant()
    {
        JsonObject fiche = MiniJeuFixtures.FicheMinimale();
        fiche["etapes"]![1]!["id"] = "prep";

        MiniJeuContenuException erreur = Assert.Throws<MiniJeuContenuException>(() => MiniJeuFixtures.Lire(fiche));
        Assert.Equal("minijeu.etape_doublon", erreur.Code);
    }

    [Fact]
    public void Refuse_une_sequence_avec_une_direction_inconnue()
    {
        JsonObject fiche = MiniJeuFixtures.FicheMinimale();
        fiche["etapes"]![1] = JsonNode.Parse("""
        { "id": "geste", "type": "sequence", "titre": "Geste", "instruction": "Geste.", "duree": 5, "seuil": 0.5,
          "sequence": ["gauche", "diagonale"] }
        """);

        MiniJeuContenuException erreur = Assert.Throws<MiniJeuContenuException>(() => MiniJeuFixtures.Lire(fiche));
        Assert.Equal("minijeu.sequence", erreur.Code);
    }

    [Fact]
    public void Refuse_un_diagnostic_dont_la_bonne_reponse_n_est_pas_proposee()
    {
        JsonObject fiche = MiniJeuFixtures.FicheMinimale();
        fiche["etapes"]![1] = JsonNode.Parse("""
        { "id": "choix", "type": "diagnostic", "titre": "Choix", "instruction": "Choisir.", "duree": 3, "seuil": 1,
          "options": ["A", "B"], "bonne": "C" }
        """);

        MiniJeuContenuException erreur = Assert.Throws<MiniJeuContenuException>(() => MiniJeuFixtures.Lire(fiche));
        Assert.Equal("minijeu.options", erreur.Code);
    }

    [Fact]
    public void Refuse_une_fiche_non_jouable_sans_raison()
    {
        JsonObject fiche = MiniJeuFixtures.FicheMinimale();
        fiche["jouable"] = false;

        MiniJeuContenuException erreur = Assert.Throws<MiniJeuContenuException>(() => MiniJeuFixtures.Lire(fiche));
        Assert.Equal("minijeu.raison", erreur.Code);
    }

    [Fact]
    public void Refuse_un_json_mal_forme()
    {
        MiniJeuContenuException erreur = Assert.Throws<MiniJeuContenuException>(() => MiniJeuLecteur.Lire("{ \"version\": 1,"));

        Assert.Equal("minijeu.json_invalide", erreur.Code);
    }

    [Fact]
    public void Refuse_une_recompense_non_numerique()
    {
        JsonObject fiche = MiniJeuFixtures.FicheMinimale();
        fiche["recompenses"]!["fatigue"] = "beaucoup";

        MiniJeuContenuException erreur = Assert.Throws<MiniJeuContenuException>(() => MiniJeuFixtures.Lire(fiche));
        Assert.Equal("minijeu.nombre", erreur.Code);
    }
}
