# ARCH-001 — Architecture générale du moteur Libert-

**Version :** 1.1  
**Statut :** Validé  
**Document parent :** ARCH-000 — Cadrage initial du moteur  
**Décisions techniques applicables :** ADR-0001  
**Dépôt :** `SUITEDMH/Libert-`

> Architecture générale validée par le porteur du projet le 2026-12-22. Les contrats détaillés, schémas, seuils de performance et tests restent à spécifier dans les documents techniques suivants. Les noms de projets et de modules sont des noms de travail.

## 1. Objectifs et contraintes

L'architecture doit permettre de construire un jeu de simulation multi-univers et multi-époques à partir d'un socle commun, sans coupler les règles du jeu au moteur de rendu. Elle doit permettre d'ajouter des systèmes et des contenus progressivement, de tester les règles sans lancer Godot et de réduire la charge sur le matériel modeste.

Contraintes structurantes :

- C# porte la logique du moteur, des règles et de la simulation.
- Godot .NET porte l'application interactive, les scènes, le rendu, les entrées et les interfaces.
- Le jeu doit fonctionner hors ligne ; les sauvegardes locales sont prioritaires.
- Aucune progression simulée lorsque le jeu est fermé ou lorsqu'une ligne d'époque n'est pas active.
- Les scènes 2D et 3D présentent le même état de jeu, avec des représentations adaptées.
- Les contenus doivent pouvoir être étendus par données versionnées sans devoir modifier le code pour chaque ajout.
- Le système doit rester mesurable, testable et adaptable aux ressources disponibles.

## 2. Principes non négociables proposés

1. **La simulation ne dépend pas de Godot.** Les règles métier ne manipulent ni nœuds, ni scènes, ni contrôleurs Godot.
2. **Les modules possèdent leurs données.** Un module ne modifie pas directement les structures internes d'un autre module ; il passe par ses contrats.
3. **Les dépendances pointent vers les abstractions.** Les dépendances concrètes sont assemblées au démarrage dans le point de composition de l'application.
4. **Le contenu n'est pas du code.** Les définitions de métiers, maladies, objets et événements sont décrites par des schémas et des données validées. Le code fournit les comportements génériques nécessaires.
5. **Le temps simulé est contrôlé.** L'horloge du jeu ne se confond pas avec l'horloge système.
6. **La concurrence est explicite.** Les workers traitent des données indépendantes ; ils ne touchent pas aux objets Godot.
7. **La persistance est versionnée.** Toute évolution des structures sauvegardées doit prévoir une stratégie de migration ou de compatibilité.
8. **La performance se mesure.** Aucun niveau de population ou de détail ne doit être promis sans benchmark représentatif.

## 3. Architecture en couches

La proposition distingue quatre couches.

### 3.1 Couche domaine et règles

Contient les concepts et règles du jeu : personnages, lignées, monde, économie, société, activités et systèmes d'univers. Elle ne dépend pas de Godot, de SQLite ni de l'interface.

### 3.2 Couche application et orchestration

Coordonne les cas d'utilisation : démarrer/charger une partie, changer de vitesse, entrer dans une activité, demander une décision de PNJ, déclencher une sauvegarde et activer un ensemble de systèmes pour une époque.

Elle orchestre les modules, sans absorber leurs règles métier.

### 3.3 Couche infrastructure

Fournit les implémentations techniques : stockage SQLite, lecture des contenus JSON, journalisation, planification des tâches de fond, diagnostics et outils de migration.

### 3.4 Couche présentation Godot

Gère scènes, nœuds, rendu 2D/3D, caméra, animation, audio, entrées et interface. Elle traduit les actions du joueur en commandes applicatives et présente les états sous forme de vues.

### 3.5 Schéma de dépendances

```mermaid
flowchart TB
    UI[Présentation Godot : UI / scènes / rendu]
    APP[Application et composition]
    CORE[Core et contrats partagés]
    DOMAIN[Modules de domaine]
    INFRA[Infrastructure : SQLite / JSON / logs]
    UI --> APP
    APP --> CORE
    APP --> DOMAIN
    APP --> INFRA
    DOMAIN --> CORE
    INFRA --> CORE
```

Le diagramme représente les dépendances de code à haut niveau. Les modules de domaine ne référencent pas l'assembly Godot. L'infrastructure implémente des contrats définis dans les couches internes ; elle ne doit pas imposer ses détails de stockage au domaine.

## 4. Modules fonctionnels

Les modules suivants sont des frontières de responsabilité. Leur découpage en projets physiques sera confirmé après le prototype de compilation et l'étude des dépendances.

| Module | Responsabilités | Ne doit pas prendre en charge |
|---|---|---|
| Core | Identifiants, résultats, configuration, temps commun, diagnostics, primitives | Règles propres à une époque |
| Simulation | Horloge simulée, ticks, priorités, phases, budgets et activation des systèmes | Rendu et interface |
| World | Carte, géographie, régions, villes, bâtiments, routes, navigation et streaming logique | Présentation graphique des cartes |
| Characters | Identité, apparence logique, corps, santé, compétences, génétique et lignées | Maillage 3D et animation |
| AI | Besoins, objectifs, planification, habitudes, mémoire et décisions des PNJ | Contrôle des agents IA de développement |
| Economy | Ressources, production, propriété, marchés, échanges et patrimoine | Interface commerciale |
| Society | Familles, institutions, lois, politique, culture, conflits et organisations | Rendu des scènes de foule |
| Gameplay | Métiers, activités, interactions, règles de mini-jeux et progression | Implémentation des contrôleurs Godot |
| Content | Schémas, définitions, validation, catalogues et activation contextuelle | Règles de stockage des sauvegardes |
| Persistence | Sauvegardes, chargement, migrations, intégrité et index | Règles métier des personnages |
| Presentation | Scènes, UI, contrôles, caméra, animations et feedback | Calcul des règles de simulation |
| Tools | Éditeurs, inspecteurs, diagnostics, import et outils de production | Logique runtime obligatoire au jeu |

Un module peut être désactivé ou remplacé selon le contexte, mais les dépendances communes et les données persistantes doivent rester cohérentes. L'activation d'un module doit déclarer ses prérequis.

## 5. Organisation proposée de la solution C#

La solution doit rester lisible. Il est préférable de commencer avec un nombre limité de projets et d'extraire un projet séparé lorsqu'une frontière, une dépendance ou une contrainte de test le justifie.

### 5.1 Projets de départ proposés

| Projet | Type | Rôle |
|---|---|---|
| `Libert.Core` | Bibliothèque .NET | Primitives et contrats fondamentaux |
| `Libert.Simulation` | Bibliothèque .NET | Horloge, ordonnanceur et cycle de simulation |
| `Libert.World` | Bibliothèque .NET | Modèle logique du monde |
| `Libert.Characters` | Bibliothèque .NET | Personnages, lignées et états individuels |
| `Libert.AI` | Bibliothèque .NET | Décisions et comportements des PNJ |
| `Libert.GameSystems` | Bibliothèque .NET | Économie, société et gameplay au premier jalon |
| `Libert.Content` | Bibliothèque .NET | Chargement et validation des contenus |
| `Libert.Persistence` | Bibliothèque .NET | Stockage et migrations |
| `Libert.Godot` | Projet Godot .NET | Point d'entrée, scènes, UI et adaptateurs |
| `Libert.Tests.Unit` | Projet de tests | Tests unitaires des règles |
| `Libert.Tests.Integration` | Projet de tests | Tests d'interaction entre modules et persistance |

Les sous-domaines de `Libert.GameSystems` pourront être séparés en projets dédiés lorsque leur taille et leur autonomie le justifieront. Le but n'est pas de créer artificiellement des dizaines de bibliothèques dès le départ.

### 5.2 Arborescence de dépôt cible

```text
Libert-/
├── docs/
│   ├── architecture/
│   ├── decisions/
│   ├── conception/
│   └── gouvernance/
├── src/
│   ├── Libert.Core/
│   ├── Libert.Simulation/
│   ├── Libert.World/
│   ├── Libert.Characters/
│   ├── Libert.AI/
│   ├── Libert.GameSystems/
│   ├── Libert.Content/
│   ├── Libert.Persistence/
│   └── Libert.Godot/
├── content/
│   ├── schemas/
│   ├── common/
│   └── univers/
├── assets/
│   ├── 2d/
│   ├── 3d/
│   ├── audio/
│   └── ui/
├── tests/
│   ├── Libert.Tests.Unit/
│   └── Libert.Tests.Integration/
├── tools/
├── .github/
├── Libert.sln
├── .gitignore
└── README.md
```

Les fichiers Godot générés et caches locaux ne doivent pas être versionnés. Les fichiers sources de scènes, ressources et projets nécessaires à la reconstruction doivent l'être.

## 6. Contrats et communication entre modules

Trois modes de communication sont retenus, chacun avec un usage précis.

### 6.1 Appels directs via interface

À utiliser lorsqu'un résultat est attendu immédiatement et que le demandeur connaît le service responsable : consulter une fiche personnage, demander une estimation de trajet, vérifier une capacité ou exécuter une commande explicite.

Les appels doivent être courts et éviter les chaînes de dépendances profondes.

### 6.2 Événements de domaine

À utiliser pour signaler qu'un fait est arrivé et permettre aux autres modules intéressés de réagir : naissance, décès, changement de propriétaire, mariage, maladie diagnostiquée, bâtiment achevé ou changement politique.

Un événement décrit un fait déjà survenu ; il ne remplace pas une commande. Les événements doivent avoir un identifiant, une version, un contexte de session et un ordre de traitement traçable. Les abonnements doivent être déclarés et désabonnés selon le cycle de vie des systèmes.

### 6.3 Commandes applicatives

À utiliser pour exprimer une intention : déplacer un personnage, démarrer une activité, affecter un métier, conclure un échange ou demander une sauvegarde. La couche application vérifie le contexte, appelle le module propriétaire et retourne un résultat explicite.

### 6.4 Règles communes

- Les données échangées entre modules sont des contrats stables, pas des références à des objets internes mutables.
- Les événements ne doivent pas servir à cacher des appels synchrones indispensables.
- Les événements critiques de sauvegarde et de progression doivent être persistables ou reconstructibles.
- Les erreurs sont des résultats explicites ; elles ne doivent pas être avalées silencieusement.
- Les dépendances circulaires entre modules sont interdites.
- Les contrats transversaux sont revus par l'architecte logiciel principal.

## 7. Services centraux et composition

Les services communs sont assemblés au démarrage par un point de composition unique. Proposition de services :

| Service | Fonction |
|---|---|
| SessionService | État de la partie active et cycle de vie |
| SimulationClock | Temps simulé, pause et vitesse |
| SimulationScheduler | Ordonnancement des ticks et systèmes |
| ContentCatalog | Accès aux contenus validés |
| EventDispatcher | Publication et distribution d'événements |
| SaveGameService | Sauvegarde, chargement et points de restauration |
| WorldQueryService | Requêtes de lecture du monde |
| TaskScheduler | Travaux de fond bornés et priorisés |
| DiagnosticsService | Logs structurés, métriques et traces |
| SettingsService | Paramètres utilisateur et qualité adaptative |

Il ne faut pas créer un « service universel » qui contiendrait toutes les règles. Chaque service doit avoir un contrat restreint, un propriétaire clair et un cycle de vie défini.

L'injection de dépendances doit rester simple au début : composition manuelle ou registre explicite contrôlé par l'application. Une bibliothèque DI externe ne sera ajoutée que si le besoin est démontré.

## 8. Cycle de vie et simulation

### 8.1 États de session proposés

```mermaid
stateDiagram-v2
    [*] --> Initializing
    Initializing --> MainMenu
    MainMenu --> Loading
    Loading --> Running
    Loading --> MainMenu: échec / annulation
    Running --> Paused
    Paused --> Running
    Running --> Saving
    Paused --> Saving
    Saving --> Running
    Saving --> Paused
    Running --> Transitioning
    Paused --> Transitioning
    Transitioning --> Running
    Running --> Closing
    Paused --> Closing
    Closing --> [*]
```

Chaque transition doit être une opération contrôlée. Une sauvegarde en cours ne doit pas être interrompue par une fermeture brutale sans stratégie de reprise.

### 8.2 Horloge

Distinguer :
- temps réel du système, utilisé pour l'interface et les mesures ;
- temps d'affichage, utilisé pour le rendu ;
- temps simulé, utilisé pour faire évoluer le monde.

Le temps simulé avance uniquement lorsque la session et la ligne d'époque sont actives et que le jeu n'est pas en pause. La vitesse du jeu agit sur l'accumulation du temps simulé, pas sur la durée des animations UI.

### 8.3 Ticks et phases

Proposition de phases d'un tick logique :

1. collecter les commandes et changements d'état applicables ;
2. mettre à jour les systèmes prioritaires (événements urgents, besoins critiques) ;
3. exécuter les systèmes de simulation selon leur fréquence configurée ;
4. résoudre les interactions et conflits de modification ;
5. publier les événements de domaine ;
6. marquer les données modifiées pour persistance ;
7. publier un résumé d'état destiné à la présentation.

Les systèmes n'ont pas tous besoin de tourner à chaque tick. Leur fréquence dépend de leur importance, de la distance, de la précision requise et du budget CPU. Les règles de priorité doivent éviter qu'un système peu prioritaire soit affamé indéfiniment.

### 8.4 Pause et événements graves

Les événements graves peuvent demander une pause automatique via une politique configurable. La pause doit arrêter l'avancement du temps simulé, mais laisser fonctionner l'interface, les animations non simulées et les opérations de sauvegarde.

## 9. Personnages, lignées et PNJ

Le module Characters est propriétaire de l'identité et de l'état individuel. Les relations et appartenances familiales sont des liens explicites entre identifiants stables, pas des références imbriquées infinies.

Un personnage doit pouvoir exister sans être instancié en scène Godot. Son état logique comprend au minimum identité, données biologiques pertinentes, apparence descriptive, santé, compétences, traits, relations et historique sélectionné.

La lignée est un graphe de parenté et de succession. La filiation biologique, l'adoption, la tutelle, la garde et la succession doivent être des notions distinctes. Les règles précises dépendent de l'époque et des systèmes actifs.

**Règles de succession actuellement arbitrées (2026-12-30) :** à la mort du `Head`, une désignation explicite unique éligible reste prioritaire. Sinon, le repli automatique promote le premier descendant éligible selon les liens `Biological` ou `Adoptive` : les enfants directs avant les descendants plus éloignés, puis le plus âgé à degré égal, puis l'ordre de création des entités. Les candidats doivent appartenir à la même famille, être nés et vivants, sans seuil d'âge ; le rôle familial `Guardian` peut être promu, tandis que le lien de tutelle `ParentKind.Guardian` reste distinct et ne compte pas comme descendance. Sans descendant éligible, la famille reste vacante. Cette règle se reproduit à chaque génération. Le `Stock` de l'entité famille demeure le patrimoine commun ; le règlement du stock personnel suit le testament existant et alimente ce patrimoine. Le codec `family.succession` et l'événement `FamilyHeadChanged` sont conservés pour les promotions automatiques comme pour les désignations explicites.

Le module AI décide des actions des PNJ à partir d'objectifs, besoins, mémoire et contexte. Il soumet des commandes aux modules propriétaires ; il ne modifie pas directement leurs données. Cette exigence porte sur les décisions : une action choisie par l'IA est soumise comme commande au module propriétaire. Les règles automatiques de simulation ne sont pas des décisions : elles sont portées par un système désigné, qui met à jour l'état concerné tandis que le module propriétaire reste propriétaire du type et du codec — le couplage besoins → santé (`ai.health` sur `VitalAttributes`) est l'exemple actuel. La mémoire doit être sélective et pondérée selon l'importance, la récence et l'utilité.

**État d'implémentation SYS-NPC (2026-12-30, sans modification des décisions validées) :** la vertical slice actuelle fournit des objectifs canoniques sur une horloge de 60 ticks logiques par seconde, et le chemin legacy expose trois cadences (`Detailed`, `Intermediate`, `Aggregated`), avec une mémoire append-only et des codecs de persistance pour l'horloge, la mémoire et la carrière. Les PNJ sociaux sont activés à la matérialisation ; les captures legacy non marquées ne sont pas rétrofitées. Le détail mesuré et les validations restantes sont consignés dans `docs/etat-du-moteur.md` et `docs/matrice-ecart-canonique.md`.

Les personnages historiques documentés doivent être séparés des personnages générés. Les informations non connues ne doivent pas être inventées comme des faits historiques.

## 10. Monde, géographie et représentation

Le module World conserve la représentation logique : coordonnées, régions, territoires, lieux, infrastructures, accessibilité et état des constructions. Les vues 2D/3D consomment des projections de cet état.

La carte globale, les régions et les scènes locales doivent être hiérarchisées. La précision détaillée est chargée autour du contexte utile ; les régions éloignées utilisent des données agrégées. Les systèmes de coordonnées et conversions doivent être centralisés et testés.

Le streaming distingue :
- données persistantes du monde ;
- données chargées en mémoire ;
- ressources visuelles et scènes Godot ;
- données transitoires de navigation.

Le préchargement est annulable, soumis à des budgets CPU/RAM/VRAM et ne doit pas provoquer de double simulation d'une même entité.

## 11. Contenus et univers

Les définitions statiques sont des données JSON versionnées et validées par schémas. Les catégories prévues incluent objets, métiers, maladies, événements, règles d'époque, paramètres de simulation, bâtiments, définitions d'activités et habitudes.

Un contenu peut déclarer :
- identifiant stable et version ;
- univers et époque applicables ;
- prérequis et dépendances ;
- paramètres et références à d'autres contenus ;
- localisation et métadonnées ;
- règles de compatibilité.

Les données ne doivent pas pouvoir exécuter du code arbitraire. Les comportements complexes nécessitant du code sont implémentés par des systèmes génériques en C# et exposés par des paramètres contrôlés.

Un validateur doit détecter les identifiants dupliqués, références manquantes, valeurs hors limites, dépendances cycliques et contenus incompatibles.

## 12. Persistance et sauvegardes

La couche Persistence est seule responsable de l'accès au stockage. Les modules exposent des données sérialisables ou des contrats de capture/restauration ; ils ne manipulent pas directement les connexions SQLite.

Proposition de séparation :
- JSON : contenus statiques et configurations ;
- SQLite : index, métadonnées de partie, état structuré et historique utile ;
- fichiers binaires : uniquement pour les gros blocs dont l'efficacité est démontrée.

Chaque sauvegarde doit contenir au minimum un identifiant, version du format, version du jeu, horodatage, identifiant de partie, contexte d'univers/époque et statut d'intégrité.

Les sauvegardes automatiques, manuelles et décisives doivent être distinguées. Les sauvegardes décisives ne sont jamais écrasées par une sauvegarde ordinaire. L'écriture doit être transactionnelle et tolérer une interruption. Une politique de rétention peut supprimer des sauvegardes automatiques anciennes, jamais les points décisifs sans action explicite de l'utilisateur.

## 13. Godot, 2D et 3D

Le projet Godot constitue le point d'entrée de l'application et le point de composition. Il reçoit les entrées, invoque les cas d'utilisation, observe les états publiés et met à jour les scènes.

Les scènes sont des vues et contrôleurs de présentation. Elles ne sont pas les propriétaires de la vérité métier. Un personnage logique peut être représenté par une vue 2D, une vue 3D ou aucune vue, selon le contexte.

Le passage 2D/3D est une transition de présentation et de chargement :
1. vérifier les prérequis de l'activité ;
2. figer ou synchroniser le contexte logique requis ;
3. charger les données et ressources de la zone ;
4. instancier la scène 3D et lier les vues ;
5. transférer le contrôle au joueur ;
6. à la sortie, réconcilier les résultats de l'activité avec les modules propriétaires.

Les contrôleurs 3D partagent une base de commandes et d'animation, tandis que les activités ajoutent leurs interactions spécifiques. Les données de personnalisation du personnage sont communes aux représentations 2D et 3D.

## 14. Parallélisme et budgets de ressources

Le thread principal Godot reste responsable de toutes les opérations nécessitant l'API de scène et de rendu. Les workers C# peuvent calculer des itinéraires, évaluer des décisions, préparer des données ou traiter des lots indépendants.

Règles :
- aucun accès aux nœuds Godot depuis un worker ;
- entrées immuables ou copiées pour les tâches longues ;
- résultats remis au thread principal ou au propriétaire du module ;
- tâches annulables et dotées d'une priorité ;
- nombre de tâches simultanées borné ;
- files séparées si nécessaire pour éviter qu'une tâche lourde bloque une tâche urgente ;
- mesures de durée, allocations et mémoire par catégorie.

Sur le PC de référence à deux cœurs physiques, la concurrence doit rester modeste. Le multithreading n'est pas automatiquement plus rapide ; le coût de synchronisation doit être mesuré.

## 15. Qualité, tests et observabilité

### Tests

- **Unitaires :** règles métier, calculs, transitions, génétique, économie et invariants.
- **Contrats :** compatibilité des messages et interfaces entre modules.
- **Intégration :** simulation avec plusieurs modules, sauvegarde/rechargement et migrations.
- **Godot :** scènes, transitions, commandes et affichage.
- **Performance :** scénarios reproductibles avec populations et charges définies.
- **Endurance :** longues sessions, croissance des données, fuites et stabilité.

### Observabilité

Les logs doivent être structurés et contenir horodatage réel, temps simulé, session, module, niveau et identifiant de corrélation lorsque pertinent. Les métriques minimales incluent temps par phase de tick, durée des tâches, mémoire, allocations, temps de chargement, FPS et durée des sauvegardes.

Les outils de diagnostic doivent pouvoir désactiver ou isoler un système pour identifier les régressions.

## 16. Sécurité et intégrité

- Les contenus chargés sont validés avant activation.
- Les sauvegardes sont vérifiées avant restauration.
- Les identifiants stables ne sont pas réutilisés après suppression.
- Les opérations destructrices sont explicites et journalisées.
- Aucun secret n'est stocké dans le dépôt.
- Les dépendances tierces sont minimisées et leur version consignée.
- Les agents IA de développement n'ont pas d'autorité implicite de validation ou de publication.

## 17. Décisions validées

Les huit décisions ci-dessous ont été explicitement validées. Elles constituent la base de la conception détaillée :

1. **Découpage physique des projets :** adopter le tableau de la section 5.1 comme point de départ, en gardant Economy, Society et Gameplay regroupés dans GameSystems au premier jalon.
2. **Composition des services :** commencer par une composition manuelle explicite, sans framework DI.
3. **Ordonnancement :** adopter un tick logique avec phases, fréquences différentes par système et budgets de travail.
4. **Événements :** utiliser un dispatcher interne typé, avec ordre de traitement explicite et journalisation des événements importants.
5. **Persistance :** retenir SQLite comme stockage structuré principal, avec sauvegardes transactionnelles et migrations versionnées.
6. **Contenus :** retenir JSON + schémas versionnés, sans exécution de code depuis les fichiers de contenu.
7. **Point d'entrée :** faire de Libert.Godot le point de composition et l'adaptateur de présentation.
8. **Première vertical slice :** session, horloge, personnage simple, zone de monde, vue 2D, transition vers une petite scène 3D, puis sauvegarde/rechargement.

## 18. Validation et critères de suivi

ARCH-001 est validé. Les points suivants deviennent des critères de suivi pour la conception détaillée et la réalisation :
- les frontières et responsabilités des modules sont approuvées ;
- les dépendances interdites et autorisées sont documentées ;
- le découpage initial de la solution C# est accepté ;
- les contrats de communication et le modèle de tick sont compris ;
- les responsabilités de Godot et de la logique C# sont sans ambiguïté ;
- la stratégie de persistance et de contenu est acceptée ;
- la première vertical slice et ses critères de test sont définis.

## 19. Suite de réalisation

À la suite de cette validation :
1. produire les diagrammes de dépendances détaillés et la matrice des modules ;
2. définir les contrats C# de Core et Simulation ;
3. créer la solution et les projets minimaux ;
4. configurer la compilation et les tests automatisés ;
5. réaliser la vertical slice technique avant d'implémenter les systèmes complexes.
