# ARCH-000 — Cadrage initial du moteur

**Version :** 1.1  
**Statut :** cadrage de référence ; architecture détaillée à produire  
**Décisions techniques associées :** ADR-0001

## 1. Objectif

Définir les contraintes et les grands domaines du moteur Libert-. Ce document ne remplace pas les spécifications détaillées, contrats d'API ni diagrammes de composants à produire dans ARCH-001 et les documents spécialisés.

## 2. Principes d'architecture

- Socle commun indépendant des contenus d'univers et d'époque.
- Modules spécialisés activables selon le contexte.
- Services centraux pour les capacités transversales.
- Combinaison raisonnée d'interfaces, d'événements et d'appels directs.
- Séparation entre logique métier/simulation et présentation Godot.
- Données configurables et versionnées pour les contenus.
- Tests automatisés et mesures de performance intégrés au développement.

## 3. Domaines logiques envisagés

| Domaine | Responsabilité principale |
|---|---|
| Core | Identité de session, cycle de vie, horloge, configuration, événements et contrats communs |
| Simulation | Ordonnancement des systèmes, temps simulé, niveaux de détail |
| World | Géographie, territoires, villes, infrastructures, navigation et streaming |
| Characters | Identités, corps, lignées, génétique, santé, compétences et relations |
| AI | Décision des PNJ, objectifs, habitudes, mémoire et délégation |
| Economy | Production, ressources, marchés, propriété, patrimoine et échanges |
| Society | Familles, institutions, politique, lois, conflits et culture |
| Gameplay | Activités, métiers, interactions et expériences 3D |
| Content | Schémas, validation, chargement et versionnement des contenus |
| Persistence | Sauvegardes, migrations, intégrité et restauration |
| Presentation | Interfaces, scènes 2D/3D, caméra, animation et feedback |
| Tools | Éditeurs, diagnostics, import et outils de production |

Ces domaines sont des frontières conceptuelles initiales, pas encore des projets C# définitifs.

## 4. 2D, 3D et transitions

Le monde 2D et les espaces 3D doivent représenter un même état de jeu. L'entrée dans une activité 3D charge le lieu correspondant au contexte du personnage. Les personnages 2D et 3D partagent identité, personnalisation et état pertinent.

Les scènes peuvent être préchargées en arrière-plan, sous contrôle d'un budget mémoire et CPU. Le préchargement est annulable et ne doit pas dégrader la simulation active.

## 5. Simulation et agents du jeu

Les PNJ du jeu sont des entités simulées, distinctes des agents IA utilisés pour développer le projet. Les niveaux de simulation varient selon proximité, importance et besoins du gameplay. Les systèmes doivent être déterministes autant que possible lorsque cela facilite sauvegardes, tests et reproduction des anomalies.

Aucune simulation ne progresse lorsque le jeu est fermé. La reprise se fait depuis l'état persistant.

## 6. Multithreading et moteur Godot

Le thread principal reste responsable des interactions avec Godot, des nœuds, scènes, interface et rendu. Les workers C# effectuent des calculs indépendants et retournent des résultats de données. Les tâches sont bornées, priorisées, annulables et adaptées au nombre de cœurs. Aucun worker ne manipule directement les objets de scène Godot.

## 7. Persistance

La persistance doit gérer plusieurs emplacements, sauvegardes automatiques et manuelles, points de sauvegarde avant événements décisifs, migrations de schéma et intégrité. Une sauvegarde décisive doit être distincte et ne pas écraser les précédentes.

Les contenus statiques éditables et l'état de partie sont séparés. Les détails de sérialisation sont définis dans ADR-0001.

## 8. Contraintes de performance

Configuration de référence initiale : PC Windows modeste communiqué pour le projet, avec 8 Go de RAM et GPU dédié ancien de 2 Go VRAM. Les identifiants matériels personnels ne sont pas consignés ici.

- Cible nominale : 60 FPS dans les scènes courantes.
- Plancher de repli visé : 30 FPS dans les situations chargées.
- Résolution de test initiale : 1280 × 720.
- Priorité au profil bas et à la stabilité mémoire.
- Les objectifs doivent être vérifiés par prototypes et mesures réelles ; ils ne constituent pas une garantie.

## 9. Prochaine architecture à produire

ARCH-001 devra définir :
- diagramme de contexte et frontières de modules ;
- solution C# et conventions de dépendances ;
- contrats des services centraux ;
- événements et règles de communication ;
- cycle de vie et ordonnancement de simulation ;
- architecture de persistance et migrations ;
- intégration Godot, ressources et scènes ;
- chargement de contenu et validation de schémas ;
- stratégie de tests, diagnostics et performance.
