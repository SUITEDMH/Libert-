# Contribuer au projet

## Branches

- `main` : versions stables et références validées.
- `feature/<nom>` : nouvelles fonctionnalités.
- `fix/<nom>` : corrections.
- `docs/<nom>` : documentation et gouvernance.

Les branches de travail partent de `main`, sauf décision explicite contraire.

## Changements

1. Lire les documents d'architecture et les ADR applicables.
2. Définir le périmètre et les critères d'acceptation de la tâche.
3. Travailler dans une branche dédiée.
4. Ajouter ou mettre à jour les tests et la documentation nécessaires.
5. Ouvrir une Pull Request vers `main`.
6. Obtenir la validation du responsable humain du système concerné.
7. Faire intervenir l'architecte logiciel principal pour les changements transversaux ou structurants.
8. Fusionner uniquement après les contrôles requis.

## Agents IA

Les agents IA peuvent coder, documenter, tester et produire des ressources dans le périmètre attribué. Ils ne s'auto-approuvent pas, ne se donnent pas une validation officielle et ne contournent pas les règles de revue.

## Qualité et sécurité

- Les changements doivent être petits, explicites et traçables.
- Ne pas introduire de dépendance sans justification.
- Ne pas modifier une API partagée sans analyser les impacts.
- Ne jamais committer de secrets, clés privées, jetons, mots de passe ou données personnelles.
- Exclure caches, artefacts de compilation et sauvegardes locales.
- Mesurer les performances plutôt que les supposer.

## Style rédactionnel

- Ne pas utiliser de tiret cadratin (`—`) dans les textes, les commentaires,
  les messages d'erreur, les messages de commit ou les interfaces du projet.
- Préférer le tiret normal (`-`) ou un connecteur logique explicite (virgule,
  deux-points, `puis`, `car`, `donc`, etc.) selon le sens de la phrase.
- Les contenus déjà rédigés avec un tiret cadratin seront convertis
  progressivement ; tout nouveau texte doit respecter cette règle.

## Messages de commit

Exemples : `feat: add lineage identity model`, `fix: prevent invalid save slot overwrite`, `docs: record simulation scheduling decision`, `test: cover inheritance rules`.
