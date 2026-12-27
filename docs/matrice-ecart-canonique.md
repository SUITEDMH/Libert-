# Matrice d’écart — moteur Libert et documentation canonique

Date de la revue : 2026-12-23
Périmètre : premier socle C# / Godot .NET du dépôt `Libert-`, branche `feature/p0-data-contracts`.

## État Git et validations après l’incrément pierre

- Code de `feature/p0-data-contracts` validé : `1e10a28` ; la matrice est tracée dans un commit de documentation séparé. Branche distante : `7118d46` (aucun push de ces increments).
- `main` local : `9e05b91`, fusion locale réalisée ; `origin/main` : `acfed62`.
- `origin/trial-reprise-merge` : `ccf608b`. `main` n’a pas été publié.
- Incréments de code : `ccf608b` (pas du joueur), `1ce9f9f` (métadonnées de contenu), `a8d2bc5` (versions de contenus dans les sauvegardes), `1e10a28` (interactions de la pierre).
- Dernière passe complète sur le code `1e10a28` : **1108/1108 tests Debug et Release**, builds Godot Debug/Release **0 avertissement/0 erreur**, **8/8 hooks verts**, hook activité manuel **5/5 vérifications**.
- Passe bug hunter pierre/`_carried` depuis HEAD `714f6b2` : **1122/1122 tests Debug et Release**, builds Godot Debug/Release **0 avertissement/0 erreur**, campagne **8/8**, activité **5/5**, collision **6/6** et reprise portée **1/1**. Ce sont des résultats locaux, pas une validation humaine.
- Aucun workflow GitHub n’est validé comme vert. Sur demande de l’utilisateur, les workflows sont suspendus ; le déclencheur temporaire a été retiré dans `7118d46`.
- La validation Windows, le débordement de l’éditeur en 1280×720, l’arbitrage `activity`/`sprite` et l’exclusion `char-001-prototype` restent ouverts.

## Sources consultées

- Drive : `03_Architecture_du_moteur_commun.pdf`, v1.0, 22 décembre 2026, notamment pages 2 à 5.
- Drive : `02_Matrice_exigences_et_systemes.pdf`, v1.0, 22 décembre 2026, pages 2 à 5 ; lecture intégrale.
- Drive : `05_Specifications_techniques.pdf`, v1.0, 22 décembre 2026, notamment pages 2 à 5.
- Drive : `Cahier_conception_moteur_commun_v2_0.pdf`, v2.0, pages 2 à 5 et 21 à 22 ; lecture partielle.
- Drive : `Bible_document_maitre_v1.1_cadre_et_registre.md`, registre des décisions ; lecture partielle.

Les deux derniers documents n’ont pas été lus intégralement : leurs passages tronqués ne sont pas traités comme du contenu lu.
- Code : projets `src/Libert.*`, hôte `godot/`, documentation `docs/etat-du-moteur.md` et `docs/verification-windows.md`.

Les documents du Drive sont des références à examiner, pas une preuve que chaque règle a déjà été implémentée. Les décisions récentes explicitement validées par le concepteur priment en cas de contradiction. Le niveau 3D retenu dans la documentation est **A**, et non AA.

## Lecture des statuts

- **Socle présent** : le module ou le mécanisme existe et ses tests passent, sans que cela prouve toute la conformité canonique.
- **Partiel** : une première implémentation existe, mais un ou plusieurs critères d’acceptation canoniques restent à couvrir.
- **Non repéré** : aucun module dédié n’a été identifié dans `src` lors de cette passe ; ce n’est pas une preuve mathématique d’absence dans tout le dépôt.
- **À valider** : le point dépend d’un prototype, d’une mesure ou d’une validation humaine.

## Matrice des systèmes canoniques

| Système | Priorité canonique | État dans le code actuel | Écart principal à combler | Preuve attendue avant de le déclarer terminé |
|---|---|---|---|---|
| `SYS-CORE` | P0 | **Socle présent** : identifiants, résultats, événements, temps, store et tests. | Documenter les contrats publics et les dépendances dans des ADR. | Tests sans univers chargé et revue des interfaces. |
| `SYS-DATA` | P0 | **Partiel** : catalogue, éditeur, JSON, validation, métadonnées optionnelles (`1ce9f9f`) et versions de définitions dans les sauvegardes (`a8d2bc5`) existent. | Localisation, import-export et liens de traçabilité avec les sources restent à compléter. | Pack valide accepté, pack invalide refusé, références, provenance et versions traçables. |
| `SYS-WORLD` | P1 | **Partiel** : zones, terrains, collisions, climat, déplacement et interactions de la pierre (`StoneInteractions`, `1e10a28`) existent. | Carte générale, régions, topologie et streaming spatial ne sont pas couverts. | Parcours 2D entre zones et test de cohérence de la carte. |
| `SYS-CLOCK` | P0 | **Socle présent** : `SimulationClock`, boucle, ordonnanceur, pause et vitesse. | Veille de plusieurs mondes et scénarios de longue durée restent à démontrer. | Horloge contrôlée, graine fixe, session active puis monde en veille. |
| `SYS-CHAR` | P1 | **Partiel** : identité, apparence, besoins, sprites et salle 3D existent. | Avatar modulaire, rigs, morphologie et parité complète 2D/3D restent à couvrir. | Même identité et même état avant/après transition, avec capture de contrôle. |
| `SYS-LINEAGE` | P2 | **Partiel** : parenté, familles, naissances et historique existent. | Génétique, grossesse, succession et testament ne sont pas couverts. | Transmission sur plusieurs générations et cas sans héritier. |
| `SYS-HEALTH` | P2 | **Partiel** : santé, besoins, vitalité et vieillissement existent. | Maladies, handicaps, grossesse et conséquences visuelles restent à couvrir. | Santé persistante et conséquences mesurables après rechargement. |
| `SYS-PERSONALITY` | P2 | **Partiel** : composants de personnalité existent. | Mémoire, préférences et effet sur les décisions ne sont pas prouvés. | Un événement devient un souvenir et modifie un comportement attendu. |
| `SYS-REL` | P2 | **Partiel** : relations et liens sociaux existent avec leurs codecs. | Historique, confiance, réputation et conséquences restent à compléter. | Relation persistante et historique après sauvegarde/rechargement. |
| `SYS-NPC` | P2 | **Partiel** : besoins, errance, walkers et rayon de simulation existent. | Objectifs, habitudes et simulation détaillée/intermédiaire/agrégée ne sont pas couverts. | Même résultat logique entre niveaux de simulation, avec invariants. |
| `SYS-POP` | P2 | **Non repéré comme système dédié** ; naissances et vieillissement basiques existent. | Migrations, mariages, épidémies et agrégation démographique restent à construire. | Bilan démographique reproductible pour une région active. |
| `SYS-SOCIETY` | P3 | **Non repéré comme système dédié** ; familles et relations seulement. | Institutions, droit, titres et politique restent à construire ou à reporter explicitement. | Une décision politique a un effet persistant. |
| `SYS-ECON` | P2 | **Partiel** : stocks, échanges, gisements et repousse existent. | Demande, prix, monnaie, propriété, faillite et héritage restent à couvrir. | Le prix varie selon production, demande, saison ou événement. |
| `SYS-JOBS` | P2 | **Partiel** : occupation, métiers, compétences et contenus de métiers existent. | Carrières, formation, activités automatiques et résultats restent à compléter. | Un métier est ajoutable par données sans écrire de C#. |
| `SYS-ACT3D` | P1 | **Partiel** : salle 3D, transition, store partagé et gestes de la pierre encapsulés (`1e10a28`) existent. | Contrats génériques `ActivityDefinition`, `ActivityContext`, `ActivityResult` absents ; activité encore codée en dur ; hook activité manuel non inclus dans la campagne des 8 hooks. | Entrer, agir, quitter, puis retrouver un état 2D cohérent avec test automatisé. |
| `SYS-COMBAT` | P3 | **Non repéré comme module dédié.** | Combat direct, automatique, guerre et mobilisation restent à construire ou à reporter. | Résolution directe et automatique avec les mêmes règles. |
| `SYS-TRANSPORT` | P3 | **Partiel basique** : pas et déplacement existent. | Montures, bateau, aviation, véhicules, services et itinéraires restent à couvrir. | Voyage refusé sans infrastructure requise, avec coût et durée calculés. |
| `SYS-LEARNING` | P3 | **Partiel basique** : compétences existent. | École, cours, examens et révision restent à construire. | Question adaptative issue d’un contenu validé. |
| `SYS-MAGIC` | P3 | **Non repéré** ; l’univers préhistorique actuel est réaliste. | Ne pas activer la magie par défaut ; définir plus tard une extension pour univers fantastiques. | Univers réaliste sans magie et pack fantastique optionnel. |
| `SYS-ART` | P1/P4 | **Partiel** : sprites du personnage, avatar et salle 3D existent. | Pack Drive v1 non inspecté/intégré ; rigs, modularité, éclairage, licences et budgets niveau A à valider. | Inventaire des assets, provenance/licences et captures conformes à la charte A. |
| `SYS-STREAM` | P4 | **Partiel basique** : rayon de simulation et transitions locales. | Cellules, ressources, préchargement, déchargement, LOD, culling et budgets non couverts. | Benchmark de transition sans chargement bloquant hors budget convenu. |
| `SYS-SAVE` | P0/P1 | **Partiel avancé** : SQLite versionné, migrations, snapshots `Manual`, `Automatic`, `Decisive`, reprise et versions de définitions dans les captures (`a8d2bc5`). La reprise legacy sans `contentVersions` est explicitement couverte pour le système stateless `ai.health`. | Slots/historique/checkpoint utilisateur, versions de packs au sens pack et scénarios Windows restent à arbitrer ou compléter. | Sauvegarde/rechargement sans perte et checkpoint distinct non destructif. |
| `SYS-TOOLS` | P0/P3 | **Partiel** : bibliothèque, CLI et panneau d’édition de contenu existent. | Import/export, documentation et certains contrats de création restent à compléter. | Ajout d’un métier ou événement sans écrire de C#. |
| `SYS-QUALITY` | P0 | **Socle présent** : 1108 tests locaux Debug/Release, builds Godot Debug/Release 0/0 et 8 hooks verts sur `1e10a28` ; hook activité manuel 5/5. | Aucun workflow GitHub distant validé et workflows suspendus sur demande ; benchmarks et licences à compléter. | CI validée uniquement avec une nouvelle autorisation de l’utilisateur, puis benchmarks reproductibles. |
| `SYS-OPS` | P4 | **Partiel** : checklist Windows et validations Linux existent. | Validation Windows, packaging, Android et crash reports ne sont pas faits. | Build Windows reproductible et essai sur configuration réelle. |

## Constats transverses importants

1. **Frontière Godot / logique** : le pas du joueur (`PlayerSteps`, `ccf608b`) et les gestes de la pierre (`StoneInteractions`, `1e10a28`) sont encapsulés. D’autres writes de création, de réconciliation et de hooks restent directs dans l’hôte. La documentation canonique demande que les scènes appellent des cas d’utilisation plutôt que de modifier arbitrairement les données ; ce reste un chantier progressif.
2. **Prototype vertical** : la carte 2D, le personnage, la salle 3D et la sauvegarde/reprise existent. Le hook activité manuel vérifie 5 cas, dont le refus hors portée, mais les contrats génériques d’activité et une activité pilotée par les documents ne sont pas encore démontrés. Le porteur de la pierre est persisté par `world.carried_by`; une capture legacy sans ce composant reste lue comme une pierre au sol.
3. **Sauvegarde** : le socle SQLite est plus avancé que la simple liste des dettes : il connaît les snapshots manuels, automatiques et décisifs. Il faut vérifier les cas d’utilisation et les scenarios Windows avant de conclure que tout est couvert.
4. **CI** : les tests locaux sont verts, mais aucun run distant n’est confirmé vert. Les workflows restent suspendus sur demande de l’utilisateur ; ne pas les relancer ni les brancher sur les PR sans nouvelle autorisation explicite.
5. **Assets Drive** : le pack `Liberte_Totale_Sprites_Godot_v1.zip` de 25,4 Mo et les paquets d’animaux existent sur le Drive, mais aucun n’a été inspecté ou intégré dans cette passe.

## Increments déjà réalisés

| Commit | Lot | Validation locale exacte |
|---|---|---|
| `ccf608b` | Encapsulation du pas du joueur et adaptation Godot. | 1076/1076 tests Debug/Release, builds Godot Debug/Release 0 avertissement/0 erreur, campagne 8/8, collision 6/6. |
| `9e05b91` | Fusion locale de `trial-reprise-merge` dans `main`. | `origin/main` inchangé ; publication interdite sans nouvelle confirmation explicite. |
| `1ce9f9f` | Métadonnées optionnelles de contenu et préservation dans l’éditeur. | 1089/1089 tests Debug/Release, builds Godot Debug/Release 0/0, campagne 8/8. |
| `a8d2bc5` | Versions de définitions dans les captures, l’écriture et la reprise. | 1098/1098 tests Debug/Release après exécutions `--no-build` avec exit 0, builds Godot Debug/Release 0/0, campagne 8/8 dont reprise. |
| `7118d46` | Retrait du déclencheur CI temporaire et du fallback. | Aucun nouveau run lancé ; aucun workflow distant validé. |
| `1e10a28` | Encapsulation du ramassage, du dépôt et du suivi de la pierre dans `Libert.World`, adaptation Godot et hook de refus hors portée. | 10 tests ciblés puis 1108/1108 tests Debug/Release, builds Godot Debug/Release 0/0, campagne 8/8, hook activité manuel 5/5. |

## Lots suivants — choix à confirmer

### Option A — cas d’utilisation Godot/store (réalisé dans `1e10a28`)

Le ramassage, le dépôt et le suivi ont été encapsulés avec les tests des positions acceptées et refusées. L’état porté est maintenant persisté par le composant `world.carried_by`, avec restauration du porteur et lecture legacy comme pierre au sol.

### Option B — contrats d’activité avant le code Godot

Définir les ADR et contrats génériques `ActivityDefinition`, `ActivityContext` et `ActivityResult`, sans modifier le prototype. À faire avant une activité réellement pilotée par les documents.

### Option C — cas limites de sauvegarde P0

La reprise legacy sans `contentVersions` est désormais explicitement couverte pour `ai.health`, avec refus strict pour les autres absences et les captures modernes. Restent les slots/checkpoint et les scénarios Windows. La lisibilité legacy ne doit pas être assimilée à une compatibilité complète.

### Option D — documentation seule

Écrire les ADR de frontière Godot/store, d’activité et de formats de sauvegarde, sans changer le comportement. Utile si l’utilisateur veut verrouiller les décisions avant le prochain code.

Pour tous les lots de code : tests ciblés, solution Debug et Release, builds Godot Debug et Release, campagne de hooks. Les workflows GitHub, les nouveaux sprites Drive, l’amélioration de la position des textes, les personnages et les autres contenus restent hors de cet increment, comme demandé.

## Vérification obligatoire après chaque increment

1. Relire le diff et vérifier qu’aucun changement hors périmètre n’a été introduit.
2. Exécuter les tests ciblés du système modifié.
3. Exécuter `dotnet test Libert.sln` en Debug et Release avec la configuration série utilisée dans le workspace.
4. Compiler Godot en Debug et Release sans avertissement ni erreur.
5. Rejouer la campagne de hooks et tout hook nouvellement ajouté.
6. Faire une validation Windows lorsqu’un rendu, une transition ou une sauvegarde est concerné.
7. Ne pas pousser vers `main` ni fusionner autonomement : validation humaine obligatoire.
