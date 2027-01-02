# Documentation

## Références principales

| Document | Objet | Statut |
|---|---|---|
| [Vision](conception/VISION.md) | Vision produit, piliers et périmètre | Référence de cadrage |
| [ARCH-000](architecture/ARCH-000-cadrage.md) | Cadrage initial du moteur et des domaines | Base de travail |
| [ARCH-001](architecture/ARCH-001-architecture-generale.md) | Architecture générale détaillée | Validé |
| [ARCH-002](architecture/ARCH-002-core-et-simulation.md) | Spécification du Core et du système de simulation | Validé |
| [ARCH-003](architecture/ARCH-003-specification-technique-csharp.md) | Spécification technique C# du socle | Validé |
| [ARCH-004](architecture/ARCH-004-persistance-et-sauvegardes.md) | Persistance SQLite et instantanés de session | Proposé |
| [ARCH-005](architecture/ARCH-005-orchestration-des-sessions.md) | Orchestration du cycle de vie, du temps, des ticks, des sauvegardes et de la restauration des sessions | Validé pour réalisation |
| [ARCH-006](architecture/ARCH-006-modele-entite-composants.md) | Modèle d'entité et de composants partagé par les modules de domaine | Validé pour réalisation |
| [ARCH-007](architecture/ARCH-007-strategie-tests-et-performance.md) | Stratégie de tests et critères de performance | Proposé |
| [ARCH-008](architecture/ARCH-008-modele-monde-multi-echelles.md) | Spécification du monde multi-échelles | Validé pour réalisation |
| [ADR-0001](decisions/ADR-0001-decisions-techniques-initiales.md) | Décisions techniques P1 à P8 | Validé |
| [ADR-0002](decisions/ADR-0002-validation-architecture-generale.md) | Validation de l'architecture générale | Validé |
| [ADR-0003](decisions/ADR-0003-validation-core-simulation.md) | Validation de la spécification Core et Simulation | Validé |
| [ADR-0004](decisions/ADR-0004-validation-specification-technique-csharp.md) | Validation de la spécification technique C# | Validé |
| [ADR-0005](decisions/ADR-0005-validation-orchestration-sessions.md) | Validation des décisions d'orchestration des sessions | Accepté |
| [ADR-0006](decisions/ADR-0006-validation-modele-entite.md) | Validation du modèle d'entité et de composants | Accepté |
| [ADR-0007](decisions/ADR-0007-mesure-performance-hors-tests.md) | Mesure de la performance hors de la suite de tests | Accepté |
| [ADR-0008](decisions/ADR-0008-modele-monde-multi-echelles.md) | Décisions du modèle du monde multi-échelles | Accepté |
| [ADR-0009](decisions/ADR-0009-activites-contrats-minimaux.md) | Contrats C# minimaux des activités | Accepté |
| [ADR-0010](decisions/ADR-0010-transition-budgets-et-lod.md) | Budgets de transition et LOD de présentation | Périmètre accepté ; calibration proposée |
| [ADR-0011](decisions/ADR-0011-activites-effets-differes.md) | Contrats et activation runtime des effets différés d’activités | Accepté |
| [ADR-0012](decisions/ADR-0012-minijeux-moteur-generique.md) | Mini-jeux : moteur générique, règles pures, fiches versionnées | Proposé |
| [Analyses de fluidité des mini-jeux](conception/MINIJEUX-analyse-fluidite.md) | Critères et analyse par mini-jeu du premier lot | Proposé |
| [Intégration Godot des mini-jeux](architecture/MINIJEUX-integration-godot.md) | Écran F9, fiches, export, vérifications | Proposé |
| [Comparatifs techniques](architecture/MINIJEUX-comparatifs-techniques.md) | Conduite, animation, combat : options et recommandation | Proposé |
| [Mesures de fluidité](conception/MINIJEUX-mesures-fluidite.md) | Coût du moteur de règles mesuré en local (hors rendu) | Mesures locales |
| [Plan 3D](architecture/MINIJEUX-plan-3d.md) | Combats, chasse, conduite, gestes : architecture et phasage | Proposé |
| [Assets 3D](architecture/MINIJEUX-assets-mixamo.md) | Pipeline Mixamo vers Godot 4, licences et manifeste | Proposé |
| [Responsabilités](gouvernance/RESPONSABILITES.md) | Gouvernance et rôles | Validé |
| [Feuille de route](ROADMAP.md) | Étapes de réalisation | Prévisionnel |

## Règles documentaires

- Les décisions durables sont enregistrées dans `docs/decisions/`.
- Les documents d'architecture décrivent composants, responsabilités, contrats et dépendances.
- Les statuts doivent être visibles : brouillon, proposé, validé, obsolète.
- Une décision remplacée reste dans l'historique et référence celle qui la remplace.
- Une fonctionnalité décrite n'est pas réputée développée ou testée sans preuves correspondantes.

### Versionnement documentaire

- Chaque document porte un en-tête complet : **Version**, **Statut**, **Dépendances**, **Document parent**, et ses renvois d'ADR le cas échéant. Les ADR portent **Statut** et **Date**.
- Cycle de statut : `Brouillon / prototype` → `Proposé` → `Validé` (ou `Validé pour réalisation` quand la réalisation suit la validation) ; `Accepté` pour les ADR ; `Obsolète` pour un document remplacé, avec renvoi à son remplaçant.
- Bump de version : `x.9` → `x.10` pour des compléments mineurs ; `x.y` → `x+1.0` pour un changement de portée, de décisions ou de statut validé. La date du dernier changement majeur figure dans le corps du document.
- Une validation se fait sur le document complet, après rendu dans l'arbre principal ; elle est tracée par la fusion git — pas d'annotation de validation dans le corps.
- Tout chiffre mesuré (ARCH-007) porte sa date et sa machine d'origine ; il est remesuré quand le code mesuré change.
- Les conventions de versionnement des **contenus de jeu** (mondes, personnages, traits…) sont détaillées ci-dessous, en attendant leur entrée en production dans un ADR distinct à créer.

### Versionnement des contenus de jeu

- Tout fichier de contenu porte deux champs d'en-tête : `version` (entier strictement positif, commence à 1) et `date` (ISO 8601, dernière modification substantielle).
- `version` n'augmente qu'à une rupture de format ou de sémantique lisible ; une reformulation sans effet de lecture ne l'augmente pas.
- Un lecteur refuse une version plus haute que celle qu'il connaît — jamais d'interprétation silencieuse, jamais de réécriture automatique d'un fichier versionné.
- Toute migration de contenu est explicite, testée sur une fixture de la version précédente, et laisse le fichier source intact (copie ou journal avant écriture).
- La version du **stockage** (`PRAGMA user_version`, ARCH-004) et la version des **contenus** sont indépendantes : elles évoluent séparément.

### Métadonnées d’une définition de contenu

Pendant la migration, une entrée peut porter un objet `metadata` optionnel. Les
anciens documents sans cet objet restent lisibles, mais leur provenance et leurs
textes localisés ne sont pas déclarés : ils ne doivent pas être présentés comme
validés ou sourcés. Une entrée avec `metadata` doit fournir :

```json
{
  "version": 1,
  "status": "validated",
  "provenance": {
    "kind": "primary_source",
    "source": "référence exacte à fournir par l’auteur"
  },
  "labels": {
    "fr": "La pierre",
    "en-US": "The stone"
  }
}
```

- `version` est un entier strictement positif, indépendant du `version` du
  document JSON ;
- `status` accepte `draft`, `proposed`, `validated` ou `obsolete` ;
- `provenance.kind` accepte `primary_source`, `scientific_synthesis`, `debate`
  ou `fiction`, et `source` doit être non vide ;
- `labels` associe des clés de locale ASCII (`fr`, `en-US`, …) à des textes non
  vides. Les identifiants techniques et les références ne changent pas de langue.

Le chargeur refuse les métadonnées mal formées, les statuts ou types de source
inconnus, les versions invalides et les localisations invalides. L’éditeur
conserve les métadonnées lors d’un remplacement de champs de jeu et permet de
les modifier ou de les retirer explicitement avec `SetMetadata`. La validation
d’une source et d’un texte reste une responsabilité humaine de l’auteur du contenu.

### Versions de contenus dans les sauvegardes

Le payload d’une capture peut porter `contentVersions`, un tableau d’entrées
`{ "id": "...", "version": 1 }`. L’hôte remplit ce tableau avec
`ContentCatalog.DefinitionVersions` : la version de `metadata` lorsque celle-ci
existe, sinon la version du document. Les versions sont positives et les identifiants
ne peuvent pas être dupliqués.

À la reprise, `SessionResume` refuse les versions modifiées ou les identifiants
inconnus avec `composition.content_version_mismatch`. Une ancienne liste strictement
incluse dans le catalogue courant est une extension additive : la capture reste
reprenable et ses versions sont complétées avant la prochaine écriture. Les
sauvegardes modernes de l’hôte portent aussi l’ère dans le champ `UniverseContext` :
`composition.universe_context_mismatch` refuse une reprise dans une autre ère.
Une capture legacy sans ces champs reste lisible en préhistoire ; la néolithique
refuse une capture sans contexte, car son origine ne peut pas être identifiée.
L’hôte le signale dans le journal comme une sauvegarde legacy. Les graines aléatoires
et les versions de contrats des systèmes restent portées séparément par le payload.

La lisibilité legacy ne dispense pas de la restauration complète. Pour ce type de
capture uniquement, un système stateless peut être absent s’il porte explicitement
`AllowMissingFromLegacyCapture` ; le seul système concerné actuellement est `ai.health`.
Il redémarre sur le store restauré avec une planification neuve, car son état vit dans
`VitalAttributes`. Toute autre absence est refusée avec `scheduler.restore_missing_system`,
et une capture moderne incomplète reste refusée même si elle omet `ai.health`. La
prochaine sauvegarde contient de nouveau `ai.health` et les versions du catalogue.

### Cas d’utilisation de la pierre

`Libert.World.StoneInteractions` encapsule le ramassage, le dépôt et le suivi de
la pierre. Godot fournit la position entière effective du joueur (cube 3D inclus) ;
le service lit et écrit le `Location` de la pierre dans le store. La portée utilise
`Interest.IsNear` (Chebyshev, borne inclusive). Un ramassage hors portée ou un dépôt
sans pierre portée ne modifie pas la position. Le suivi d’une pierre au sol ne la
déplace pas.

Le composant `world.carried_by` porte l’identifiant du porteur et est présent
uniquement pendant le transport. Il est sérialisé avec les captures et consulté
aussi par `PlayerSteps` pour la collision : une pierre portée par un autre porteur
n’est pas un obstacle au sol. Une capture legacy sans ce composant reste lisible
et la pierre est considérée comme au sol. Un porteur qui a été supprimé est aussi
traité comme une pierre au sol ; le prochain ramassage remplace le composant obsolète.
Le hook `--carried-resume-test` vérifie
la conservation du porteur après restauration ; les tests de composition couvrent
aussi le round-trip SQLite et cette lecture legacy.
