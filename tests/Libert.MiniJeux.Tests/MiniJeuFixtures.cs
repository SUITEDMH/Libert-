using System.Text.Json.Nodes;

namespace Libert.MiniJeux.Tests;

/// <summary>Outils partagés : localisation du dépôt, fiche minimale modifiable et contenu réel.</summary>
internal static class MiniJeuFixtures
{
    /// <summary>Dossier des fiches versionnées du dépôt (godot/content/minijeux).</summary>
    public static string DossierContenu()
        => Path.Combine(RacineDepot(), "godot", "content", "minijeux");

    /// <summary>Chemins des fiches réelles, triés de façon stable.</summary>
    public static IReadOnlyList<string> FichesDuDepot()
        => Directory.GetFiles(DossierContenu(), "*.json").OrderBy(f => f, StringComparer.Ordinal).ToList();

    /// <summary>Fiches réelles jouables (celles que le moteur 2D exécute).</summary>
    public static IReadOnlyList<MiniJeuDefinition> FichesJouables()
        => FichesDuDepot().Select(f => MiniJeuLecteur.Lire(File.ReadAllText(f))).Where(d => d.Jouable).ToList();

    private static string RacineDepot()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "Libert.sln")))
        {
            dossier = dossier.Parent;
        }
        return dossier?.FullName ?? throw new InvalidOperationException("Racine du dépôt introuvable (Libert.sln).");
    }

    /// <summary>Fiche minimale et valide : une préparation puis une jauge de précision.</summary>
    public static JsonObject FicheMinimale()
    {
        var fiche = JsonNode.Parse("""
        {
          "version": 1,
          "date": "2027-01-02",
          "id": "essai",
          "nom": "Essai",
          "description": "Fiche de test.",
          "categorie": "Test",
          "jouable": true,
          "seuil_reussite": 50,
          "recompenses": { "fatigue": 2, "reputation": 1, "revenus": 3, "essai": 4 },
          "etapes": [
            { "id": "prep", "type": "preparation", "titre": "Préparer", "instruction": "Préparer.", "duree": 2, "seuil": 1 },
            { "id": "tir", "type": "precision", "titre": "Viser", "instruction": "Viser.", "duree": 3, "seuil": 0.4,
              "centre": 0.5, "largeur": 0.2, "vitesse": 0.5, "tolerance": 0.3 }
          ]
        }
        """);
        return fiche!.AsObject();
    }

    public static MiniJeuDefinition Lire(JsonObject fiche) => MiniJeuLecteur.Lire(fiche.ToJsonString());
}
