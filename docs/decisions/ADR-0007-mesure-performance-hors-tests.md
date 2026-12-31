# ADR-0007 — Mesure de la performance hors de la suite de tests

**Statut :** Accepté
**Date :** 2026-12-23
**Contexte :** ARCH-007 — Stratégie de tests et critères de performance
**Décision associée :** la gate de livraison reste `dotnet test` en Release et Debug.

## Contexte

La feuille de route demande des critères de performance. Deux approches s'offrent : des assertions de durée dans les tests (`Assert < 16 ms`), ou un outil de mesure séparé. Les assertions de durée sont sensibles à la machine, à la charge de l'hôte et à l'état de chauffage : elles transforment un test vert en test rose selon l'ordinateur, et apprennent à contourner le problème (seuils larges) plutôt qu'à le mesurer.

## Décision

1. **La suite de tests ne contient aucune assertion de durée.** Elle gate le comportement uniquement : refus, bornes, égalités, sauvegarde/restauration. Elle doit rester verte à volonté sur n'importe quelle machine.
2. **La performance se mesure avec `benchmarks/Libert.Benchmarks`**, console sans dépendance externe qui imprime des médianes et n'échoue jamais.
3. **Les chiffres et les seuils vivent dans ARCH-007** : datés, avec la machine d'origine, remesurés quand le code mesuré change.

## Conséquences

- Une régression de performance ne fait pas échouer une livraison : elle se voit en relançant les benchmarks, et les seuils d'ARCH-007 (§3.3) disent quel écart mérite un chantier.
- La gate reste binaire et rapide : le coût des benchmarks (quelques secondes) reste hors du chemin des tests.
- Si un test devient lent, on cherche une cause (attente, contended lock, fuite) — on n'élargit pas un seuil, puisqu'il n'y en a pas.
- Les mesures de transition et de LOD sont datées dans ADR-0010 et résumées dans ARCH-007 §5.2, avec la même règle : instantané de machine, pas assertion de test.
