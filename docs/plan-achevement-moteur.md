# Plan d’achèvement du moteur Libert

- **Version :** 1.0
- **Date :** 2026-12-30
- **Statut :** Phase 0 publiée dans `7d970f1`, phase 1 publiée dans `201a632`, contrats d’effets différés publiés dans `28cefdf` et ADR-0011 `Accepté` pour le socle et son activation Godot par défaut ; validation Windows humaine, le test Composition Debug de `28cefdf` et la CI distante restent ouverts
- **Documents liés :** `docs/ROADMAP.md`, `docs/matrice-ecart-canonique.md`, `docs/verification-windows.md`

## Objectif

Stabiliser le moteur et ses fondations transverses, terminer les systèmes de jeu par vertical slices, puis construire le monde préhistorique avec les sprites et animations fournis. Le fait qu’une suite de tests soit verte ne suffit pas à déclarer un système canonique terminé.

## Point de départ et preuves à distinguer

- **Relais SYS-NPC du 2026-12-30 (lot SYS-NPC, base `317c815`)** : objectifs canoniques, niveaux, mémoire, carrière et persistance sont livrés dans la vertical slice, avec `link_harvest` atomique. Gates rejoués : **1 778/1 778 tests en Debug et Release**, builds Godot **0/0**, campagne **16/16**. Windows et CI distante restent ouverts ; les mesures `1 758` et antérieures ci-dessous sont historiques.
- Le checkout Windows affiché à `27f7201` présente **1 709 tests réussis en Debug et 1 709 en Release** pour les suites listées, ainsi que des builds Godot Debug et Release réussis.
- La campagne Windows de hooks ne s’est pas exécutée : le chemin de l’exécutable Godot était encore un placeholder. Les hooks, la reprise et le rendu Windows restent donc à valider avec le vrai exécutable.
- Les correctifs de phase 0 ont été publiés dans `7d970f1` ; les **1 731/1 731** tests en Debug et Release, les builds Godot **0/0** et la campagne **16/16** sont des mesures locales. La validation Windows humaine reste ouverte.
- Phase 1 publiée dans `201a632` : documentation réconciliée, validation ISO 8601 durcie et rollback des activités rendu atomique. Preuves locales de ce lot : **1 744/1 744** tests en Debug et Release, Content **281/281**, Composition **240/240**, builds Godot **0/0**, campagne **16/16**, bug hunter rollback **160/160** et bug hunter ISO sans exception ni désaccord.
- Point historique : contrats d’activités différés publiés dans `28cefdf` avec ADR-0011 alors `Proposé`, représentation immutable, échéance, sélection déterministe et port d’application explicite, sans branchement Godot ni activation runtime. Gates locales de ce lot historique : **1 758/1 758** tests en Debug et Release, builds solution/Godot **0/0**, campagne **16/16**. L’activation par défaut est traitée dans le relais J06 courant.
- Les deux défauts confirmés par l’audit — conversion d’une version de définition trop négative en `int` et décodage d’un testament invalide hors fermeture régionale — ont des reproductions rouges puis des tests verts. La validation d’une région distante invalide est arbitrée à son activation, avec conservation de l’archive et absence de mutation de projection après refus. Les preuves locales sont de **1 731/1 731** tests en Debug et Release, builds Godot **0/0**, campagne **16/16** ; la validation Windows humaine reste ouverte.
- Après la reprise Windows vers `28cefdf`, un test Debug Composition a échoué : `Streamer_PreparationDoesNotBlockUpdateAndCommitsOnTheOwnerThread`, message `Preparation did not start.` au timeout de cinq secondes, avec **1 757/1 758** tests Debug ; Release était **1 758/1 758** et la campagne Godot rapportée restait **16/16**. Au sandbox `6c63673`, le test isolé passe, la suite Composition complete passe trois fois (**240/240** à chaque exécution), et un replay sous un CPU et `DOTNET_ThreadPool_ForceMinWorkerThreads=1` passe également. Ces résultats ne reproduisent pas l’échec Windows : la cause n’est pas établie et le produit n’a pas été modifié. Les commandes Windows étaient entrelacées et un `git switch main` avait été refusé pour modifications locales ; un checkout `main` propre et séquentiel doit être vérifié avant toute correction ou nouvelle validation. Aucun push, fusion ou run CI distant n’est autorisé par cette observation.
- Durcissement des tests Composition : les attentes `ReadStarted` ne bloquent plus le thread xUnit, et les assertions de thread figeant le thread qui appelle réellement `Update`. Une exécution Release intermédiaire a révélé que le continuation pouvait réutiliser le thread worker pour `Environment.CurrentManagedThreadId`; ce défaut de test a été corrigé. Après ce durcissement, les builds solution Debug/Release sont à **0 avertissement, 0 erreur** et `dotnet vstest` sur les **11 assemblies** donne **1 758/1 758** tests dans chaque configuration (logs `/tmp/libert-final2-vstest-Debug.log` et `/tmp/libert-final2-vstest-Release.log`). Les deux passes contraintes à un CPU et `DOTNET_ThreadPool_ForceMinWorkerThreads=1` sont également vertes (**1 758/1 758** par configuration). Ce durcissement ne démontre pas que l’échec Windows est résolu : le replay sur `main` propre reste obligatoire.

## Ordre recommandé

| Phase | Chantier | Résultat attendu |
|---|---|---|
| 0 | **Consolider l’existant** | Corriger les deux défauts confirmés de capture/restauration, appliquer la validation des régions distantes à leur activation, rejouer les tests du testament et effectuer la vraie campagne Windows avec des bases isolées. |
| 1 | **Pipeline de contenu** | Import/export, localisation, provenance et versions de définitions traçables, sans écriture partielle sur un pack refusé. |
| 2 | **Activités et métiers** | Exécuteur générique, effets différés, activités et métiers pilotés par les documents, avec annulation et rollback maîtrisés. |
| 3 | **Simulation de vie** | Objectifs/habitudes PNJ et parité des niveaux de simulation, maladies et handicaps, mémoire/préférences/relations, extensions de lignée si arbitrées. |
| 4 | **Économie et société** | Demande, prix, monnaie, propriété et faillite ; droits de transfert et parts mixtes ; institutions, droit, titres et politique. |
| 5 | **Systèmes P3** | Combat/guerre, transport et apprentissage en vertical slices. La magie reste une extension optionnelle pour un univers fantastique distinct. |
| 6 | **Monde préhistorique et assets** | Réutiliser les documents préhistoriques existants, inventorier les sprites/animations et leurs licences, intégrer atlas et animations, puis valider les vues 2D/3D, la sauvegarde, le streaming et les hooks. |

Les phases ne doivent pas être confondues avec une promesse de date. Chaque phase peut être découpée en plusieurs livraisons, et les arbitrages `Proposé`, `À confirmer` ou `Ouvert` restent ouverts tant qu’ils ne sont pas validés.

## Bug hunter et tests adversariaux

Pour chaque incrément, prévoir au minimum :

1. un test adversarial reproduisant le défaut avant correction, puis le test vert après correction ;
2. les cas limites : valeurs minimales/maximales, entrées malformées, doublons, références absentes, annulation, travail obsolète et absence de mutation après refus ;
3. les invariants de sauvegarde/restauration, de rollback, de conservation des unités et d’isolation des mondes ;
4. les hooks Godot nouveaux ou modifiés, avec bases de test isolées ou `--no-saves` ;
5. les reprises dynamique et multi-mondes, le soak et les captures visuelles lorsque le rendu ou une transition est concerné.

## Porte de validation de chaque incrément

- relire le diff et vérifier l’absence de changement hors périmètre ;
- exécuter les tests ciblés, puis la solution complète en Debug et Release ;
- compiler Godot en Debug et Release sans avertissement ni erreur ;
- rejouer la campagne de hooks avec le vrai exécutable Godot ;
- faire la validation Windows humaine pour le rendu, les transitions, les panneaux et les sauvegardes ;
- ne pas activer par défaut le streaming dynamique ni modifier les seuils sans mesure et décision séparée ;
- ne pas pousser, fusionner ou supprimer de branche sans autorisation explicite.

## Assets préhistoriques

Avant l’intégration visuelle, faire l’inventaire des fichiers fournis : formats, atlas, frames, animations, licences et provenance. Je ne vois pas ces assets dans le worktree actuel ; leur emplacement ou le dossier Drive exact reste à fournir. Les tests doivent couvrir les fichiers manquants ou corrompus, les frames hors bornes, la parité 2D/3D et la conservation de l’état visuel après reprise.

## Prochaine action

Rester dans la consolidation de phase 0 : vérifier sur Windows l’état exact de `main`, les modifications locales (`godot/icon.svg.import` et `godot/project.godot`) et le hash de la sortie, puis rejouer séquentiellement le test Composition en échec sur `main` propre. Ne pas corriger `DynamicRegionStreamer.Async.cs` ou le worker pool sur la seule hypothèse d’un problème de temporisation. La campagne Godot **16/16** rapportée ne remplace pas ce replay ; si l’échec se reproduit, capturer sa file, ses threads et sa préparation avant de décider du correctif. L’ADR-0011 est désormais **Accepté** pour la file persistée, le registre explicite, la reprise des effets et l’activation Godot par défaut ; les validations humaine, Windows et CI distante restent distinctes. Aucun push, fusion ou run CI distant sans autorisation explicite.
