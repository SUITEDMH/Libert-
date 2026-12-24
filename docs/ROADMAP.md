# Feuille de route prévisionnelle

Cette feuille de route est un ordre de travail, pas une promesse de date ni une validation anticipée des fonctionnalités.

## Phase 0 — Cadrage et gouvernance

- [x] Vision générale consignée.
- [x] Référentiel de responsabilités validé.
- [x] Dépôt officiel confirmé.
- [x] Décisions techniques initiales P1 à P8 validées.
- [ ] Vérifier et configurer les protections GitHub.
- [x] Définir les conventions de versionnement documentaire : fait — docs/README § Règles documentaires : en-tête complet obligatoire (Version, Statut, Dépendances, Document parent), cycle de statut `Brouillon → Proposé → Validé`, règles de bump de version, validation tracée par fusion git, chiffres mesurés datés + convention des contenus de jeu (`version`/`date`, refus des versions inconnues, migrations explicites — application à l'entrée en production, ADR-0019).

## Phase 1 — Architecture détaillée

- [x] ARCH-001 : contexte, domaines, composants et dépendances (ADR-0002).
- [x] Architecture de la solution C# et des projets Godot : fait — solution C# à 7 projets (gate quotidienne Release + Debug) + projet `godot/` : Godot 4.8 .NET, hôte minimal qui démarre une session et la fait tourner, références directes aux bibliothèques du moteur (2026-12-23).
- [x] Contrats des services centraux, interfaces et événements (ARCH-003, ADR-0004).
- [x] Ordonnanceur de simulation et modèle temporel (ARCH-002 et ARCH-005, ADR-0003 et ADR-0005).
- [x] Modèle d'entité et de composants : fait — ARCH-006 Validé (v1.0, ADR-0006) et implémenté (SES-008 : socle `EntityStore` partagé, composants typés par module propriétaire, identifiants tirés de l'aléatoire de session SES-007 ; SES-010 : état capturé/restauré par les systèmes selon SES-006, contrats de codec par module, refus à l'écriture comme à la lecture).
- [x] Modèle d'identité, personnage, lignée et relations : premiers attributs de personnage codés et testés (SES-009, module `Libert.Characters` : identité + vitalité posées sur `EntityStore`), puis état des entités capturé et restauré avec la session (SES-010 : `EntityStoreSystem`, contrats de codec par module, refus à l'écriture comme à la lecture — réserve d'ADR-0006 levée), puis les relations entre personnages (SES-011 : liens dirigés `RelationLink` stockés par personnage, service `Relations`, codec `character.relations`), puis familles et lignées (SES-012 : familles = entités du store, parenté dirigée enfant→parents avec kinds biologique/adoption/tutelle, services `Lineage` et `Families`, codecs dédiés ; garde et succession reportées aux systèmes d'époque), puis modèle complet fait — SES-018 (2026-12-23) : traits de personnalité (`Personality` = ensemble d'ids de contenu en ordre d'insertion, service `Personalities`, codec `character.personality`) et historique sélectionné (`LifeHistory` = faits append-only datés `HistoryEntry(When, Kind)`, service `History` qui refuse tout fait antérieur à la naissance, codec `character.history`) ; les deux en opt-in comme les besoins, jamais créés par la factory ; apparence descriptive faite — SES-019 (2026-12-23) : `Appearance` = features clé→valeur (`AppearanceFeature(Feature, Value)`, ids de contenu en clé, remplacement par clé, valeurs trimées), service `Appearances` (`Set` remplace, `Remove` oublie), codec `character.appearance` qui refuse clés dupliquées et valeurs vides ; compétences faites — SES-020 (2026-12-23) : `SkillSet` = niveaux `SkillLevel(Skill, Level)` 0..100 par clé en id de contenu, service `Skills` (`Set` remplace par clé, `Remove` oublie), codec `character.skills` qui refuse niveaux hors bornes et clés dupliquées ; la liste de l'état logique ARCH-001 §9 est complète (courbes d'expérience et acquisition : systèmes d'activité, plus tard).
- [x] Stratégie de données, sauvegardes et migrations : fait — ARCH-004 portée v1.0 `Proposé` (2026-12-23) : chaîne capture→écriture→restauration (SES-006/010/012/018), refus de lecture/écriture, contrat du store SQLite, rétention par type, tests couverts listés, chantiers ouverts (arrêts bruts, champs ARCH-001 §12, capture hors lock).
- [x] Stratégie de tests et critères de performance : fait — SES-021 (2026-12-23) : ARCH-007 (niveaux de tests, règles de déterminisme, budgets — mise à jour hôte 4 ms, populations cibles ≤ 1 000 entités avec seuils d'alerte, dette O(n) mesurée) + ADR-0007 (aucune assertion de durée dans la suite : la mesure vit dans `benchmarks/Libert.Benchmarks`, médianes sans dépendance, chiffres de référence datés dans ARCH-007 §5).

## Phase 2 — Prototype technique vertical

- [x] Projet Godot 4.8 .NET minimal : fait — `godot/` : `project.godot`, `Libert.Host.csproj` (Godot.NET.Sdk 4.8.0), scène `main.tscn` hébergeant la boucle de session avec affichage tick/horloge/besoins ; validé headless le 2026-12-23 (session initialisée, premier tick exécuté).
- [x] Vérification .NET 10 et compilation reproductible : `global.json` et CI sous Windows et Linux.
- [x] Test renderer Compatibility / Mobile : fait - le 2026-12-24 sous Xvfb en rendu logiciel, les deux renderers de Godot 4.8 affichent la scène actuelle sans erreur : Compatibility (OpenGL 4.5, llvmpipe) et Mobile (Vulkan 1.4, lavapipe), carte, texte et PNJ errants identiques à l'écran ; configuration par défaut inchangée (`gl_compatibility`), arbitrage final sur GPU réel avec la scène 3D (ADR-0001 P3).
- [x] Prototype de chargement 2D vers une scène 3D : fait - le 2026-12-24, transition ARCH-001 §13 sous Xvfb (Entrée depuis le camp, Échap avec réconciliation de position), test Godot headless `--transition-test` vert, captures des vues 2D, 3D et retour 2D ; correctif du fond `Background` qui repeignait par-dessus la salle.
- [x] Prototype de sauvegarde locale SQLite, testé sous Windows et Linux.
- [ ] Prototype de tâches C# en arrière-plan.
- [x] Export Android expérimental : fait - le 2026-12-24, export CLI headless d'un APK signé debug (`com.suitedmh.libert`, arm64-v8a, minSdk 24, target/compileSdk 36, 44 Mo) avec la publication .NET arm64 complète (`Libert.Host.dll`, bibliothèques du moteur, runtime `libmonosgen-2.0.so`), preset d'export et solution Godot versionnés, ETC2/ASTC et icône ajoutés ; limites consignées en ADR-0001.

## Phase 3 — Socle jouable

- [x] Session, horloge, pause et sauvegarde : session, horloge, pause, demandes de sauvegarde, lien capture → SQLite, restauration d'une session avec l'état de ses systèmes (SES-006) et aléatoire contrôlé avec reprise exacte des tirages (SES-007 : flux `xoshiro256++` dérivés d'une graine de session, un par système, états figés dans la capture et restaurés en premier, refus `session.randomness_mismatch` en cas de présence divergente ; l'algo et sa version 1 sont refusés s'ils changent) ; le chargement côté jeu est fait (SES-015 : `SqliteSessionLoader` — la dernière sauvegarde d'une session est relue depuis SQLite et restaurée en une appelée dans un coordinateur neuf, la session restaurée repart directement en état Running depuis le 2026-12-24 (reprise automatique, ARCH-005 §9.2), refus `composition.no_snapshot` quand la session n'a jamais été sauvegardée) ; reste le hors-périmètre des versions de contenus, tant qu'aucun système de contenu n'existe.
- [x] Besoins et états physiologiques : fait — SES-013 (2026-12-23) : composant `Needs` (faim/énergie 0..100) porté par le nouveau projet `Libert.AI`, système `ai.needs` qui fait monter la faim et descendre l'énergie d'un cran par seconde simulée avec bornes, codec strict `ai.needs`, état capturé et restauré avec le store d'entités ; couplage besoins → santé fait (SES-016 : système `ai.health`, dépendant de `ai.needs` — un personnage affamé ou épuisé perd un point de santé par seconde simulée, un personnage sans stress en regagne un vers le maximum, valeur bornée 0..100, pas encore de mort) ; politique de pause critique faite (SES-017 : un système termine son résultat par `CompletedWithPauseRequest`, le coordinateur honore la demande à la fin du tick réussi — aucun tick suivant, temps restant conservé, ARCH-005 §6 — et `ai.health` l'utilise au moment exact où un personnage descend à 0, une seule fois, sans boucle de reprise).
- [x] Personnage jouable et personnalisation partagée 2D/3D : fait - le 2026-12-24, le joueur est créé par `CharacterFactory` (identité `habitant`, attributs vitaux prêts pour la santé), habillé dès la naissance avec un composant `Appearance` (clé `player.outfit`), et une même composante pilote les deux vues : carré 2D et cube de la salle 3D recolorés ensemble, touche `P` qui change la tenue en cours de partie (écriture moteur d'abord, les deux vues suivent), libellé `Joueur : habitant - tenue ...` dans le statut ; palette de valeurs hébergée côté hôte en attendant le système de contenus (phase 4), nom du joueur encore fixe. Validé le 2026-12-24 : hook `--appearance-test` (features avant/après cycles, entrée de salle, teinte 3D), 4 modes Godot headless verts, captures 2D et 3D montrant la tenue rouge puis la tenue vert partagée.
- [x] Géographie et zones du monde : fait — SES-014 (2026-12-23) : projet `Libert.World` — `WorldPosition` en unités abstraites, zones rectangulaires hiérarchisées (enfant strictement plus petit que son parent, bornes égales refusées `world.child_equals_parent` depuis le 2026-12-24, cycles impossibles par construction, chevauchements refusés sauf le long de la chaîne d'ascendance, bords partagés autorisés), requête `Zones.At` qui rend la zone la plus profonde (égalité → première créée), composant `Location`, codecs stricts ; conversions d'unités et carte jouable 2D/3D viennent avec les prototypes Godot.
- [x] Première carte et première zone de jeu : fait - carte 2D jouable dans l'hôte Godot : zones créées par `Libert.World` (plaine 0..100, camp imbriqué 10..40), habitant déplaçable (ZQSD/WASD/flèches) dont la position vit dans le composant `Location` du moteur, zone courante affichée via `Zones.At` ; validée en jeu le 2026-12-23.
- [ ] Première activité 3D.
- [x] Première simulation de PNJ mesurable : fait - SES-024 (2026-12-23) : composant `Walker` (cible, vitesse, distance en attente), système `ai.wander` qui marche vers une cible et en redessine une dans la zone courante à chaque arrivée, flux de session nommé pour le déterminisme, mesures dans ARCH-007 §5 (0,7 ms par tick à 1 000 PNJ, 17 % du budget de 4 ms) ; PNJ visibles sur la carte 2D de l'hôte (cinq carrés verts miroir du composant `Location`, hôte Godot validé headless le 2026-12-24).

## Phase 4 — Premier univers de référence

- [ ] Contenus et règles de la préhistoire.
- [ ] Lignée, famille et cycle de vie.
- [ ] Besoins, relations, métiers et économie de base.
- [ ] Événements et progression en session.

## Phase 5 — Extension et outillage

- [ ] Éditeur de contenu interne.
- [ ] Systèmes sociaux, politiques et économiques avancés.
- [ ] Univers et époques supplémentaires.
- [ ] Optimisations et adaptation aux plateformes : dont le chargement à la demande, principe du porteur (ne charger et ne simuler que ce qui est visible autour du joueur, cf. ARCH-007 §3.3).
