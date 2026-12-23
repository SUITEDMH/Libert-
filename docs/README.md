# Documentation

## Références principales

| Document | Objet | Statut |
|---|---|---|
| [Vision](conception/VISION.md) | Vision produit, piliers et périmètre | Référence de cadrage |
| [ARCH-000](architecture/ARCH-000-cadrage.md) | Cadrage initial du moteur et des domaines | Base de travail |
| [ARCH-001](architecture/ARCH-001-architecture-generale.md) | Architecture générale détaillée | Validé |
| [ARCH-002](architecture/ARCH-002-core-et-simulation.md) | Spécification du Core et du système de simulation | Validé |
| [ARCH-003](architecture/ARCH-003-specification-technique-csharp.md) | Spécification technique C# du socle | Validé |
| [ARCH-004](architecture/ARCH-004-persistance-et-sauvegardes.md) | Persistance SQLite et instantanés de session | Brouillon / prototype |
| [ARCH-005](architecture/ARCH-005-orchestration-des-sessions.md) | Orchestration du cycle de vie, du temps, des ticks, des sauvegardes et de la restauration des sessions | Validé pour réalisation |
| [ARCH-006](architecture/ARCH-006-modele-entite-composants.md) | Modèle d'entité et de composants partagé par les modules de domaine | Validé pour réalisation |
| [ARCH-007](architecture/ARCH-007-strategie-tests-et-performance.md) | Stratégie de tests et critères de performance | Proposé |
| [ADR-0001](decisions/ADR-0001-decisions-techniques-initiales.md) | Décisions techniques P1 à P8 | Validé |
| [ADR-0002](decisions/ADR-0002-validation-architecture-generale.md) | Validation de l'architecture générale | Validé |
| [ADR-0003](decisions/ADR-0003-validation-core-simulation.md) | Validation de la spécification Core et Simulation | Validé |
| [ADR-0004](decisions/ADR-0004-validation-specification-technique-csharp.md) | Validation de la spécification technique C# | Validé |
| [ADR-0005](decisions/ADR-0005-validation-orchestration-sessions.md) | Validation des décisions d'orchestration des sessions | Accepté |
| [ADR-0006](decisions/ADR-0006-validation-modele-entite.md) | Validation du modèle d'entité et de composants | Accepté |
| [ADR-0007](decisions/ADR-0007-mesure-performance-hors-tests.md) | Mesure de la performance hors de la suite de tests | Accepté |
| [Responsabilités](gouvernance/RESPONSABILITES.md) | Gouvernance et rôles | Validé |
| [Feuille de route](ROADMAP.md) | Étapes de réalisation | Prévisionnel |

## Règles documentaires

- Les décisions durables sont enregistrées dans `docs/decisions/`.
- Les documents d'architecture décrivent composants, responsabilités, contrats et dépendances.
- Les statuts doivent être visibles : brouillon, proposé, validé, obsolète.
- Une décision remplacée reste dans l'historique et référence celle qui la remplace.
- Une fonctionnalité décrite n'est pas réputée développée ou testée sans preuves correspondantes.
