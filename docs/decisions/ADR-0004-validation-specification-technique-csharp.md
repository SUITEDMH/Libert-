# ADR-0004 — Validation de la spécification technique C# ARCH-003

**Statut :** Accepté  
**Date :** 2026-12-22  
**Décideur :** Porteur du projet, dans le cadre de la gouvernance collégiale  
**Document concerné :** ARCH-003 v1.0 — Spécification technique C# du socle

## Contexte

ARCH-001 et ARCH-002 ont établi l'architecture générale de Libert- ainsi que les principes du Core et de la simulation. ARCH-003 traduit ces principes en contrats C# de départ, en règles de dépendance, en conventions de compilation et en stratégie de tests.

## Décision

Le porteur du projet valide ARCH-003 v1.0 dans sa forme proposée.

Sont notamment approuvés comme base de réalisation :
1. Bibliothèques `Libert.Core` et `Libert.Simulation`, ciblant .NET 10.
2. Dépendance unidirectionnelle de Simulation vers Core, sans référence Godot dans ces deux bibliothèques.
3. Contrats de départ pour les identifiants, les résultats explicites, le temps simulé et les événements typés immuables.
4. Exécution synchrone du tick logique au premier jalon ; initialisation et arrêt pouvant être asynchrones.
5. Ordonnanceur séquentiel, phases et priorités explicites, dépendances validées et cycle de vie contrôlé.
6. Dispatcher synchrone interne, avec ordre stable des abonnés et politique de réentrance à vérifier par prototype.
7. Générateurs aléatoires contrôlés et isolés par domaine ou système ; algorithme/version à figer avant toute promesse de reproductibilité inter-version.
8. Tests unitaires et d'intégration sans démarrage de Godot.

## Réserves et modalités

La validation du document n'affirme pas que le code existe, compile ou a été testé.

Les points indiqués dans ARCH-003 comme devant être confirmés par prototype restent ouverts à l'implémentation et aux tests, notamment l'ergonomie finale de `Result<T>`, les contrats de budget et de fréquence, l'équité de l'ordonnanceur, la réentrance du dispatcher et l'algorithme pseudo-aléatoire versionné.

Toute modification qui contredit une décision approuvée devra être documentée et soumise à validation selon la gouvernance du projet.

## Conséquences

- ARCH-003 devient la référence technique approuvée pour créer la solution et les premiers projets C#.
- La prochaine étape est la création de `Libert.sln`, des bibliothèques Core et Simulation et des projets de tests.
- La compilation et les tests devront fournir des preuves avant que le socle soit déclaré fonctionnel.
