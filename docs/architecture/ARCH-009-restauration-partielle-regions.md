# ARCH-009 — Restauration partielle d’une région

**Version :** 0.1  
**Statut :** Socle, preuve hôte, création neuve, lecture JSON selective, streaming dynamique opt-in (`--dynamic-world`) et projection en lecture seule des ResourceNode implémentés ; activation par défaut écartée, calibration des seuils en cours<br>
**Dépendances :** ARCH-004, ARCH-006, ARCH-008

## 1. Décision de périmètre

La restauration complète d’une session continue d’exiger un store vide. Le nouveau
chemin répond à un besoin distinct : restaurer **une `WorldRegion` dans une session
existante**, sans recopier les zones et sans toucher aux entités sans rapport.

L’unité de sélection est la région, pas une zone isolée. La fermeture des dépendances
est calculée avant toute mutation. Le socle décrit ici est réutilisé par
`DynamicRegionStreamer`, qui charge et décharge les régions selon le focus dans le
mode Godot `--dynamic-world`. L’activation par défaut est écartée ; les systèmes
utilisent le store actif filtré par cette projection. L’API de projection en lecture
seule des ResourceNode est décrite dans ARCH-010, sans décider du chargement
asynchrone des scènes Godot. Le LOD de présentation est décrit dans ADR-0010, distinct
de ADR-0008, et ne modifie ni cette projection ni l'archive.

## 2. API

```csharp
// Lecture typée complète, sans mutation du store.
Result<CapturedEntityStoreState> EntityStoreSystem.ReadCapturedState(string? state);

// Lecture des entités demandées, avec tous leurs composants décodés.
Result<CapturedEntityStoreState> EntityStoreSystem.ReadCapturedState(
    string? state, IReadOnlyCollection<EntityId> entityIds);

// Application d'un sous-ensemble déjà décodé.
Result EntityStoreSystem.RestoreSelected(
    CapturedEntityStoreState state,
    IReadOnlyCollection<EntityId> entityIds);

// Encodage d'un fragment sélectionné, sans modifier le store.
Result<string> EntityStoreSystem.EncodeSelectedState(
    CapturedEntityStoreState capture,
    IReadOnlyCollection<EntityId> entityIds);

// JSON de la projection active pour le focus courant.
Result<string> DynamicRegionStreamer.CaptureActiveState();

// JSON de la fermeture d'une région depuis l'archive complète, sans dépendre du focus.
Result<string> DynamicRegionStreamer.CaptureRegionState(EntityId regionId);

// Restauration d'une région depuis la capture JSON existante.
Result WorldRegionRestore.RestoreRegion(
    EntityStoreSystem targetSystem,
    string capturedState,
    EntityId regionId);
```

Une surcharge accepte également un `CapturedEntityStoreState` déjà décodé. Les types
`CapturedEntityStoreState`, `CapturedEntityState` et `CapturedComponentState` sont dans
`Libert.Simulation.Entities`. Ils ne changent pas le payload SQLite ni les noms JSON des
composants : une capture existante peut être utilisée directement.

La surcharge `ReadCapturedState(state, entityIds)` est un chemin opt-in. Elle valide
l’enveloppe, les métadonnées, les doublons et **toutes les clés de composants**, y compris
hors sélection. Elle n’appelle en revanche les codecs que pour les entités demandées et
retourne ces entités avec tous leurs composants. Un identifiant vide ou absent de la capture
est refusé ; une sélection vide produit une capture vide après validation structurelle. Les
valeurs de composants hors sélection
ne sont pas validées sémantiquement par leur codec dans ce chemin ; la lecture complète
`ReadCapturedState(state)` conserve son comportement strict et les refuse. Cette distinction
explicite évite de confondre la vue partielle avec la lecture complète.

`WorldRegionRestore.RestoreRegion(targetSystem, capturedState, regionId)` utilise des
passes itératives sur le même JSON : une vue légère ne décode que les composants nécessaires
au calcul de la fermeture, puis chaque entité qui entre dans la fermeture est décodée
complètement et la fermeture est recalculée jusqu'au point fixe. Seules les entités sources
finalement retenues, y compris celles déjà présentes dans le store cible pour vérifier leur
identité, sont transmises à `RestoreSelected`. Les dépendances présentes seulement dans le
store cible restent réutilisées. Le filtre de la vue légère est réservé au planificateur de
composition ; il ne permet pas de restaurer un état partiel.

`EncodeSelectedState` valide la sélection et conserve l’ordre de capture. `CaptureActiveState` applique le planificateur du streamer au focus courant et produit ce fragment sans appeler `Update`. `CaptureRegionState(regionId)` produit de la même manière la fermeture d’une région depuis l’archive complète, même si cette région est actuellement déchargée ; il ne modifie pas la projection active, la synchronisation de l’archive suivant les règles des autres captures. Ces fragments ne sont pas des sauvegardes de session complètes : `CaptureState` continue de capturer l’archive complète, y compris les entités gelées. La validation refuse les identifiants vides, les doublons, les métadonnées impossibles et les composants invalides ; les erreurs de codec sont retournées dans un `Result` (`entity.capture_state_failed`).

Les exceptions levées par `codec.Read` pendant `ReadCapturedState` ou `RestoreState`
sont converties en `entity.restore_invalid_state`, avec l’exception conservée dans
l’erreur. La lecture ne touche pas au store et une restauration refusée ne laisse
aucune entité partielle derrière elle. La même garantie vaut pour une exception
levée par `codec.Write` lors de la comparaison d’une entité déjà présente dans
`RestoreSelected` : elle retourne `entity.restore_invalid_state`, conserve le détail
de l’exception et ne modifie aucune entité.

## 3. Fermeture des dépendances

La région demandée doit être présente dans la capture et porter `WorldRegion`. La
fermeture suit ensuite :

- `WorldRegion.Parent` et `WorldRegion.Zones` ;
- `Zone.Parent` ;
- `CarriedBy.Carrier` ;
- les parents de `Parentage`, les cibles de `SocialRelations` et la famille de
  `FamilyMembership` ;
- l’héritier de `FamilySuccession`, les autres familles de `FamilyAlliances`
  et les autres familles de `FamilyConflicts`.

Les alliances et conflits sont symétriques mais stockés dans un seul sens : la
fermeture suit aussi leurs liens entrants, afin qu’une famille distante portant
le fait ne soit pas perdue lors d’une restauration ou d’une projection.

Une référence absente de la capture **et** du store cible est refusée avec
`world.restore_missing_reference`. Une référence présente seulement dans le store cible
est une dépendance existante : elle est réutilisée, pas recréée.

Les entités de la capture portant `Location` sont également sélectionnées si leur position
est dans les bornes de **la région demandée**. Cette règle ne remonte pas dans les bornes
des zones ou régions parentes : restaurer une région enfant ne charge donc pas tout le
territoire parent. Les références explicites peuvent néanmoins amener une entité située
hors de ces bornes, par exemple le porteur d’un objet de la région.

La lecture complète d’une capture JSON existante reste stricte. La lecture sélective par
identifiants et la restauration régionale depuis du JSON évitent le décodage des valeurs
hors sélection, mais conservent la validation structurelle et le refus des clés inconnues
partout. `CaptureActiveState` et `CaptureRegionState` continuent d’utiliser l’archive
décodée du streamer : ce chantier ne change pas leur format ni leur synchronisation. La
restauration JSON d’une région utilise les passes complètes jusqu’au point fixe de la fermeture,
afin que `RestoreSelected` ne reçoive jamais un composant omis.

## 4. Fusion avec une session existante

Les entités sans rapport dans le store cible ne sont ni modifiées ni supprimées.

Pour chaque entité sélectionnée déjà présente, les métadonnées (`DefinitionId` et
`DefinitionVersion`) et **tous** ses composants doivent être identiques à la capture.
Sinon la restauration refuse avec `entity.restore_duplicate_id`. Il n’y a pas d’écrasement
silencieux et pas de fusion partielle d’un composant. Une entité identique est simplement
réutilisée.

Les nouvelles entités sont insérées dans l’ordre de la capture. Les codecs doivent être
enregistrés dans le système cible avec le même type et la même clé. Les références et la
géométrie sont validées avant l’application.

## 5. Géométrie et atomicité

La validation couvre les bornes, les échelles, les chaînes de parents, les cycles,
l’inclusion des zones dans leur région, l’unicité des appartenances et les chevauchements
avec les zones déjà présentes. Une région ne peut pas adopter une zone déjà portée par une
autre région du store cible.

Deux protections complètent la validation :

1. aucun store n’est muté pendant la lecture, la fermeture ou les contrôles ;
2. si une insertion échoue après plusieurs créations, `RestoreSelected` supprime dans
   l’ordre inverse toutes les entités créées par cet appel. Les entités préexistantes n’ont
   jamais été modifiées.

La restauration complète `RestoreState` garde son exigence de store vide. Les captures
legacy restent lues par les mêmes codecs ; aucune migration du format SQLite n’est nécessaire.

## 6. Branchement hôte

`godot/Main.RegionRestore.cs` appelle l’API depuis le hook existant `--resume-test`.
Après la reprise complète, le hook capture le monde réel du conteneur Godot, restaure
une région dans un store hôte isolé contenant une entité sans rapport, puis vérifie les
identifiants des zones, l’état de simulation et la conservation de cette entité.

Le hook reste une **preuve de composition**. En plus, `BuildWorldZones` appelle
`WorldContentRegionLoader.MaterializeFresh` uniquement pour créer un monde neuf à partir
du bloc `world`. Ce loader matérialise une capture source temporaire, restaure chaque
région sur une copie de préparation, puis fusionne les entités manquantes dans le store
réel avec un seul `RestoreSelected`. Si le store contient déjà des entités de monde ou
des définitions, l’ancien factory conserve ses contrôles de réutilisation et de conflit.
Les copies internes du loader utilisent `CaptureDecodedState` puis `EncodeSelectedState` :
un composant du store cible sans codec retourne `entity.capture_unknown_component`,
au lieu de laisser une exception de `CaptureState` s’échapper, et la cible reste intacte.
La reprise SQLite complète ne passe pas par ce chemin.

La reprise complète reste inchangée et aucune écriture n’est faite dans la base du
joueur pendant les hooks. Avec `--dynamic-world`, `--resume-test` vérifie aussi que
la projection restaurée conserve les entités et l'archive. Sans région dans une
capture legacy, la preuve de projection est explicitement non applicable.

## 7. Preuves et limites

Les tests `WorldRegionRestoreTests` couvrent la restauration dans un store peuplé, la
réutilisation d’une zone et d’une région identiques, la conservation des entités sans
rapport, la région parente, le porteur situé ailleurs, le refus de conflit, la référence
absente et la géométrie invalide. Les chemins JSON ajoutés couvrent aussi la réutilisation
d’une dépendance cible, le refus d’une clé inconnue dans ou hors de la fermeture, et le
saut du décodage d’une valeur invalide hors fermeture. `EntityStoreSystemTests` couvre
aussi le rollback après une insertion partielle. `WorldContentRegionLoaderTests` couvre la
création de plusieurs régions dans un store qui contient déjà une entité localisée sans
rapport, et le refus sans mutation du store réel. Sous Godot, `--resume-test` et
`--carried-resume-test` prouvent le branchement hôte ; la campagne Linux est verte avec
**10/10 hooks**, dont la longue course et l'activité. La mesure historique de la
passe budgets/LOD compte **1 456 tests verts en Release et en Debug** ; le lot de
projection des ResourceNode du 2026-12-30 porte les totaux courants à **1 460/1 460**
(voir ARCH-010). Le mode `--dynamic-world`
est également couvert par la reprise Godot et par les tests `DynamicRegionStreamerTests`.
`EntityCaptureSelectionAdversarialTests` attaque les captures décodées malformées, les
échecs de codec et la frontière de lecture selective. `DynamicRegionSystemFilteringTests`
vérifie Needs/Health et leurs lectures secondaires, Aging, Incident, Weather, Wander,
Regrowth, le fail-open et la succession ; `WorldRegionRestoreTests` couvre aussi la
conservation d’un hériter, d’un allié et d’un rival hors sélection lors d’une restauration
régionale JSON, y compris lorsque le lien symétrique est stocké sur la famille distante. Les builds Godot Debug/Release sont à **0 avertissement/0 erreur**, et les
reprises dynamique et objet porté chacune tenue en **2 vérifications**.

**Activation manuelle :** passer `--dynamic-world` aux arguments utilisateur de Godot,
par exemple `godot --headless --path godot -- --resume-test --dynamic-world --no-saves`.
Sans cet argument, le streaming dynamique reste désactivé.

**Incrément livré — capture de région depuis l’archive** : `CaptureRegionState` produit un fragment restaurable pour une région, y compris lorsqu’elle est déchargée, sans modifier la projection. Les tests couvrent la région distante, la restauration sélective et le refus d’une région absente sans mutation.

**Incrément livré — lecture JSON selective** : `ReadCapturedState(state, entityIds)` ne décode que les entités demandées, avec tous leurs composants, tout en validant la structure et les clés de toute la capture. La restauration régionale JSON calcule d’abord la fermeture avec une passe interne légère, puis décode et restaure atomiquement uniquement les entités sources retenues. Les tests adversariaux couvrent les codecs hors sélection, les valeurs invalides hors sélection, les clés inconnues, les sélections absentes et l’absence de mutation après refus. La lecture complète reste compatible. Un benchmark indicatif est disponible dans `CaptureBenchmarks`; il ne valide pas un budget de transition.

**Incrément livré — systèmes sur la projection active** : le store actif filtré par `DynamicRegionPlanner` reste l’unique source de sélection ; aucun système entier n’est désactivé selon une zone et aucun prédicat spatial redondant n’est introduit. La fermeture de restauration et de projection inclut désormais `FamilySuccession.Heir`, `InheritancePlan.Beneficiaries`, `FamilyAlliances` et `FamilyConflicts`, ce qui évite de décharger une dépendance encore lue par une entité active.

**Incrément livré — budgets de transition et LOD de présentation** : le streamer
accepte des budgets optionnels atomiques avec report avant mutation, compteurs de
travail reporté et signalement d'un focus qui remplace une demande. La carte
utilise des carrés/points et la salle des cubes/plans selon une règle pure de
présentation, sans mutation du store ou de l'archive. Les benchmarks .NET et le
hook Godot `--view-benchmark` mesurent ces chemins hors des tests. Les seuils hard
ne sont pas activés par défaut : leur calibration sur la machine cible reste à
faire selon ADR-0010. Mesure historique de cet incrément : **1 456/1 456 tests en Debug
et Release**, builds Godot **0 avertissement/0 erreur**, campagne **10/10 hooks**
et reprise dynamique **2 vérifications**.

**Incrément livré — projection des états des ResourceNode** : `GetResourceNodeProjectionState(s)`
établit une lecture typée `Missing`, `Active`, `Archived`, `PendingLoad` et
`PendingUnload`, sans composant ou codec persisté. Les tests couvrent la transition
asynchrone bloquée, les préparations obsolètes, la récolte à zéro, la repousse
active, l’archive figée et le focus explicite. Validation courante du lot du
2026-12-30 : **1 460/1 460 tests en Debug et Release**, builds Godot **0/0**,
campagne **10/10**, reprise dynamique **2 vérifications** ; détails dans ARCH-010.

**Politique des zones éloignées — arbitrée le 2026-12-30 :** le gel dans
l'archive est conservé. Les entités lointaines ne sont pas simulées tant qu'elles
sont déchargées ; les systèmes globaux restent actifs et le fail-open sans focus
lisible est inchangé. Aucun rattrapage ou simulation différée n'est ajouté sans
nouvelle validation.

**Incrément livré localement — phase 0, 2026-12-30 :** la lecture refuse une
`definitionVersion` hors de la plage `Int32` avant la conversion, notamment les
valeurs trop négatives qui pourraient sinon devenir zéro. La fermeture JSON décode
progressivement les entités retenues : un testament invalide hors fermeture ne
bloque plus la restauration, tandis qu'un testament invalide dans la fermeture
est refusé sans mutation. Les tests adversariaux sont passés du rouge au vert.
La validation géométrique d'une région distante est arbitrée à son activation :
l'archive reste conservée, le refus `world.region_zone_outside` ne change ni la
projection active ni l'archive après synchronisation de l'écriture de focus, et
un retour vers une région valide permet de reprendre. Preuves locales : **1 731/1 731**
tests sur les 11 assemblies en Debug et en Release, builds Godot **0 avertissement/0
erreur**, campagne **16/16**, reprises **2/2**, multi-mondes **24/24** et soak **8/8**.
La validation Windows humaine reste ouverte.

Reste à implémenter ou à arbitrer :

- calibration des seuils de transition/LOD sur la machine cible ;
- validation Windows humaine du rendu, des transitions et des sauvegardes.
