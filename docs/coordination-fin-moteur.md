# Coordination pour finir le moteur

- **Version :** 1.0
- **Révisions récentes :** validation applicative des snapshots avant `RecoverAsync`, refus des classes SQLite invalides de `SlotId`, revue bugs hunter et checklist Agent B.
- **Statut :** Brouillon — répartition à valider par le porteur
- **Date :** 2026-12-30
- **Dépendances :** `docs/etat-du-moteur.md`, `docs/ROADMAP.md`, `docs/matrice-ecart-canonique.md`, ARCH-004, ARCH-007, ARCH-009 et ADR-0009
- **Document parent :** `docs/etat-du-moteur.md`
- **Périmètre :** organisation des travaux restants. Ce document ne vaut ni validation fonctionnelle, ni validation Windows, ni autorisation de workflow GitHub.

## 1. Objectif et point de départ

L'objectif est de **finir le moteur avec l'ensemble des chantiers encore ouverts**, en travaillant en parallèle sans refaire les mêmes tâches. Les fondations et le câblage hôte sont traités d'abord ; les extensions de gameplay et de contenus sont planifiées ensuite, avec leurs validations propres.

Branche de travail : `feature/moteur-familles-jouables`. La répartition initiale part de `8437319` ; chaque nouveau lot part du HEAD poussé le plus récent.

Le socle déjà livré ne doit pas être refait : SQLite v4, migration vers `default`, rétention par slot, reprise isolée par `SnapshotId + SlotId`, comparaison des métadonnées de reprise, durcissement de la capture et des types SQLite, sauvegarde physique `BackupAsync`, contrôle d’intégrité SQLite, capture active par projection et validation adverse des captures sélectionnées, ainsi que le socle de streaming dynamique. La référence locale au 2026-12-30 après le lot de projection des ResourceNode est de **1 460 tests en Debug et en Release**, builds Godot **0 avertissement/0 erreur**, campagne **10/10** et reprise dynamique **2 vérifications**. Ces mesures courantes doivent être rejouées après chaque changement de code ; elles ne valent pas validation Windows ou CI distante. Les totaux des incréments antérieurs restent des mesures historiques.

## 2. Responsabilités

| Acteur | Périmètre attribué | Responsabilité principale |
|---|---|---|
| **Agent A — moteur et intégration** | Fondations C#, persistance, capture/restauration, streaming et fichiers transverses | Corriger les défauts démontrés, terminer les chantiers moteur, intégrer les branches et produire les gates de validation. |
| **Agent B — second agent, Godot/hôte puis extensions** | Code Godot et hôte au lot immédiat, puis les lots gameplay/contenus du §5 après validation | Livrer le workflow Godot du checkpoint et son câblage de test, puis les extensions attribuées, sans toucher aux fondations réservées à l'agent A. |
| **Porteur** | Tests Windows, validations humaines et arbitrages | Exécuter `docs/verification-windows.md` sur une configuration Windows réelle, valider les workflows et autoriser séparément toute CI distante. |

Les tests Windows ne sont attribués à aucun agent. L'agent B ne doit pas les présenter comme faites et ne doit pas modifier la checklist pour simuler une validation.

## 3. Frontières de fichiers pour le lot immédiat

| Propriétaire | Fichiers réservés |
|---|---|
| **Agent A** | `src/Libert.Core/**`, `src/Libert.Persistence/**`, `src/Libert.Simulation/**` hors fichiers de sauvegarde partagés ci-dessous, `src/Libert.Composition/**`, les fichiers de streaming de `Libert.World` et les tests correspondants. |
| **Agent B** | `godot/**`, `tools/HookCampaign/**`, ainsi que `src/Libert.Simulation/Sessions/SessionCoordinator.Saves.cs` et `SessionSaveOptions.cs` uniquement pour le câblage du checkpoint. |
| **Agent A / intégration seule** | `SessionCodecs.cs`, `SessionCapturePayload.cs`, les documents partagés (`etat-du-moteur.md`, `ROADMAP.md`, `matrice-ecart-canonique.md`, ARCH et ADR) et toute fusion. L'agent B signale les changements transverses nécessaires au lieu de les modifier en parallèle. |

Si un fichier partagé devient indispensable au lot de l'agent B, celui-ci s'arrête et demande une attribution avant de l'éditer. Cela évite deux modifications concurrentes du même contrat.

## 4. Travail immédiat, en parallèle

### 4.1 Agent A — fondations du moteur

1. **Terminer l'audit capture/entités/streaming** en lecture seule d'abord. Ne corriger qu'un défaut reproductible et consigner la preuve ; aucun défaut canonical GUID n'est réputé confirmé à ce stade.
2. **Traiter les chantiers de persistance encore ouverts** : récupération automatique après corruption et validation des contrats restants d'ARCH-004. La restauration explicite depuis un backup sain est livrée par `RecoverAsync` avec quarantaine et tests adversariaux ; la configuration de version de production est livrée côté composition au commit `003fbfa`. Le câblage Godot reste à l'agent B (§4.2). La copie physique `BackupAsync` et le contrôle `PRAGMA integrity_check` à l'initialisation sont déjà livrés et ne doivent pas être refaits.
3. **Avancer le socle de streaming sans changer son opt-in** : `CaptureRegionState` fournit un fragment par région depuis l'archive en mémoire et `ReadCapturedState(state, entityIds)` ainsi que la restauration régionale JSON offrent une lecture selective sans décodage des valeurs hors sélection. Le filtrage des systèmes sur les zones actives est livré par la projection active, sans prédicat spatial redondant ni désactivation de systèmes entiers. Les budgets atomiques de transition et le LOD/culling de présentation sont implémentés avec mesures séparées ; l’API de projection en lecture seule des ResourceNode est livrée dans ARCH-010, et restent la calibration des seuils et la politique de gel/simulation des zones éloignées. L'activation par défaut reste écartée ; ce dernier point attend un arbitrage du porteur.
4. **Traiter les fondations transverses restantes** : consolidation des contrats publics et dépendances (`SYS-CORE`), mondes en veille et longues durées (`SYS-CLOCK`), courses longues et dérives de stocks/familles.
5. Ajouter les tests ciblés, relire le diff, puis exécuter les gates complètes avant de pousser le lot validé.

### 4.2 Agent B — ce que le second agent doit faire

> **Relais Agent A → Agent B — 2026-12-30, commit `003fbfa`** : la configuration de production est désormais centralisée côté Agent A dans `SqliteSessionCaptureWriter.ProductionGameVersion`, dont la valeur validée est **`0.1.0`**. Le défaut prototype `SqliteSessionCaptureWriter.PrototypeGameVersion` reste **`unknown`**. Des tests ciblés couvrent l'écriture de `0.1.0` et le refus des versions `null`, vides ou composées d'espaces.
>
> **Câblage encore à faire par l'agent B**, dans son périmètre `godot/**` : dans `godot/Main.Saves.cs`, remplacer `SaveGameVersion = "0.1.0-prototype"` par `SaveGameVersion = SqliteSessionCaptureWriter.ProductionGameVersion`. Le fichier Godot n'a pas été modifié par l'agent A. Après ce câblage, relancer les builds Godot Debug/Release et la campagne de hooks, puis fournir les résultats sur la branche dédiée de l'agent B. Ces mesures ne valent ni validation Windows ni CI distante.

#### Revue bugs hunter — résultat au 2026-12-30

- **Défauts reproduits et corrigés** : un backup au schéma v4 valide mais contenant `PayloadJson = "{ broken"` était accepté par `RecoverAsync`, alors que `LoadAsync` le refuse. Le parcours applicatif de chaque snapshot avec `ListAsync`/`LoadAsync` sur la copie temporaire corrige ce cas. Un second test a aussi prouvé qu'un `SlotId` stocké en BLOB pouvait être lu comme texte puis absent du filtre par slot, laissant la récupération accepter la ligne ; `typeof(SlotId)` est désormais vérifié avant la lecture. Les deux tests adversariaux refusent la base sans modifier l'original ni créer de quarantaine. Les API restent explicites et ne déclenchent aucune reprise automatique.
- **Agent A, métadonnées nommées** : `origin/agent-a/named-save-metadata` (`5b97d29`) a été testée dans un worktree detached : **8/8 `NamedSaveTests` verts**. Ne pas fusionner avant réattribution et intégration des tests de reprise.
- **Agent B, workflows** : sur `origin/agent-b/named-save-history` (`e366cf6`), builds Godot Debug et Release **0 avertissement/0 erreur** et hooks `named-saves`, `slots`, `checkpoint` **3/3 verts** après import Godot et builds Debug/Release ; suite Release **1 406/1 406**. Ce résultat porte sur ce worktree, pas sur l'intégration. Ne pas fusionner en bloc : cette branche mélange Godot et des changements Agent A, et son total ne remplace pas les tests de récupération de l'intégration.

#### Streaming et performance — incrément du 2026-12-30

- `DynamicRegionStreamer.CaptureRegionState(regionId)` produit le JSON de la fermeture d'une région depuis l'archive complète, même si elle est déchargée, sans modifier la projection active. Deux tests couvrent la région distante/restauration sélective et le refus d'une région absente sans mutation ; la suite `DynamicRegionStreamerTests` est **28/28**.
- Cette API ne change ni le format SQLite ni l'activation opt-in. Le filtrage des systèmes sur la projection active est désormais couvert par `DynamicRegionSystemFilteringTests`, sans prédicat spatial redondant. L’API de projection des ResourceNode est traitée dans ARCH-010 ; la calibration des seuils et la politique de gel/simulation des zones éloignées restent à arbitrer.
- **Lecture JSON selective livrée** : `ReadCapturedState(state, entityIds)` valide la structure et toutes les clés de la capture, mais ne décode que les entités demandées avec tous leurs composants. La restauration régionale JSON fait une passe interne de fermeture puis une seconde passe complète pour les entités sources retenues, avant l'unique `RestoreSelected` atomique. Les clés inconnues sont refusées partout ; les valeurs hors sélection ne sont pas décodées dans ce chemin opt-in, tandis que la lecture complète reste stricte. Tests adversariaux **10/10**, restauration régionale **10/10**, suite **1 421/1 421** en Debug et Release, builds Godot **0/0**, campagne **10/10**. Un benchmark indicatif est ajouté à `CaptureBenchmarks`, sans valider de budget de transition.
- **Systèmes sur zones actives et fermeture familiale livrés** : la projection active reste l'unique source de sélection ; Needs/Health, Aging, Incident, Weather, Wander et Regrowth sont couverts, avec fail-open et conservation des entités globales/hors régions/fermetures. La restauration et la projection incluent maintenant l'héritier, les alliances et les conflits familiaux, y compris leurs liens entrants symétriques. Suite **1 434/1 434** en Debug et Release, builds Godot **0 avertissement/0 erreur**, campagne **10/10**, reprises dynamique et objet porté **2 vérifications chacune**.
- **Budgets de transition et LOD de présentation livrés** : reports atomiques
  optionnels, retry asynchrone sans doublon de worker, remplacement explicite du
  focus, carrés/points 2D et cubes/plans 3D, benchmarks .NET et Godot. Mesure
  historique de ce lot : suite **1 456/1 456** en Debug et Release, builds Godot
  **0/0**, campagne **10/10**, reprise dynamique **2 vérifications**. Les seuils
  hard restent à calibrer.
- **Projection des états des ResourceNode livrée — lot du 2026-12-30** :
  `GetResourceNodeProjectionState(s)` expose `Missing`, `Active`, `Archived`,
  `PendingLoad` et `PendingUnload` sans composant ni codec persisté. Les tests
  couvrent le worker bloqué, les préparations obsolètes, la récolte à zéro, la
  repousse active, l’archive figée et le focus explicite. Ciblés Release **4/4**,
  suite **1 460/1 460** en Debug et Release, builds Godot **0/0**, campagne
  **10/10**, reprise dynamique **2 vérifications**. Windows et CI distante non
  validés.

#### Checklist de câblage Agent B — état au 2026-12-30

Les branches de l'agent B partent de HEAD plus anciens que `feature/moteur-familles-jouables`. Avant intégration, repartir du HEAD courant et résoudre les conflicts sans écraser le travail d'un autre agent. Ne pas empiler aveuglément `checkpoint-godot`, `slot-selection-godot` et `named-save-history` : cette dernière contient déjà des versions des workflows slots et checkpoint.

- [ ] **Version de production** : dans `godot/Main.Saves.cs`, remplacer `SaveGameVersion = "0.1.0-prototype"` par `SaveGameVersion = SqliteSessionCaptureWriter.ProductionGameVersion` (`0.1.0`). Conserver `unknown` comme défaut prototype côté composition.
- [ ] **Checkpoint** : intégrer le workflow de `agent-b/checkpoint-godot` (`5488f18`) dans l'hôte courant : `godot/HostSessionCaptureWriter.cs`, `godot/Main.Checkpoint.cs`, les adaptations de `Main.Bootstrap.cs`, `Main.Editor.cs`, `Main.Saves.cs`, `Main.Status.cs`, `Main.cs` et le hook `checkpoint` de `tools/HookCampaign/HookSpec.cs`. Vérifier que les checkpoints sont distincts, que le slot `default` n'est pas remplacé et que la restauration ne change pas la reprise par défaut.
- [ ] **Sélection des slots — conditionnée à l'autorisation du lot UI** : si elle est autorisée, intégrer `agent-b/slot-selection-godot` (`a971abc`) : `godot/Main.Slots.cs`, `godot/Main.SlotsTest.cs`, `godot/SlotSelectionPanel.cs`, les adaptations de `Main.Bootstrap.cs`, `Main.Editor.cs`, `Main.Saves.cs` et le hook `slots`. Vérifier le choix exact, la déduplication, les identifiants invalides et l'absence de fallback entre slots. Sans nouvelle autorisation explicite, ne pas activer cette UI dans le socle.
- [ ] **Sauvegardes nommées et historique — conditionnés à la validation du format/workflow** : après intégration Agent A des métadonnées de `agent-a/named-save-metadata` (schéma v5, `INamedSessionCaptureWriter`, `RenameAsync`), intégrer le workflow Godot de `agent-b/named-save-history` (`e366cf6`) : `godot/Main.NamedSaves.cs`, `godot/Main.NamedSavesTest.cs`, `godot/SaveHistoryPanel.cs`, `godot/SaveNamePanel.cs`, les adaptations d'hôte et le hook `named-saves`. Vérifier le renommage exact `(SnapshotId, SlotId)`, les doublons de noms autorisés et les refus sans modification. Ne pas modifier les contrats partagés sans attribution Agent A.
- [ ] **Récupération explicite depuis un backup** : `RecoverAsync` est une API Agent A, pas un appel automatique à ajouter au démarrage. Si un câblage hôte est demandé, cadrer d'abord la source du backup, l'action utilisateur, la journalisation de la quarantaine et les tests ; ne pas masquer une corruption par une restauration silencieuse. Adapter aussi ce câblage à la version de schéma v5 lorsque les noms de sauvegarde seront intégrés.
- [ ] **Intégration et preuves** : résoudre les conflicts dans `Main.Bootstrap.cs`, `Main.Editor.cs`, `Main.Saves.cs`, `Main.Status.cs`, `Main.cs` et `tools/HookCampaign/HookSpec.cs` ; exécuter les tests ciblés, les tests Debug/Release de la solution, les builds Godot Debug/Release et la campagne complète avec les nouveaux hooks. Pousser sur une branche dédiée validée, jamais directement sur la branche d'intégration. Ne pas revendiquer Windows ou une CI distante sans preuve.

1. **Analyser puis implémenter le workflow Godot du checkpoint** dans l'hôte existant. Le checkpoint doit rester un snapshot `Checkpoint` distinct et non destructif, en réutilisant les APIs v4 déjà livrées. Ne pas modifier SQLite, la reprise par slot ou la comparaison des métadonnées, qui sont réservées à l'agent A.
2. **Câbler et tester ce workflow dans Godot** : ajouter ou adapter les hooks et les tests de `godot/**` et `tools/HookCampaign/**`, vérifier que le checkpoint ne remplace pas la sauvegarde existante et documenter le parcours joueur. Utiliser l'hôte et la scène existants ; ne pas ajouter de scène Godot ni d'UI de slots dans ce socle.
3. **Encapsuler progressivement les écritures directes Godot/logique** dans des cas d'usage de l'hôte, en commençant par le checkpoint et les sauvegardes, sans déplacer les règles métier dans Godot.
4. **Produire une preuve de non-régression** : tests ciblés, builds Godot Debug/Release, campagne de hooks et reprise avec `--dynamic-world` si le chemin l'utilise. Joindre les commandes et les résultats à sa branche.
5. **Ne pas exécuter les tests Windows et ne pas activer les workflows GitHub.** Pousser uniquement une branche dédiée après validation technique de son lot ; ne jamais pousser directement sur la branche d'intégration.

### 4.3 Porteur

- Exécuter la checklist `docs/verification-windows.md` : compilation, tests Debug/Release, lancement Godot, sauvegarde, reprise, refus `--new-game`/`--no-saves`, hooks et campagne.
- Valider ou arbitrer les workflows de checkpoint, les contrats ADR-0009, le format de l'historique nommé et la politique de streaming.
- Autoriser séparément toute activation ou modification d'un workflow GitHub.

## 5. Registre de tout le travail restant

Les lignes ci-dessous restent ouvertes jusqu'à preuve et validation. Elles ne sont pas toutes à implémenter dans le socle actuel : les lots soumis à validation sont explicités.

| Chantier | Contenu restant | Responsable et condition |
|---|---|---|
| Fondations et persistance | Contrats transverses, récupération automatique après corruption SQLite (restauration explicite depuis un backup livrée), validation des contrats ARCH-004, arbitrage du contrat de métadonnées de reprise, capture par région et filtrage des systèmes par projection active livrés | **Agent A**, avec tests et revue d'intégration. La version de production est livrée côté composition ; la sauvegarde physique `BackupAsync` et le contrôle d’intégrité à l’initialisation sont déjà livrés. L'audit ARCH-004 du 2026-12-30 a consigné le point `GameVersion`/`UniverseContext`/`IntegrityStatus` comme décision ouverte, sans modification de code. |
| Streaming et performance | Capture par région, lecture JSON selective, budgets atomiques, LOD/culling de présentation et projection en lecture seule des ResourceNode livrés avec mesures séparées ; restent la calibration des seuils, les cartes/topologie complète et la politique des zones éloignées | **Agent A** pour le code et les mesures ; **porteur** pour l'arbitrage de gameplay. `--dynamic-world` reste opt-in. |
| Checkpoint Godot et hôte | Workflow distinct non destructif, câblage joueur, câblage `GameVersion` vers `ProductionGameVersion`, encapsulation Godot/logique et hooks associés | **Agent B**, au lot immédiat décrit au §4.2. |
| Historique nommé | Format, service et tests de l'historique utilisateur | **Agent B**, après validation du format et du workflow par le porteur ; les fichiers transverses sont intégrés par l'agent A. |
| Sélection UI des slots | Parcours de choix d'un slot et validation du workflow joueur | **Hors socle actuel** : ne pas l'implémenter sans nouvelle autorisation explicite. Si elle est autorisée, attribuer le lot à **l'agent B** après définition du workflow. |
| Contenus et outillage (`SYS-DATA`, `SYS-TOOLS`) | Localisation, import/export, traçabilité individuelle des activités/métiers et sémantique d'exécution des contenus | **Agent B**, dans des lots validés séparément ; aucun nouveau contenu JSON dans le socle actuel. |
| Personnages et relations (`SYS-CHAR`, `SYS-LINEAGE`, `SYS-HEALTH`, `SYS-PERSONALITY`, `SYS-REL`) | Avatar modulaire, rigs, morphologie et parité 2D/3D ; génétique, grossesse, testament et succession ; maladies, handicaps et conséquences visuelles ; mémoire, préférences, confiance, réputation et historique relationnel | **Agent B**, un domaine à la fois après cadrage et tests d'acceptation. |
| PNJ, population et société (`SYS-NPC`, `SYS-POP`, `SYS-SOCIETY`) | Objectifs, habitudes, simulation détaillée/intermédiaire/agrégée ; migrations, mariages, épidémies et agrégation démographique ; institutions, droit, titres et politique | **Agent B**, après arbitrage des règles et des niveaux de simulation. |
| Économie et métiers (`SYS-ECON`, `SYS-JOBS`) | Demande, prix, monnaie, propriété, faillite, héritage ; carrières, formation, activités automatiques et résultats | **Agent B**, avec validation des règles et sans écrire de C# pour un métier lorsqu'un format de contenu validé sera prévu. |
| Activités, combat, transport et apprentissage (`SYS-ACT3D`, `SYS-COMBAT`, `SYS-TRANSPORT`, `SYS-LEARNING`) | Exécuteur générique, effets différés et activités pilotées par les documents ; combat direct/automatique, guerre et mobilisation ; montures, bateau, aviation, véhicules, services et itinéraires ; école, cours, examens et révision | **Agent B** seulement après validation distincte. ADR-0009 est `Accepté` pour les contrats minimaux ; aucun exécuteur générique, contenu JSON ou scène Godot dans ce socle sans validation distincte. |
| Univers, époques et magie (`SYS-MAGIC`, univers supplémentaires) | Univers et époques supplémentaires avancés ; extension fantastique optionnelle | **Agent B** après nouveau cadrage. Ne pas activer la magie par défaut dans l'univers réaliste actuel. |
| Art et assets (`SYS-ART`) | Pack Drive, rigs, modularité, éclairage, licences et budgets niveau A | **Porteur/responsable artistique** pour les assets et licences ; code de rendu éventuel attribué séparément. |
| Plateformes et exploitation (`SYS-OPS`, `SYS-QUALITY`) | Validation Windows, packaging, crash reports, benchmarks reproductibles et licences | **Porteur** pour Windows, licences et autorisations ; **agent B/intégration** pour le packaging et les crash reports après cadrage. |
| CI distante | Workflows GitHub et run distant vert | **Bloqué tant que le porteur n'a pas donné une nouvelle autorisation explicite.** Aucun agent ne les active ou ne les modifie. |

## 6. Règles de collaboration et de livraison

1. Partir du même HEAD poussé le plus récent, mais travailler sur des branches ou worktrees distincts. Ne pas utiliser `git checkout` ou `git reset` sur ce chantier.
2. L'agent B pousse sa branche dédiée après ses tests ; l'agent A relit le diff, intègre puis pousse uniquement les modifications validées sur la branche de travail convenue.
3. Ne pas éditer simultanément les fichiers transverses ou les documents partagés. L'intégration et la mise à jour de ces documents sont centralisées par l'agent A.
4. Pour chaque incrément : tests ciblés, `dotnet test Libert.sln` en Debug et Release, builds Godot Debug/Release, campagne et nouveaux hooks. Ne pas revendiquer une validation Windows ou une CI distante sans preuve correspondante.
5. Ne pas fusionner vers `main`, ne pas s'auto-valider et ne pas contourner un refus de restauration ou de sauvegarde.
6. Les statuts `Proposé`, `À confirmer` et `Ouverte` restent ouverts tant que le porteur ne les a pas arbitrés. ADR-0009 est `Accepté` pour les contrats minimaux ; les APIs legacy de sauvegarde restent sur `default`.

## 7. Critère de fin

Le moteur est considéré comme terminé seulement lorsque tous les lots du registre ont soit une implémentation testée et validée, soit une décision explicite de report avec son arbitrage. La validation technique locale ne remplace pas la validation humaine Windows, les validations fonctionnelles ni l'autorisation éventuelle de la CI.
