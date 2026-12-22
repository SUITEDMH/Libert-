# Feuille de route prévisionnelle

Cette feuille de route est un ordre de travail, pas une promesse de date ni une validation anticipée des fonctionnalités.

## Phase 0 — Cadrage et gouvernance

- [x] Vision générale consignée.
- [x] Référentiel de responsabilités validé.
- [x] Dépôt officiel confirmé.
- [x] Décisions techniques initiales P1 à P8 validées.
- [ ] Vérifier et configurer les protections GitHub.
- [ ] Définir les conventions de versionnement documentaire.

## Phase 1 — Architecture détaillée

- [x] ARCH-001 : contexte, domaines, composants et dépendances (ADR-0002).
- [ ] Architecture de la solution C# et des projets Godot : solution C# faite, projets Godot à définir.
- [x] Contrats des services centraux, interfaces et événements (ARCH-003, ADR-0004).
- [x] Ordonnanceur de simulation et modèle temporel (ARCH-002 et ARCH-005, ADR-0003 et ADR-0005).
- [ ] Modèle d'identité, personnage, lignée et relations.
- [ ] Stratégie de données, sauvegardes et migrations : ARCH-004 à compléter et à valider.
- [ ] Stratégie de tests et critères de performance.

## Phase 2 — Prototype technique vertical

- [ ] Projet Godot 4.8 .NET minimal.
- [ ] Vérification .NET 10 et compilation reproductible : `global.json` et CI ajoutés, à confirmer par un premier passage réussi sur GitHub.
- [ ] Test renderer Compatibility / Mobile.
- [ ] Prototype de chargement 2D vers une scène 3D.
- [ ] Prototype de sauvegarde locale SQLite : codé et testé sous Linux, à confirmer sous Windows.
- [ ] Prototype de tâches C# en arrière-plan.
- [ ] Export Android expérimental.

## Phase 3 — Socle jouable

- [ ] Session, horloge, pause et sauvegarde : session, horloge et pause codées, sauvegarde à relier à la session (ARCH-005, étapes 4 et 5).
- [ ] Personnage jouable et personnalisation partagée 2D/3D.
- [ ] Première carte et première zone de jeu.
- [ ] Première activité 3D.
- [ ] Première simulation de PNJ mesurable.

## Phase 4 — Premier univers de référence

- [ ] Contenus et règles de la préhistoire.
- [ ] Lignée, famille et cycle de vie.
- [ ] Besoins, relations, métiers et économie de base.
- [ ] Événements et progression en session.

## Phase 5 — Extension et outillage

- [ ] Éditeur de contenu interne.
- [ ] Systèmes sociaux, politiques et économiques avancés.
- [ ] Univers et époques supplémentaires.
- [ ] Optimisations et adaptation aux plateformes.
