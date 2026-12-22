# ARCH-002 — Spécification du Core et du système de simulation

**Version :** 1.0  
**Statut :** Validé  
**Document parent :** ARCH-001 — Architecture générale du moteur Libert-  
**Décisions de référence :** ADR-0001 et ADR-0002  
**Dépôt :** `SUITEDMH/Libert-`

> Spécification validée par le porteur du projet le 2026-12-22. Les décisions de conception sont adoptées ; les signatures C# exactes et paramètres encore indiqués comme à préciser seront confirmés par le prototype et les tests.

## 1. Objectifs

ARCH-002 doit établir une base technique commune, indépendante de Godot, sur laquelle les autres modules pourront s'appuyer sans créer de dépendances circulaires.

Il définit :
- les identifiants stables et les références entre entités ;
- les résultats et erreurs explicites ;
- le temps réel, le temps d'affichage et le temps simulé ;
- les commandes et événements internes ;
- les contrats d'un système de simulation ;
- les phases, fréquences, priorités et budgets d'exécution ;
- le cycle de vie des systèmes ;
- les règles de concurrence et de déterminisme ;
- les tests et critères d'acceptation du socle.

## 2. Principes de conception

1. **Pas de dépendance à Godot dans Core ou Simulation.**
2. **Pas de dépendance à SQLite dans les contrats du domaine.**
3. **Identité stable :** une entité conserve son identifiant à travers les chargements, sauvegardes et changements de représentation.
4. **Pas de mutation cachée :** toute modification importante est issue d'une commande ou d'un système propriétaire identifié.
5. **Temps explicite :** aucun système métier ne lit directement l'heure système pour faire avancer le monde.
6. **Exécution bornée :** chaque système déclare sa fréquence, sa priorité et ses limites de travail.
7. **Déterminisme recherché :** à entrées, état initial, version de règles et ordre de traitement identiques, les calculs déterministes doivent produire les mêmes résultats.
8. **Compatibilité évolutive :** les contrats publics sont versionnés et les changements incompatibles documentés.

## 3. Identifiants et références

### 3.1 Identifiant d'entité

Toute entité persistante du jeu utilise un identifiant opaque et stable, indépendant de son nom, de son emplacement, de son apparence et de son type concret.

Proposition C# :

```csharp
public readonly record struct EntityId(Guid Value)
{
    public static EntityId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
}
```

Règles :
- un identifiant ne doit jamais être réutilisé après suppression ;
- les identifiants sont générés à la création de l'entité, pas à chaque chargement ;
- les noms et numéros d'affichage ne sont jamais utilisés comme clés d'identité ;
- les références entre modules utilisent l'identifiant, pas une référence directe à un objet mutable appartenant à un autre module.

Les identifiants des contenus statiques sont distincts des identifiants d'entités de sauvegarde. Un contenu peut avoir une clé lisible telle que `prehistoire.outil.pierre_t taillee` (exemple illustratif), tandis qu'une hache concrète possédée par un personnage a un `EntityId`.

### 3.2 Identifiants spécialisés

Des types enveloppes peuvent être introduits lorsqu'ils empêchent réellement les confusions : `CharacterId`, `WorldRegionId`, `ContentId`, `EventId`, `SessionId`. Ils doivent rester convertibles vers les représentations sérialisables communes par des conversions explicites.

Éviter de multiplier les types enveloppes sans bénéfice. Le prototype doit démontrer les besoins avant d'étendre cette liste.

### 3.3 Identifiants de contenu

Un `ContentId` est une clé textuelle stable, normalisée et sensible à la casse selon une règle unique (recommandation : minuscules ASCII pour les identifiants techniques). Un contenu comprend aussi un numéro de version et, si nécessaire, un espace de noms.

## 4. Résultats, erreurs et validation

Les opérations métier qui peuvent échouer pour une raison attendue ne doivent pas utiliser les exceptions comme mécanisme normal de contrôle.

Contrat indicatif :

```csharp
public readonly record struct Error(
    string Code,
    string Message,
    ErrorSeverity Severity);

public enum ErrorSeverity
{
    Information,
    Warning,
    Error,
    Critical
}

public readonly record struct Result(bool IsSuccess, Error? Error)
{
    public static Result Success() => new(true, null);
    public static Result Failure(Error error) => new(false, error);
}

public readonly record struct Result<T>(
    bool IsSuccess,
    T? Value,
    Error? Error);
```

Principes :
- les codes d'erreur sont stables et exploitables par les tests ;
- les messages sont destinés au diagnostic et peuvent être localisés séparément ;
- une erreur attendue (précondition non satisfaite, ressource indisponible) est un résultat ;
- une exception signale une défaillance inattendue ou une violation de programmation et doit être journalisée ;
- les données externes sont validées à leur frontière d'entrée.

Le type final `Result<T>` devra être vérifié avec les contraintes nullable de C# et les types valeur/référence. La proposition ci-dessus illustre le contrat, elle n'est pas encore une implémentation définitive.

## 5. Temps et horloges

### 5.1 Trois notions distinctes

- **Temps système :** horloge du système d'exploitation. Sert aux mesures, journaux et métadonnées de sauvegarde.
- **Temps d'affichage :** delta de rendu et animations d'interface. Il n'est pas une source de vérité du monde.
- **Temps simulé :** calendrier du monde, qui avance uniquement selon les règles de session et de simulation.

### 5.2 Modèle proposé

Le temps simulé est représenté par un compteur monotone de durée de jeu écoulée, associé à un calendrier de monde défini par l'univers et l'époque. Le calendrier ne doit pas être réduit à `DateTime`, car les calendriers historiques, fictifs ou propres à un univers peuvent différer.

Contrats indicatifs :

```csharp
public readonly record struct SimulationDuration(long Ticks);
public readonly record struct SimulationInstant(long Ticks);

public interface ISimulationCalendar
{
    CalendarDate ToCalendarDate(SimulationInstant instant);
    SimulationInstant FromCalendarDate(CalendarDate date);
}
```

`CalendarDate` est un type de domaine à préciser par le module de calendrier/contenu : année, mois, jour, heure, conventions et éventuels calendriers irréguliers.

### 5.3 Vitesse et pause

La vitesse est un facteur contrôlé, pas un changement de la durée physique des tâches. Une session en pause n'accumule aucun temps simulé. Le temps d'affichage et les opérations de sauvegarde restent fonctionnels.

La vitesse doit être bornée et configurable. Les facteurs exacts et raccourcis UI seront décidés dans la conception de l'interface.

### 5.4 Avancement sans dérive

L'horloge accumule un delta mesuré puis converti en durée simulée selon le facteur de vitesse. Les arrondis et fractions non consommées doivent être conservés pour éviter une dérive à long terme. Les calculs utilisent des unités entières ou décimales contrôlées, pas des comparaisons flottantes approximatives pour les instants persistés.

## 6. Commandes et événements

### 6.1 Commandes

Une commande exprime une intention. Elle peut être refusée. Elle est traitée par le module propriétaire via la couche application.

Une commande contient au minimum :
- un identifiant de corrélation ;
- un type/version ;
- l'identité de l'acteur ou de la source, si applicable ;
- le contexte de session ;
- les données nécessaires à l'action.

Les commandes ne sont pas automatiquement des événements. Une commande acceptée peut produire zéro, un ou plusieurs événements.

### 6.2 Événements de domaine

Un événement décrit un fait déjà survenu. Contrat conceptuel :

```csharp
public interface IDomainEvent
{
    EventId Id { get; }
    int Version { get; }
    SimulationInstant OccurredAt { get; }
    SessionId SessionId { get; }
    Guid CorrelationId { get; }
}
```

Les événements sont immuables après publication. Leur nom est formulé au passé (par exemple `CharacterBorn`, `PropertyTransferred`). Ils portent les identifiants et données nécessaires aux abonnés, sans exposer d'objets internes mutables.

### 6.3 Dispatcher

Le dispatcher est interne au processus. Il prend en charge :
- l'enregistrement explicite des abonnés ;
- un ordre de traitement défini ;
- l'interdiction ou la détection des abonnements en double ;
- la gestion des erreurs d'abonnés ;
- les journaux de publication et de traitement des événements importants ;
- le désabonnement au changement de cycle de vie.

Le dispatcher n'est pas un bus réseau et ne promet pas de livraison exactement une fois après crash. La persistance des événements importants ou leur reconstruction relève des contrats de sauvegarde et des modules concernés.

### 6.4 Ordre

L'ordre de traitement est stable dans une même version de règles. Pour éviter les dépendances cachées, les abonnés ne doivent pas dépendre de l'ordre accidentel d'enregistrement. Un ordre explicite ou une priorité déclarée doit être utilisé lorsque l'ordre a une signification métier.

## 7. Contrat d'un système de simulation

Chaque système expose des métadonnées et un cycle de vie contrôlé.

Contrat indicatif :

```csharp
public interface ISimulationSystem
{
    SystemDescriptor Descriptor { get; }
    ValueTask<Result> InitializeAsync(
        SystemInitializationContext context,
        CancellationToken cancellationToken);
    ValueTask<Result> ExecuteAsync(
        SimulationStepContext context,
        CancellationToken cancellationToken);
    ValueTask StopAsync(CancellationToken cancellationToken);
}
```

Le contrat réel devra rester simple. Les systèmes purement synchrones ne doivent pas être forcés à utiliser l'asynchronisme si cela complique inutilement l'ordonnanceur. Le choix entre `void`, `Result` et `ValueTask<Result>` sera confirmé par un prototype.

### 7.1 Descripteur

Un descripteur de système déclare :
- identifiant stable ;
- version ;
- phase d'exécution ;
- priorité ;
- fréquence ou intervalle simulé ;
- budget indicatif de temps CPU ou de travail ;
- dépendances requises et systèmes incompatibles ;
- condition d'activation (univers, époque, contenu, configuration) ;
- politique de reprise après erreur.

### 7.2 Propriété des données

Un système est propriétaire des données qu'il modifie. Les autres systèmes demandent une opération au propriétaire ou consomment un état publié. Les accès concurrents aux mêmes données sont interdits sans contrat de synchronisation explicite.

## 8. Ordonnanceur et phases

### 8.1 Phases

Le tick logique suit les phases validées dans ARCH-001 :

1. collecte et validation des commandes ;
2. systèmes critiques ;
3. systèmes planifiés selon fréquence et budget ;
4. résolution des interactions ;
5. publication des événements ;
6. marquage des données modifiées ;
7. publication d'un résumé de présentation.

Chaque phase a un ordre stable. Les systèmes ne peuvent pas s'inscrire librement à une phase inconnue à l'exécution.

### 8.2 Fréquences

Un système peut être exécuté :
- à chaque tick logique ;
- à intervalle de temps simulé ;
- lors d'un événement pertinent ;
- lors d'une demande explicite ;
- lors d'une transition de contexte.

L'exécution événementielle ne doit pas remplacer une mise à jour périodique lorsque le système doit vérifier une condition dans le temps.

### 8.3 Priorités et équité

Les priorités initiales sont conceptuellement :
- critique : survie, intégrité et événements urgents ;
- élevée : interactions proches et actions du joueur ;
- normale : simulation courante ;
- basse : agrégations lointaines, maintenance et calculs différables.

Un mécanisme d'équité doit empêcher la famine des tâches basses. Les budgets ne doivent pas interrompre une mutation au milieu d'une transaction logique : un système doit travailler par lots ou points de reprise sûrs.

### 8.4 Budget

Le budget est une limite de travail recommandée par tick ou tranche d'exécution. Le dépassement doit être mesuré et signalé. Il peut entraîner le report d'un lot, jamais la perte silencieuse d'une opération.

Les budgets initiaux sont à établir par benchmark sur le PC de référence ; aucune valeur universelle ne doit être inventée à ce stade.

## 9. Cycle de vie et erreurs des systèmes

États proposés :
- Registered ;
- WaitingForDependencies ;
- Initializing ;
- Active ;
- Disabled ;
- Faulted ;
- Stopping ;
- Stopped.

Règles :
- initialisation selon l'ordre topologique des dépendances ;
- activation seulement si les prérequis sont satisfaits ;
- arrêt dans l'ordre inverse des dépendances ;
- une panne de système est isolée lorsque possible ;
- une panne d'un système critique peut mettre la session en pause et demander une intervention ;
- la reprise après panne exige une stratégie explicite, jamais une relance aveugle ;
- chaque transition est journalisée.

Un système optionnel désactivé ne doit pas empêcher le chargement d'une partie si ses données peuvent être conservées sans interprétation active. Une incompatibilité de données bloquante doit produire un message explicite.

## 10. Déterminisme, aléatoire et rejeu

Les systèmes qui utilisent l'aléatoire doivent recevoir un générateur contrôlé par le contexte de simulation. Ne pas utiliser directement un générateur global ou l'heure système.

Chaque flux aléatoire doit être isolable par domaine ou système afin qu'une modification sans rapport ne décale pas toutes les séquences. Les graines et versions de règles nécessaires à la reproductibilité doivent être enregistrées.

Le rejeu complet de tous les événements n'est pas requis pour le premier prototype. En revanche, les tests de règles doivent pouvoir fixer leurs entrées, graines et ordres d'exécution.

## 11. Parallélisme

Le premier ordonnanceur est séquentiel par défaut. Les travaux parallèles sont explicitement déclarés comme calculs sans mutation partagée.

Règles :
- seuls les calculs sur instantanés immuables ou données isolées sont délégués aux workers ;
- les résultats sont validés et appliqués par le propriétaire des données ;
- annulation, priorité et limite de concurrence sont obligatoires ;
- aucun worker n'accède à un objet Godot ;
- l'ordre de collecte des résultats est stabilisé lorsqu'il affecte l'état du monde ;
- le nombre de workers est adapté au nombre de cœurs et au budget mémoire.

Le parallélisme ne doit être introduit qu'après mesure : sur le PC de référence à deux cœurs physiques, trop de workers peuvent ralentir l'ensemble.

## 12. Interfaces minimales de Core

Le projet `Libert.Core` est limité au départ aux éléments suivants :
- identifiants stables ;
- résultats et erreurs ;
- abstractions de temps communes ;
- contrats de commande et d'événement si leur partage est justifié ;
- primitives de diagnostic et corrélation ;
- abstractions de configuration strictement transversales.

Core ne devient pas un fourre-tout. Les règles propres aux personnages, au monde, à l'économie ou aux calendriers restent dans leurs modules.

## 13. Structure de fichiers proposée

```text
src/
├── Libert.Core/
│   ├── Identity/
│   ├── Results/
│   ├── Time/
│   ├── Diagnostics/
│   └── Messaging/
└── Libert.Simulation/
    ├── Clock/
    ├── Scheduling/
    ├── Systems/
    ├── Lifecycle/
    └── Randomness/
```

Les noms et sous-dossiers sont indicatifs. Ne pas créer des fichiers vides uniquement pour matérialiser l'arborescence.

## 14. Tests requis avant stabilisation

### Core
- génération et validation des identifiants ;
- égalité et sérialisation des identifiants ;
- codes d'erreur stables ;
- résultats succès/échec ;
- conversion et comparaison des instants simulés ;
- accumulation du temps sans dérive significative.

### Simulation
- pause et reprise ;
- changement de vitesse ;
- respect des fréquences ;
- ordre stable des phases ;
- ordre explicite des dépendances ;
- absence de famine des priorités basses ;
- annulation et arrêt propre ;
- isolation des erreurs ;
- reproductibilité avec graine fixe ;
- aucune progression lorsque la session est inactive.

### Intégration
- charger une session, avancer le temps, sauvegarder, recharger et comparer l'état ;
- désactiver un système optionnel sans corrompre les données ;
- détecter une dépendance manquante ;
- vérifier qu'aucun système ne modifie directement les données d'un autre.

## 15. Décisions validées

1. **Identifiants :** adopter un identifiant opaque stable basé sur GUID pour les entités persistantes, et des clés textuelles versionnées pour les contenus.
2. **Résultats :** utiliser des résultats explicites pour les échecs attendus ; réserver les exceptions aux défaillances inattendues.
3. **Temps :** utiliser un compteur monotone de temps simulé, séparé du calendrier de chaque univers/époque.
4. **Événements :** utiliser des événements immuables typés avec identifiant, version, instant simulé, session et corrélation.
5. **Dispatcher :** commencer par un dispatcher interne synchrone à ordre explicite ; ne pas construire de bus distribué.
6. **Systèmes :** chaque système déclare des métadonnées, dépendances, phase, fréquence, priorité et budget.
7. **Ordonnanceur :** exécution séquentielle déterministe par défaut ; parallélisme uniquement pour les calculs isolés et mesurés.
8. **Cycle de vie :** gérer explicitement l'initialisation, l'activation, la désactivation, les erreurs et l'arrêt des systèmes.
9. **Aléatoire :** injecter des générateurs contrôlés et séparés par système/domaine.
10. **Première implémentation :** réaliser Core et Simulation sous forme de bibliothèques .NET indépendantes de Godot, puis les tester avant intégration Godot.

## 16. Points à préciser au prototype

- type exact des structures `Result<T>` avec nullable reference types ;
- type exact des unités de temps et de la précision ;
- stratégie de génération GUID et éventuels identifiants spécialisés ;
- API synchrone ou asynchrone de `ISimulationSystem` ;
- représentation des budgets (temps, nombre d'éléments, ou les deux) ;
- stratégie de persistance des événements critiques ;
- stratégie de migration des versions de contrats ;
- mécanisme de reprise d'un système en échec.

Ces choix doivent être décidés à partir d'un prototype compilable et de tests, pas par spéculation.

## 17. Critères de suivi après validation

ARCH-002 est validé. Les points suivants deviennent des critères de suivi pour la spécification C# et la réalisation :
- chaque contrat possède un propriétaire et un périmètre explicite ;
- les notions d'identité, de temps, de résultat et d'événement ne se chevauchent pas ;
- les phases et règles de l'ordonnanceur sont sans ambiguïté ;
- les règles de cycle de vie et de défaillance sont définies ;
- le modèle de déterminisme et de concurrence est compris ;
- les décisions de la section 15 sont approuvées ;
- le plan de tests permet de vérifier les invariants sans lancer Godot.

## 18. Suite de réalisation

1. transformer les contrats validés en spécification C# concise ;
2. créer `Libert.sln`, `Libert.Core` et `Libert.Simulation` ;
3. activer nullable, analyseurs et conventions de compilation ;
4. écrire les premiers tests unitaires ;
5. compiler et exécuter les tests en CI ;
6. intégrer ensuite les modules de domaine et Godot.
