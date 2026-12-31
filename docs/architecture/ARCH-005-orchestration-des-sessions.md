# ARCH-005 — Orchestration des sessions

**Version :** 1.0  
**Statut :** Validé pour réalisation  
**Date de validation :** 2026-12-22  
**Dépendances :** ARCH-001, ARCH-002, ARCH-003 et ARCH-004  
**Décision de validation :** ADR-0005  
**Branche de travail :** `feature/session-orchestration`

> Ce document fixe les contrats de l'orchestration d'une session de simulation. Il décrit le comportement attendu et les critères de vérification ; il ne signifie pas que les fonctionnalités sont déjà implémentées.

## 1. Objet et objectifs

L'orchestrateur coordonne le cycle de vie d'une partie, l'avancement du temps simulé, l'exécution des ticks, les sauvegardes et la restauration. Il constitue la frontière entre les demandes de l'hôte (interface, tests ou futur adaptateur Godot) et le moteur de simulation.

Objectifs :
- garantir des transitions de session explicites et traçables ;
- séparer le temps réel, le temps monotone de simulation et le calendrier de chaque univers ;
- exécuter les ticks dans un ordre déterministe et contrôlé ;
- ne jamais perdre silencieusement du temps simulé accumulé ;
- ne capturer que des états cohérents ;
- isoler les défaillances non critiques et mettre la session en sécurité en cas de défaillance critique ;
- restaurer une session uniquement après validation de la compatibilité et de l'intégrité de ses données ;
- rester indépendant de Godot et testable sans interface graphique.

## 2. Périmètre et dépendances

L'orchestration appartient à `Libert.Simulation` et utilise les contrats de `Libert.Core`. Elle peut demander des instantanés à une abstraction de persistance, mais ne doit pas référencer directement SQLite.

Dépendances autorisées :
- `Libert.Simulation` → `Libert.Core` ;
- une abstraction de snapshot définie dans un contrat approprié ;
- l'hôte compose l'orchestrateur, l'horloge, le scheduler, le dispatcher et les adaptateurs de persistance.

Interdictions :
- aucune dépendance Godot dans Core ou Simulation ;
- aucun accès direct à l'horloge système depuis les systèmes métier ;
- aucun singleton mutable global ;
- aucune progression du temps depuis un système individuel ;
- aucun accès aux nœuds ou scènes Godot depuis les tâches de calcul.

Une seule session active est prise en charge par instance du moteur dans ce premier jalon. Cette limite est volontaire et pourra être réévaluée dans une architecture ultérieure.

## 3. Modèle de session et cycle de vie

### 3.1 États

Le cycle de vie de session expose les états suivants :

| État | Signification |
|---|---|
| Created | Session construite, pas encore initialisée |
| Initializing | Systèmes en cours d'initialisation |
| Running | Session autorisée à exécuter des ticks |
| Paused | Session conservée en mémoire, sans progression simulée |
| Stopping | Arrêt ordonné en cours |
| Stopped | Session arrêtée définitivement |
| Faulted | Session mise en sécurité à la suite d'une défaillance non récupérable |

Les transitions doivent être centralisées et validées. Toute transition illégale retourne une erreur explicite et ne modifie pas l'état.

### 3.2 Transitions autorisées

- Created → Initializing
- Initializing → Running, ou Faulted en cas d'échec non récupérable
- Running → Paused, Stopping ou Faulted
- Paused → Running, Stopping ou Faulted
- Stopping → Stopped, ou Faulted si l'arrêt ne peut garantir un état sûr
- Faulted → Stopping pour nettoyage contrôlé
- Stopped est terminal

Une pause conserve les systèmes et leur état en mémoire. La reprise ne réinitialise pas les systèmes.

Un système peut demander une pause pendant un tick, par exemple lors d'un événement grave : ce tick se termine, aucun autre ne commence et le temps restant est conservé. Il ne peut demander ni arrêt ni nouveau tick, car la fin du tick en cours serait perdue.

Un arrêt est définitif : une session Stopped ne redémarre pas. Pour rejouer, il faut créer une nouvelle session ou restaurer un snapshot.

### 3.3 Responsabilités de l'orchestrateur

Le coordinateur de session :
- valide les demandes de transition ;
- initialise les systèmes via le scheduler ;
- n'autorise l'exécution que dans l'état Running ;
- coordonne pause, reprise et arrêt ;
- centralise la politique de défaillance ;
- coordonne les demandes de sauvegarde aux frontières de ticks ;
- expose un état observable et une trace des transitions.

L'arrêt appelle les systèmes dans l'ordre inverse de leur initialisation, conformément au contrat du scheduler. Les erreurs de nettoyage sont toutes journalisées ; elles ne doivent pas empêcher les autres systèmes d'être arrêtés. Un arrêt raté peut être redemandé : seuls les systèmes qui ne sont pas encore arrêtés sont repris, et la cause de la première panne reste affichée.

Si le jeton d'annulation est observé pendant l'arrêt, le scheduler ne laisse pas `OperationCanceledException` s'échapper : il poursuit le nettoyage des systèmes restants avec `CancellationToken.None`, puis retourne `scheduler.stop_cancelled`. Un système dont l'arrêt a été annulé sans confirmation reste `Faulted` afin de permettre une nouvelle tentative explicite ; les échecs de nettoyage réels sont conservés et combinés avec cette annulation si nécessaire.

## 4. Temps et horloge

### 4.1 Trois notions distinctes

1. **Temps réel monotone** : durée mesurée par l'hôte pour alimenter l'horloge. Il ne sert pas de date métier.
2. **Temps de simulation** : compteur monotone propre à la session, exprimé avec l'unité de `SimulationInstant` et `SimulationDuration` de Core (ticks de 100 ns).
3. **Calendrier d'univers** : représentation propre à un univers (date, heure, saison, année, durée d'une journée, etc.), calculée à partir du temps de simulation par un adaptateur de calendrier.

Le calendrier d'un univers ne modifie pas l'horloge centrale. Plusieurs univers peuvent interpréter le même instant monotone selon des règles calendaires différentes.

### 4.2 Propriété de l'horloge

Une seule horloge centrale appartient à chaque session. Elle est pilotée par l'orchestrateur. Les systèmes reçoivent l'instant et le delta du tick dans leur contexte ; ils ne peuvent ni avancer ni reculer l'horloge.

Le temps simulé ne recule jamais. Une pause n'ajoute aucun temps simulé. Une reprise repart de l'instant conservé, sans compter le temps réel passé en pause.

### 4.3 Conversion du temps réel

L'hôte fournit des durées monotones écoulées. L'orchestrateur les convertit en temps simulé avec le facteur de vitesse sélectionné et conserve les fractions non représentables jusqu'à ce qu'elles constituent une unité de temps simulé. Les calculs doivent éviter les dérives dues aux arrondis répétés et détecter les dépassements numériques.

Le chemin d'exécution logique reste indépendant de l'heure civile et du fuseau horaire.

## 5. Vitesses de simulation

Profils initiaux configurables :

| Profil | Facteur |
|---|---:|
| Pause | 0 |
| Lent | 0,25× |
| Normal | 1× |
| Rapide | 5× |
| Très rapide | 20× |
| Accéléré | 100× |

Ces profils sont des valeurs par défaut, pas des constantes métier. L'hôte peut proposer d'autres profils dans les limites numériques et de performance validées.

Règles :
- un changement de vitesse s'applique aux durées réelles reçues après le changement ;
- il ne modifie jamais rétroactivement le temps déjà accumulé ;
- Pause équivaut à zéro contribution de temps simulé ;
- le facteur demandé et le débit réellement obtenu sont deux mesures distinctes ;
- le moteur ne doit jamais déclarer avoir exécuté un temps simulé dont les ticks n'ont pas été effectivement terminés.

`SessionCoordinator.SetSpeed` retourne un `Result` et refuse `session.coordinator_owned` lorsqu'un appel direct vise une session enregistrée. Les changements sont routés par `WorldCoordinator.SetSpeed(worldId, speed)` ou `SetActiveSpeed(speed)`. Chaque changement accepté alimente `SpeedChangeTrace`, une liste structurée bornée à 400 entrées contenant la session, l'état, l'instant, le dernier tick terminé et les facteurs précédent et courant ; une demande identique au facteur actuel ne crée pas d'entrée.

Le débit effectif peut être inférieur au facteur demandé lorsque la capacité de calcul est insuffisante. Cette dégradation doit être mesurée et signalée à l'hôte, sans falsifier l'instant de simulation. Le débit effectif est le temps simulé divisé par le temps réel transmis par l'hôte, mesuré sur la dernière seconde environ.

## 6. Tick fixe, accumulateur et rattrapage

### 6.1 Pas fixe

La simulation logique utilise un pas fixe configurable. La durée du pas n'est pas fixée dans cette version d'architecture : elle sera choisie par prototype, en tenant compte de la précision temporelle requise et du coût des systèmes.

Chaque tick reçoit :
- l'instant de simulation au début ou à la frontière convenue du tick ;
- un delta fixe, égal au pas ;
- un index de tick monotone ;
- l'identifiant de session et les métadonnées de corrélation utiles.

Un tick est considéré terminé uniquement lorsque toutes ses phases obligatoires sont achevées selon le contrat du scheduler.

Un système qui ne tourne pas à chaque tick doit traiter tout le temps passé depuis son dernier passage. Le scheduler lui transmet donc, à la place du pas, la durée écoulée depuis la fin de son dernier passage terminé, tick en cours compris. Un système exécuté toutes les 60 secondes reçoit ainsi 60 secondes.

Un système à intervalle démarre au premier tick qui atteint son échéance. Les échéances sont calculées à partir de la précédente échéance prévue : un passage en retard ne décale pas les suivants, et la cadence moyenne est tenue même si l'intervalle n'est pas un multiple du pas. Les échéances manquées ne sont pas rejouées, car le passage suivant reçoit tout le temps écoulé.

### 6.2 Accumulateur

Les durées simulées à traiter sont conservées dans un accumulateur. Un tick complet est exécuté chaque fois que l'accumulateur contient au moins un pas fixe.

L'orchestrateur limite le nombre de ticks et/ou le temps CPU consommés pendant une mise à jour de l'hôte afin de préserver la réactivité. Cette limite reporte le travail restant ; elle ne supprime pas le retard accumulé.

### 6.3 Retard et dégradation de débit

- Le retard accumulé est conservé et observable.
- Aucun tick en attente n'est supprimé silencieusement.
- Le moteur peut réduire le débit effectif en limitant le travail par mise à jour et en signalant que la vitesse demandée n'est pas tenue.
- Une adaptation éventuelle du facteur demandé pour les contributions futures doit être explicite, configurable et observable ; elle ne peut pas effacer une dette de simulation déjà accumulée.
- Les seuils de retard, budgets et limites seront calibrés par profil matériel et mesurés par tests de charge.

La politique d'équité du scheduler reste applicable : une limitation budgétaire ne doit pas affamer indéfiniment un système de priorité basse.

## 7. Sauvegarde cohérente

### 7.1 Point sûr

Une demande de sauvegarde peut être reçue à tout moment, mais la capture logique n'a lieu qu'à une frontière sûre entre deux ticks terminés. Elle ne peut pas observer un tick partiellement exécuté.

Le moteur place la demande en attente, termine le tick en cours, puis capture un état cohérent comprenant au minimum :
- SessionId ;
- instant de simulation et index du dernier tick terminé ;
- état du cycle de vie et paramètres de simulation nécessaires ;
- état sérialisé de chaque système participant ;
- fin du dernier passage et prochaine échéance de chaque système à intervalle, sans quoi ils s'exécuteraient tous au premier tick après un chargement (§6.1) ;
- états des générateurs aléatoires contrôlés ;
- identifiants et versions des contenus utilisés ;
- version du format de snapshot et métadonnées de compatibilité.

Une demande faite par un système pendant un tick est capturée à la fin de ce tick, avant le suivant. Si ce tick échoue, la demande est refusée. Une session ne peut être sauvegardée que dans les états Running et Paused.

Pour l'instant, la capture contient l'identifiant de session, l'état du cycle de vie, l'instant, l'index du dernier tick terminé, le pas, la vitesse et le temps en attente. Le reste de la liste sera ajouté à l'étape 5 (§14) : aucune partie ne peut être restaurée avant.

Le contrat exact du sérialiseur et les DTO de chaque système seront définis dans un incrément dédié. Les références d'objets vivants, nœuds Godot ou connexions SQLite ne sont jamais sérialisées.

### 7.2 Modes

- **Manuel** : demande explicite du joueur ou de l'hôte.
- **Automatique** : déclenchement selon une politique configurable. L'hôte choisit l'intervalle, en temps de jeu réel : les pauses ne comptent pas et la vitesse ne change rien. Une sauvegarde automatique attend que la précédente soit écrite et que la partie ait avancé depuis, car elle prend la place d'une plus ancienne (ARCH-004 §3).
- **Avant arrêt** : tentative de sauvegarde avant fermeture ou arrêt volontaire, si l'hôte l'autorise. La session est mise en pause, sauvegardée, puis arrêtée.

L'échec d'une sauvegarde est explicite et ne doit pas être présenté comme un succès. En attendant la journalisation, le résultat de la dernière sauvegarde est consultable sur la session.

La politique de fermeture lorsque la sauvegarde échoue doit être configurable par l'hôte et clairement présentée au joueur. La session n'est alors pas arrêtée et reste en pause : l'hôte peut réessayer, reprendre la partie ou l'arrêter sans sauvegarder.

### 7.3 Capture et écriture

La capture cohérente est effectuée à la frontière de tick. Une fois produites, les données de snapshot sont immuables et détachées de l'état actif ; leur écriture peut alors être asynchrone via l'abstraction de persistance. La réussite n'est confirmée qu'après validation de l'écriture transactionnelle.

Les captures sont écrites une par une et dans leur ordre, car la dernière écrite est celle qui est chargée (ARCH-004 §4). Un arrêt attend la fin des écritures déjà demandées.

La persistance reste indépendante de l'orchestrateur. ARCH-004 définit le prototype SQLite actuel ; son modèle devra évoluer explicitement pour accueillir les métadonnées de restauration.

## 8. Politique de défaillance

### 8.1 Classification

Les systèmes déclarent leur criticité dans leur descripteur. La classification de référence est :

- **Critique** : horloge, intégrité de session et composants sans lesquels aucun état cohérent ne peut être garanti.
- **Essentiel au scénario** : systèmes dont la nécessité dépend du type de partie ou de scénario ; leur politique est déclarée par la configuration du scénario.
- **Secondaire** : fonctionnalités dont la désactivation n'invalide pas la cohérence du monde.

La criticité ne doit pas être déduite d'un nom de système. Elle est déclarée et validée à la composition de la session.

### 8.2 Réactions

- Défaillance d'un système critique : mise en sécurité immédiate de la session, arrêt de toute nouvelle progression et transition vers Faulted.
- Défaillance d'un système essentiel : application de la politique explicite du scénario ; à défaut de politique, traitement conservateur comme défaillance critique.
- Défaillance d'un système secondaire : isolation du système, journalisation et désactivation de ses dépendants selon le graphe de dépendances.
- Perte d'une dépendance par un système critique : traitement comme une défaillance critique, même si la dépendance est secondaire, car le système critique ne peut plus remplir son rôle.
- Exception inattendue : conversion en défaillance tracée ; aucune exception ne doit être ignorée silencieusement.

Ces réactions sont les mêmes pendant l'initialisation : une session démarre sans un système secondaire en échec et sans ceux qui en dépendent, mais ne démarre pas sans un système critique. En attendant la journalisation, la première défaillance de chaque système est consultable sur la session.

Les événements déjà publiés ne sont pas annulés automatiquement. Le moteur ne prétend pas fournir de transaction globale englobant tous les systèmes d'un tick. La cohérence après échec dépend des frontières de mutation et des contrats de chaque système ; les tests devront démontrer qu'un tick interrompu ne peut pas être sauvegardé comme un tick terminé.

Une session Faulted n'est pas reprise automatiquement. Elle peut être nettoyée puis restaurée depuis le dernier snapshot valide.

## 9. Restauration

La restauration s'effectue en deux phases, sans exposer de session Running avant la fin des vérifications.

### 9.1 Phase A — Préparation

1. Charger le snapshot et vérifier son intégrité.
2. Vérifier les versions du format, du moteur, des systèmes et des contenus.
3. Appliquer uniquement des migrations explicites et testées ; refuser les versions inconnues ou incompatibles.
4. Construire un contexte de session isolé.
5. Restaurer l'instant monotone, l'index du tick, les paramètres de vitesse (sans compter le temps passé hors ligne), les passages et échéances des systèmes à intervalle, les états des générateurs aléatoires et les données sérialisées des systèmes.
6. Valider les dépendances et la cohérence croisée des états.

Aucune progression de simulation n'est permise pendant cette phase. En cas d'échec, le contexte préparé est abandonné et le snapshot source reste intact.

### 9.2 Phase B — Activation

1. Initialiser ou réhydrater les systèmes dans l'ordre de dépendance prévu par leur contrat de restauration.
2. Vérifier que chaque système a accepté son état.
3. Réactiver le dispatcher et les services nécessaires sans republier les événements historiques comme s'ils étaient nouveaux.
4. Passer la session à l'état Running en une seule transition, à la fin des vérifications : la session restaurée est immédiatement exécutable et reprend là où la capture l'a figée, sans reprise explicite de l'hôte.
5. N'autoriser les ticks qu'après validation complète.

La restauration exacte n'est garantie que pour les systèmes qui implémentent un contrat versionné de capture/restauration et dont les dépendances sont compatibles. Toute promesse de reproductibilité inter-version exige également un algorithme aléatoire versionné et des contenus compatibles.

## 10. Traçabilité et observabilité

Les transitions de session, changements de vitesse, ticks terminés, retards, sauvegardes, restaurations et défaillances produisent des traces structurées. Les événements métier restent distincts des métriques techniques.

Mesures minimales :
- état de session ;
- index et instant du dernier tick terminé ;
- durée réelle d'exécution d'un tick ;
- nombre de ticks exécutés par mise à jour ;
- durée de retard accumulé ;
- facteur demandé et débit effectif observé ;
- systèmes désactivés ou défaillants ;
- résultat et durée des sauvegardes/restaurations.

Les traces doivent être bornées ou exportables selon une politique qui évite une croissance mémoire illimitée. `SessionCoordinator.SpeedChangeTrace` fournit ce socle pour les changements de vitesse, avec un snapshot en lecture seule et une limite de 400 entrées ; les refus de propriété ne modifient ni la vitesse ni cette trace.

## 11. Contrats à réaliser

Les contrats C# attendus, à préciser par les tests avant stabilisation de l'API, comprennent :
- `SessionCoordinator` : transitions et coordination du cycle de vie ;
- `SessionState` : états explicites et transitions autorisées ;
- `SimulationClock` : instant monotone, pas fixe et accumulateur ;
- `SimulationSpeed` : profils et facteur configurable ;
- `SimulationLoop` : alimentation par durée monotone, budget par mise à jour et rattrapage ;
- abstraction de capture de snapshot et coordination avec le store ;
- contrat de restauration versionné pour les systèmes ;
- politique de criticité et résultat de défaillance ;
- abstractions de temps réel, journalisation et métriques injectées.

Les noms sont indicatifs ; les signatures finales doivent respecter les conventions d'ARCH-003 et les résultats explicites de Core.

## 12. Stratégie de tests et critères d'acceptation

### 12.1 Tests unitaires

- transitions autorisées et interdites pour chaque état ;
- pause sans progression et reprise sans réinitialisation ;
- arrêt terminal et nettoyage inverse ;
- conversion temps réel / temps simulé pour chaque facteur ;
- conservation des fractions et absence de dérive d'arrondi ;
- pas fixe, accumulateur et index de tick monotone ;
- plafond de travail par mise à jour avec retard conservé ;
- changement de vitesse sans effet rétroactif ;
- absence de progression pendant pause, initialisation, arrêt et restauration ;
- défaillance critique, essentielle et secondaire ;
- demande de sauvegarde pendant un tick, capture uniquement à la frontière ;
- échec d'écriture et absence de confirmation prématurée ;
- restauration rejetée pour version ou dépendance incompatible ;
- restauration réussie sans progression avant activation ;
- conservation des états des générateurs aléatoires.

### 12.2 Tests d'intégration

Un scénario sans Godot doit :
1. créer une session et initialiser deux systèmes dépendants ;
2. exécuter des ticks à pas fixe ;
3. changer de vitesse ;
4. mettre en pause puis reprendre ;
5. demander une sauvegarde pendant l'activité et vérifier la capture à une frontière sûre ;
6. arrêter la session ;
7. restaurer le snapshot dans un nouveau contexte ;
8. vérifier l'instant, l'index de tick et les états des systèmes ;
9. reprendre et vérifier la continuité ;
10. provoquer une défaillance critique puis une défaillance secondaire et vérifier les politiques correspondantes.

### 12.3 Critères d'acceptation

ARCH-005 sera considéré implémenté lorsque :
- toutes les transitions sont validées et testées ;
- l'horloge et la boucle sont déterministes pour des entrées monotones données ;
- aucun retard accumulé n'est perdu silencieusement ;
- les ticks terminés sont identifiables sans ambiguïté ;
- la sauvegarde ne capture jamais un tick partiel ;
- les erreurs suivent la politique de criticité ;
- la restauration ne rend pas la session active avant vérification ;
- les tests unitaires et d'intégration passent en Debug et Release ;
- aucune dépendance Godot n'est introduite dans Core ou Simulation ;
- les limites non implémentées sont documentées sans promesse de reprise exacte non démontrée.

## 13. Hors périmètre et décisions réservées

Les éléments suivants ne sont pas fixés par ARCH-005 et nécessitent prototypes ou décisions ultérieures :
- valeur numérique définitive du pas fixe ;
- budgets CPU et nombre maximal de ticks par mise à jour, à mesurer sur le PC de référence ;
- seuils de retard et politique précise d'adaptation du débit ;
- format complet de sérialisation de tous les systèmes ;
- politique de migration métier et compatibilité entre versions majeures ;
- sauvegarde incrémentale, chiffrement, compression et synchronisation cloud ;
- restauration automatique après corruption physique de la base ; la restauration explicite depuis un backup sain est couverte par ARCH-004 ;
- exécution parallèle de systèmes métier ;
- plusieurs sessions actives par processus.

Aucun de ces éléments ne doit être supposé implémenté du seul fait de la validation de cette architecture.

## 14. Ordre de réalisation proposé

1. Contrats d'état et coordinateur de session.
2. Horloge, vitesses et boucle à pas fixe.
3. Politique de défaillance au niveau session.
4. Points sûrs et coordination des snapshots.
5. Contrats de capture/restauration et intégration au store.
6. Tests d'intégration de bout en bout et documentation des limites.

Dans les branches, les commits et les pull requests, « SES-00n » désigne l'étape n.

Chaque incrément doit inclure ses tests automatisés et être livré par pull request. La validation de l'architecture ne remplace ni compilation, ni tests, ni revue de code.
