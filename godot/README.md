# Libert Host - hôte Godot minimal

Projet Godot **4.8 .NET** qui héberge le moteur Libert : une session démarre au lancement et la boucle de simulation tourne, affiché par un label (tick, horloge, besoins de l'habitant).

## Ouvrir et lancer

1. Ouvrir **Godot 4.8 .NET** (l'éditeur dont le titre mentionne .NET).
2. *Import* → sélectionner **ce dossier** (`godot/`) comme projet.
3. **F5** (Play) : le label « Libert - hôte Godot » apparaît, le tick s'incrémente (~1 par seconde), la faim de l'habitant monte.

## Première carte 2D

La fenêtre affiche les zones créées par `Libert.World` (plaine 0..100, camp 10..40) et un habitant jouable (rectangle orange, à remplacer par CHAR-001 une fois exporté). Déplacement au clavier : **ZQSD, WASD ou flèches**. La position est stockée dans le moteur sous forme de composant `Location` et la zone courante est affichée dans le label.

Première ouverture : l'éditeur construit la solution C# automatiquement (ou `Build → Build Solution`).

## Architecture

- `Libert.Host.csproj` - SDK `Godot.NET.Sdk/4.8.0`, références **directes** aux bibliothèques du moteur (`../src/…`) : même arbre, mêmes commits.
- `Main.cs` - crée `EntityStore` + `EntityStoreSystem` + `NeedsSystem`, démarre un `SessionCoordinator`, alimente `Update(delta)` à chaque frame Godot.
- Aucune logique métier dans ce projet : il compose et affiche, c'est tout (ARCH-003 §1).

## Validation sans éditeur (headless)

```bash
dotnet build godot/Libert.Host.csproj -c Debug
godot --headless --path godot --quit-after 300
```

Sortie attendue : `[Libert] session … initialisée - tick 0` puis `premier tick exécuté`.
