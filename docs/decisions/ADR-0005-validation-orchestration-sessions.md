# ADR-0005 — Validation de l'orchestration des sessions (ARCH-005)

**Statut :** Accepté  
**Date :** 2026-12-22  
**Décideur :** Porteur du projet, dans le cadre de la gouvernance collégiale  
**Document concerné :** ARCH-005 v1.0 — Orchestration des sessions

## Contexte

ARCH-001 à ARCH-004 définissent l'architecture générale, les contrats du Core et de la simulation, ainsi qu'un premier prototype de persistance SQLite. Il est nécessaire de préciser comment une partie est créée, exécutée, mise en pause, sauvegardée, arrêtée et restaurée, sans introduire de dépendance à Godot dans le moteur.

## Décision

Les recommandations d'ARCH-005 v1.0 sont validées comme base de réalisation.

Les décisions structurantes approuvées sont :

1. **Cycle de vie** : états explicites Created, Initializing, Running, Paused, Stopping, Stopped et Faulted. La pause conserve l'état en mémoire ; l'arrêt est terminal ; une session arrêtée ne redémarre pas.
2. **Horloge** : une horloge centrale par session, indépendante du temps civil et des calendriers propres aux univers. Le temps de simulation est monotone.
3. **Vitesses** : profils initiaux configurables Pause, 0,25×, 1×, 5×, 20× et 100×.
4. **Boucle** : pas fixe configurable, accumulateur et limitation du travail par mise à jour. Le retard accumulé n'est jamais supprimé silencieusement.
5. **Dégradation** : le facteur demandé et le débit réellement obtenu sont mesurés séparément. Une adaptation future des contributions doit être explicite et ne peut effacer une dette déjà accumulée.
6. **Sauvegarde** : capture cohérente uniquement entre deux ticks terminés ; modes manuel, automatique et avant arrêt. L'écriture peut être asynchrone après capture immuable.
7. **Défaillances** : une défaillance critique met la session en sécurité ; les défaillances secondaires sont isolées et tracées ; les systèmes essentiels suivent une politique déclarée par scénario.
8. **Restauration** : deux phases, préparation et activation. Aucun tick n'est autorisé avant vérification de la compatibilité et de la cohérence.
9. **Périmètre initial** : une seule session active par instance du moteur.
10. **Indépendance** : aucune dépendance Godot dans Core ou Simulation ; tous les ajouts sont accompagnés de tests.

## Réserves

La validation de l'architecture ne signifie pas que le code est implémenté, compilé ou testé.

Restent à déterminer par prototype et mesures :
- la durée numérique du pas fixe ;
- les budgets CPU, limites de ticks par mise à jour et seuils de retard ;
- la politique précise d'adaptation du débit ;
- les contrats complets de sérialisation et de restauration par système ;
- les politiques de migration métier et de compatibilité ;
- les stratégies de sauvegarde incrémentale, compression, chiffrement et synchronisation cloud.

La restauration exacte et la reproductibilité inter-version ne sont pas garanties tant que tous les systèmes concernés, les générateurs aléatoires et les versions de contenus n'ont pas de contrats compatibles et des tests démonstratifs.

## Conséquences

- ARCH-005 devient la référence pour concevoir l'orchestrateur de session.
- Les contrats seront réalisés progressivement dans `Libert.Simulation`, avec une abstraction vers la persistance.
- Le premier incrément portera sur le cycle de vie et le coordinateur ; l'horloge et la boucle fixe suivront.
- Les tests unitaires et d'intégration seront exécutés sans Godot.
- Toute modification contredisant ces décisions devra être documentée et validée selon la gouvernance du projet.
