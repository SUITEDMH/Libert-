# ADR-0006 — Validation du modèle d'entité et de composants (ARCH-006)

**Statut :** Accepté  
**Date :** 2026-12-23  
**Décideur :** Porteur du projet, dans le cadre de la gouvernance collégiale  
**Document concerné :** ARCH-006 v1.0 — Modèle d'entité et de composants du monde

## Contexte

ARCH-001 définit les modules de domaine (World, Characters, Economy, Society) mais le socle d'entités qu'ils partageront n'était pas spécifié. La feuille de route place « Modèle d'entité et de composants en tête de la construction du modèle du monde. Les sauvegardes (SES-005 à SES-007) sont désormais fiables : il est temps de poser le modèle que les futurs systèmes de domaine feront vivre et sauvegarderont.

## Décision

Les recommandations d'ARCH-006 v1.0 sont validées comme base de réalisation.

Les décisions structurantes approuvées sont :

1. **Entités et définitions** : une entité porte un `EntityId` stable (GUID, jamais réutilisé) et référence une définition de contenu (`ContentId` + version), lien futur de la sauvegarde des versions de contenus.
2. **Composants par module propriétaire** : le store est générique et n'interprète jamais les données ; chaque module crée, modifie et lit ses propres types de composants ; `Get` est strict (composant absent = échec explicite).
3. **Emplacement** : le socle vit dans `Libert.Core` (`Libert.Core.Entities`), sans dépendance vers Simulation, Persistence ni Godot ; extraction d'un projet dédié si une frontière l'exige.
4. **Déterminisme** : la fabrique d'identifiants est injectée ; en simulation, les identifiants proviennent du flux `entities` du registre d'aléatoire SES-007, ce qui rend la suite d'identifiants sauvegardable et reproductible.
5. **Sauvegarde** : l'état des entités vit chez le système de simulation propriétaire et suit la capture/restauration SES-006 ; la sérialisation des composants suivra un contrat par module, strict et versionné.

## Réserves

La validation de l'architecture ne signifie pas que tous les domaines sont implémentés. Restent à produire :

- l'implémentation du premier incrément (store, invariants, tests) ;
- le système propriétaire du store en session et son contrat de capture ;
- le modèle d'identité, de personnage, de lignée et de relations ;
- les contrats de sérialisation des composants par module ;
- la capture des identifiants et versions de contenus, au moment où le catalogue de contenus existera.
