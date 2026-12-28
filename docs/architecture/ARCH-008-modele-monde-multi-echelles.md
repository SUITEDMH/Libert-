# ARCH-008 — Modèle du monde multi-échelles

**Version :** 0.1\
**Statut :** Validé pour réalisation\
**Date :** 2026-12-23\
**Dépendances :** ARCH-001, ARCH-004, ARCH-006, ARCH-007\
**Document parent :** ARCH-001 — Architecture générale\
**Décisions techniques applicables :** ADR-0002, ADR-0007, ADR-0008

> Spécification pour les zones multi-échelles et l'extension du document de
> contenu. La base et ADR-0008 sont validés. Les étapes d'implémentation restent
> soumises aux tests et aux gates ; ce document n'en est pas une preuve.

## 1. Objet

Définir comment la carte globale, les régions et les scènes locales peuvent
coexister sans dupliquer la vérité métier, sans changer les règles de
collision existantes et sans rendre les sauvegardes illisibles.

Le présent document est **validé pour réalisation**. ADR-0008 est accepté ;
ce document n'est pas une preuve que les étapes d'implémentation sont terminées.

## 2. Constat actuel

Les faits suivants sont déjà implémentés et testés :

- `WorldPosition` est un point en unités abstraites (`long X`, `long Y`) ;
- `ZoneBounds` définit des bornes rectangulaires, avec des bords inclus dans
  la zone et un chevauchement fondé sur les intérieurs ;
- `Zone` porte un nom, des bornes, un parent optionnel, un drapeau de
  collision et un terrain ;
- `Zones.Create` impose l'appartenance à un parent, refuse les bornes égales
  au parent et refuse les chevauchements hors chaîne d'ascendance ;
- `Zones.At` renvoie la zone la plus profonde contenant un point, avec un
  départage déterministe par ordre de création ;
- `ZoneIndex` optimise les lectures de hiérarchie pour le déplacement et
  l'errance ;
- les composants `Location`, `Zone` et leurs codecs participent aux captures
  de session.

Les éléments suivants n'existent pas encore :

- une représentation explicite d'une échelle de carte ou d'un système de
  coordonnées ;
- une région logique contenant plusieurs zones ;
- une distinction entre carte globale, région et scène locale ;
- des conversions centralisées entre unités monde, cellules et pixels/mètres ;
- une extension du document de contenu pour décrire ces concepts.

La hiérarchie `Zone.Parent` existante est une **hiérarchie d’inclusion spatiale**.
Elle ne doit pas être confondue avec une hiérarchie d'échelles sans règle de
conversion explicite.

## 3. Proposition de modèle

### 3.1 Principes

1. **Une seule vérité de position.** Une entité logique possède une position
   canonique ; une échelle ne crée pas une seconde position persistante.
2. **Les échelles sont des systèmes de coordonnées.** Une échelle ne doit pas
   être un simple zoom graphique ni une seconde simulation de la même zone.
3. **Les régions sont des conteneurs logiques avec leur propre état de
   simulation.** Elles peuvent regrouper plusieurs zones sans dupliquer leurs
   entités ou leurs positions.
4. **Les conversions sont explicites.** Elles sont centralisées dans `Libert.World`,
   testées séparément et appelées aux frontières entre les modèles.
5. **La compatibilité des sauvegardes est une contrainte.** Une capture
   legacy doit continuer à être lue selon une règle explicite, jamais par une
   valeur par défaut silencieuse.

### 3.2 Types conceptuels proposés

| Type | Responsabilité proposée | Ce qu'il ne doit pas faire |
|---|---|---|
| `ZoneScale` | Porter le facteur `WorldUnitsPerCell` de chaque zone et sa projection locale. | Ne pas créer une seconde géométrie ou un second état de position. |
| `WorldRegion` | Regrouper des zones et porter ses propres bornes et son état de simulation. | Ne pas recréer les zones ou simuler une seconde fois leurs entités. |
| `Zone` existant | Décrire un territoire, ses bornes canoniques, son parent, son collision, son terrain et son échelle. | Ne pas devenir une vue Godot ou une ressource visuelle. |
| Service de coordonnées | Convertir entre unités monde et unités locales avec une précision définie. | Ne pas lire ou écrire directement le store ou Godot. |

Les noms C# exacts et les champs de stockage seront fixés lors de
l'implémentation, sans remettre en cause les décisions de modèle ci-dessus.

### 3.3 Coordonnées et précision

Les décisions retenues sont :

- conserver `WorldPosition` et `ZoneBounds` en unités monde canoniques ;
- porter `WorldUnitsPerCell` directement sur chaque `Zone`, avec un facteur
  strictement positif et fini ;
- refuser une échelle nulle, négative ou non finie ;
- ne pas utiliser de nombre flottant binaire pour une coordonnée persistante ;
- accepter uniquement les conversions exactes : aucun arrondi implicite ;
- refuser une conversion dont le résultat monde n'est pas un entier
  représentable dans `WorldPosition`, avec un code d'erreur explicite ;
- lire une zone legacy sans échelle avec une échelle identité de `1` monde par
  cellule, selon la règle documentée dans ADR-0008.

La projection locale peut être fractionnaire, mais elle doit être convertible
sans perte ; sinon elle est refusée plutôt que arrondie.

### 3.4 Hiérarchie et requêtes

La proposition distingue deux relations :

- **inclusion spatiale** : une zone enfant est strictement contenue dans son parent,
  comme aujourd'hui ;
- **échelle** : une région ou une zone locale peut être projetée dans une
  échelle de référence par une conversion définie.

`Zones.At` doit conserver son comportement actuel dans une même échelle. Une
requête traversant plusieurs échelles doit demander explicitement la
projection voulue ; elle ne doit pas choisir silencieusement l'échelle la plus
précise.

## 4. Contenus et persistance

### 4.1 Contenus

Le format reste en version 1 avec des champs optionnels strictement validés,
selon le choix du porteur. L'extension doit couvrir :

- des définitions stables pour les échelles et les régions ;
- des références validées vers leurs parents et leurs zones ;
- des bornes et facteurs bornés, lisibles dans une culture invariante ;
- des refus explicites pour les identifiants dupliqués, références manquantes,
  valeurs invalides et dépendances cycliques.

Si une nouvelle catégorie ou un changement de sémantique lisible est
indispensable, le chantier s'arrête pour révision au lieu de prétendre rester
compatible avec la version 1. Aucune modification de
`godot/content/prehistoire.json` n'est faite dans ce document.

### 4.2 Sauvegardes

Les captures existantes ne portent pas d’échelle ni de région. La spécification
doit donc prévoir :

- une fixture legacy avant toute modification du codec ;
- une échelle identité de `1` pour les zones legacy sans échelle, explicitement
  documentée et testée ;
- l'écriture de l'échelle dans les nouvelles captures ;
- un refus plutôt qu'une migration silencieuse quand une information est
  ambiguë ;
- un aller-retour sans perte pour les nouvelles captures.

La restauration partielle par zones et le chargement dynamique restent des
chantiers ultérieurs : ils ne sont pas implicitement activés par ce modèle.

## 5. Invariants à protéger

| Invariant | Règle attendue |
|---|---|
| Unicité de la vérité | Une position logique ne possède qu'une représentation persistante canonique. |
| Échelles valides | Toute échelle est strictement positive et finie ; sa projection reste compatible avec les bornes canoniques. |
| Inclusion spatiale | Les règles de parent, de bornes égales et de chevauchement actuelles restent applicables. |
| Requêtes | `At` et `IsBlocked` ne changent pas de résultat dans une échelle existante. |
| Conversion | Les conversions sont déterministes, centralisées et testées aux bornes. |
| Sauvegarde | Une capture legacy reste lisible selon une règle documentée ; une capture ambiguë est refusée. |
| Simulateur | Une entité n'est pas simulée deux fois parce qu'elle est visible dans plusieurs projections. |
| Déterminisme | Aucun aléa non semé ou horloge murale dans les tests de conversion ou de restauration. |

## 6. Tests d'acceptation proposés

Ces scénarios décrivent les tests à écrire dans les étapes d'implémentation ;
ils ne sont pas encore tous implémentés.

| ID | Scénario | Résultat attendu |
|---|---|---|
| `SCALE-001` | Convertir une position avec une échelle identité. | La position et l'échelle restent identiques. |
| `SCALE-002` | Convertir monde → local → monde sur des valeurs représentables. | Aller-retour exact, sans dérive. |
| `SCALE-003` | Fournir une échelle nulle, négative ou non finie. | Refus explicite, sans coordonnée partielle écrite. |
| `SCALE-004` | Convertir une position fractionnaire non représentable en unités monde. | Refus explicite, sans arrondi ni écriture partielle. |
| `SCALE-005` | Créer une zone enfant dans une autre échelle. | Inclusion spatiale et conversion sont vérifiées ; sinon refus explicite. |
| `SCALE-006` | Interroger `At` dans une échelle existante. | Même zone que le comportement actuel, y compris les départages. |
| `SCALE-007` | Regrouper plusieurs zones dans une région. | Les zones restent uniques et une entité n'est pas doublée. |
| `SCALE-008` | Restaurer une capture legacy sans échelle ni région. | Échelle identité de `1`, selon la règle legacy documentée ; prochaine capture explicite. |
| `SCALE-009` | Sauvegarder puis restaurer plusieurs échelles. | Positions, zones, collisions et états identiques après reprise. |
| `SCALE-010` | Charger un document de contenu v1 et refuser une version inconnue. | Compatibilité legacy préservée ; version future refusée explicitement. |
| `SCALE-011` | Déclarer une région avec référence absente ou cycle. | Refus de contenu, sans fichier modifié. |
| `SCALE-012` | Déplacer un personnage à travers une frontière de projection. | Les collisions et les pas restent cohérents avec les règles existantes. |
| `SCALE-013` | Mesurer les conversions et `At` sur les populations cibles. | Mesures séparées et datées ; aucune assertion de durée dans les tests. |

## 7. Décisions retenues

Les choix du porteur et les recommandations déléguées sont consignés dans
ADR-0008 :

- l'échelle est portée par chaque `Zone` ;
- `WorldPosition` et `ZoneBounds` restent en unités monde canoniques ;
- le facteur est `WorldUnitsPerCell`, strictement positif et fini ;
- une région a ses propres bornes et son état de simulation, sans duplication
  des entités ;
- seules les conversions exactes sont acceptées, sans arrondi implicite ;
- les zones legacy sans échelle utilisent une échelle identité de `1` ;
- le format de contenu reste en version 1 avec des champs optionnels strictement
  validés.

ADR-0008 est **Accepté**. L'implémentation pure des coordonnées peut commencer ;
les extensions des codecs, des contenus et de l'hôte suivent les étapes suivantes.

## 8. Ordre proposé après validation

1. ADR-0008 est accepté et la présente spécification est validée pour réalisation.
2. Implémenter les types purs de coordonnées et leurs tests, sans Godot.
3. Étendre les composants et codecs avec des fixtures legacy et des tests
   d’aller-retour.
4. Étendre le catalogue de contenus et sa migration éventuelle.
5. Brancher le modèle sur l'hôte seulement après les tests du moteur.
6. Exécuter les gates Debug/Release, les benchmarks et la validation Windows.

## 9. Hors périmètre de cette spécification

- la restauration partielle par zones ;
- le chargement et le déchargement dynamique des zones ;
- les systèmes sociaux avancés et un deuxième univers ;
- le déplacement par clic-souris ;
- les ressources visuelles ou les scènes Godot nouvelles.

## 10. Progrès d’implémentation — 2026-12-23

- `ZoneScale`, `ScalePosition` et `WorldCoordinates` sont implémentés dans
  `Libert.World`, sans dépendance Godot. L’arithmétique rationnelle interne
  `ExactRational` évite les faux positifs liés à l’arrondi de `decimal`.
- Quatorze tests unitaires couvrent l’identité, les échelles grossières et fines,
  les positions fractionnaires exactes, les refus de conversion, les débordements
  et cinq scénarios adversaires.
- La solution complète est verte : **1 157 tests en Debug et en Release** ;
  les builds Godot et la campagne de hooks sont également verts.
- L’ajout de l’échelle au composant `Zone`, les codecs, `WorldRegion`, l’extension
  des contenus et le branchement sur l’hôte restent à implémenter.
