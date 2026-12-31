# ARCH-008 — Modèle du monde multi-échelles

**Version :** 0.1\
**Statut :** Validé pour réalisation\
**Date :** 2026-12-23\
**Dépendances :** ARCH-001, ARCH-004, ARCH-006, ARCH-007\
**Document parent :** ARCH-001 — Architecture générale\
**Décisions techniques applicables :** ADR-0002, ADR-0007, ADR-0008

> Spécification pour les zones multi-échelles et l'extension du document de
> contenu. La base et ADR-0008 sont validés. Le périmètre d'implémentation est
> décrit au §10 ; les gates Windows et la CI distante restent distincts.

## 1. Objet

Définir comment la carte globale, les régions et les scènes locales peuvent
coexister sans dupliquer la vérité métier, sans changer les règles de
collision existantes et sans rendre les sauvegardes illisibles.

Le présent document est **validé pour réalisation**. ADR-0008 est accepté ;
les preuves d'implémentation sont les tests et les gates consignés au §10.

## 2. État implémenté

Les faits suivants sont implémentés et testés :

- `WorldPosition` est un point en unités abstraites (`long X`, `long Y`) ;
- `ZoneBounds` définit des bornes rectangulaires, avec des bords inclus dans
  la zone et un chevauchement fondé sur les intérieurs ;
- `Zone` porte un nom, des bornes, un parent optionnel, un drapeau de
  collision, un terrain et une échelle de projection ;
- `Zones.Create` impose l'appartenance à un parent, refuse les bornes égales
  au parent et refuse les chevauchements hors chaîne d'ascendance ;
- `Zones.At` renvoie la zone la plus profonde contenant un point, avec un
  départage déterministe par ordre de création ;
- `ZoneIndex` optimise les lectures de hiérarchie pour le déplacement et
  l'errance ;
- `WorldCoordinates` convertit exactement les positions locales et mondiales,
  sans arrondi implicite ;
- `WorldRegion` référence des zones existantes sans les copier et porte ses
  bornes, son parent et son état de simulation ;
- les codecs `world.zone` et `world.region` participent aux captures ; une
  zone legacy sans échelle lit une échelle identité ;
- le bloc optionnel `world` du catalogue décrit les scales, zones et régions,
  et `WorldContentFactory` matérialise ou réutilise leurs entités ;
- l'hôte crée ce monde pour une nouvelle partie et adopte les entités restaurées
  sans les recréer.

La hiérarchie `Zone.Parent` existante est une **hiérarchie d’inclusion spatiale**.
Elle ne doit pas être confondue avec une hiérarchie d'échelles sans règle de
conversion explicite.

## 3. Modèle retenu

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

### 3.2 Types conceptuels implémentés

| Type | Responsabilité proposée | Ce qu'il ne doit pas faire |
|---|---|---|
| `ZoneScale` | Porter le facteur `WorldUnitsPerCell` de chaque zone et sa projection locale. | Ne pas créer une seconde géométrie ou un second état de position. |
| `WorldRegion` | Regrouper des zones et porter ses propres bornes et son état de simulation. | Ne pas recréer les zones ou simuler une seconde fois leurs entités. |
| `Zone` existant | Décrire un territoire, ses bornes canoniques, son parent, son collision, son terrain et son échelle. | Ne pas devenir une vue Godot ou une ressource visuelle. |
| Service de coordonnées | Convertir entre unités monde et unités locales avec une précision définie. | Ne pas lire ou écrire directement le store ou Godot. |

Les noms C# et les champs de stockage sont désormais fixés par cette
implémentation, sans remettre en cause les décisions de modèle ci-dessus.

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

Le format reste en version 1 avec un bloc `world` optionnel. Les documents
anciens, qui n'ont pas ce bloc, restent lisibles. Le lecteur conserve les noms
JSON `world_units_per_cell`, `blocks_movement`, `initial_simulation`, etc., et
applique des valeurs legacy optionnelles explicites :

- `scales`, `zones`, `regions` et `resources` peuvent être absents du bloc ;
- une zone sans `scale`, `parent`, `blocks_movement` ou `terrain` utilise
  respectivement l'identité, l'absence de parent, `false` et `plain` ;
- une région sans `initial_simulation` utilise l'état initial ;
- `resources` est une liste optionnelle de gisements : chaque entrée porte un
  `id`, un item (`item`), une région (`region`), une position canonique
  (`position.x`/`position.y`), une `quantity` et une `capacity` optionnelle
  (par défaut la quantité initiale). L'item doit être une entrée `item` du
  catalogue, la position doit appartenir à la région déclarée, et les
  quantités doivent rester positives et bornées ; la capacité ne peut pas être
  inférieure à la quantité initiale ;
- toute valeur présente mais invalide, tout champ inconnu, tout doublon,
  toute référence absente, tout cycle et toute incohérence géométrique sont
  refusés.

Les définitions stables portent leurs identifiants et leur version dans les
entités et dans `contentVersions`. Le document livré
`godot/content/prehistoire.json` utilise ce bloc avec trois scales, huit zones,
deux régions, trois gisements de fruits et un gisement de silex ; le camp
utilise l'échelle `0,5` unités monde par case et la forêt est une zone `forest`
rattachée à une région enfant. Le second document `godot/content/neolithique.json` est autonome :
il déclare l'ère `neolithique.era.base`, ses propres items et deux gisements de
silex. Le chargeur de l'hôte sélectionne l'un de ces documents avec `--era` ;
aucun document ne mélange les identifiants d'une autre ère.

Si une nouvelle catégorie ou un changement de sémantique lisible est
indispensable, le chantier s'arrête pour révision au lieu de prétendre rester
compatible avec la version 1.

### 4.2 Sauvegardes

Les captures legacy ne portent pas d’échelle ni de région. Les règles de
compatibilité sont donc :

- une fixture legacy reste lisible avant et après l'extension des codecs ;
- une échelle identité de `1` est lue pour une zone legacy sans échelle ;
- les nouvelles captures écrivent `worldUnitsPerCell` dans `world.zone` et un
  composant `world.region` pour les régions ;
- une valeur présente mais invalide est refusée plutôt que migrée silencieusement ;
- une ancienne liste `contentVersions` strictement incluse dans le catalogue courant
  est une extension additive : elle est complétée à la reprise, tandis qu'une version
  modifiée ou un identifiant inconnu est refusé ;
- un aller-retour sans perte est testé pour les nouvelles captures, et la
  restauration d'une région réutilise les identifiants des zones sans les
  recréer.

La restauration partielle d’une région est décrite et implémentée dans ARCH-009.
`DynamicRegionStreamer` charge et décharge aussi les régions selon la position du
joueur en mode `--dynamic-world` ; ce mode est opt-in et son activation par défaut
est explicitement écartée : il faut passer `--dynamic-world` manuellement.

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

Les scénarios de conversion, de région, de contenu et de restauration sont
couverts par les tests d'implémentation. Les autres scénarios restent des
critères de validation à exécuter, sans assertion de durée dans les tests.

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

ADR-0008 est **Accepté**. Les coordonnées, les régions, les codecs, le bloc de
contenu et le branchement de l'hôte sont implémentés pour le périmètre de ce
chantier ; les gates et la validation Windows restent distincts.

## 8. Ordre proposé après validation

1. ADR-0008 est accepté et la présente spécification est validée pour réalisation.
2. Implémenter les types purs de coordonnées et leurs tests, sans Godot.
3. Étendre les composants et codecs avec des fixtures legacy et des tests
   d’aller-retour.
4. Étendre le catalogue de contenus et sa migration éventuelle.
5. Brancher le modèle sur l'hôte seulement après les tests du moteur.
6. Exécuter les gates Debug/Release, les benchmarks et la validation Windows.

## 9. Hors périmètre de cette spécification

- la restauration partielle par zone isolée (l’unité validée est la région) ;
- la capture JSON déjà découpée par région, l’activation par défaut du streaming et les budgets LOD/culling ;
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
- `Zone` porte une échelle facultative à la création, avec identité `1` par
  défaut. `world.zone` écrit `worldUnitsPerCell`, accepte l’absence du champ
  dans une capture legacy et refuse toute valeur présente invalide.
- `WorldRegion`, `Regions` et `WorldRegionCodec` référencent les zones existantes,
  conservent leurs bornes et leur état de simulation, et restaurent les entités
  sans les recréer.
- Le bloc `world` optionnel est lu avec des valeurs legacy explicites et des
  refus stricts pour les doublons, champs inconnus, références absentes, cycles
  et incohérences géométriques. Le document livré contient trois scales, huit
  zones et deux régions.
- `WorldContentFactory` réutilise les entités déjà marquées avec le même
  identifiant et la même version, propage ces métadonnées dans les entités et
  `contentVersions`, et annule toute création partielle sans supprimer les
  entités réutilisées.
- L’hôte matérialise le monde pour une nouvelle partie et adopte les entités
  restaurées. Pour un monde neuf avec régions, `WorldContentRegionLoader` passe par
  la restauration partielle et une fusion atomique ; la reprise complète reste sur
  son chemin SQLite existant. Le hook de reprise compare les régions, les scales,
  les positions monde et `contentVersions`.
- La solution complète est verte : **1 460 tests en Debug et en Release** sur la
  revue du 2026-12-30 après le lot de projection des ResourceNode ; les builds
  Godot sont à 0 avertissement/0 erreur et la campagne compte **10 hooks verts**.
  La validation Windows et la CI distante
  restent à faire ; les workflows GitHub sont suspendus sur demande.
