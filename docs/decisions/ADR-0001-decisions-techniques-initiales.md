# ADR-0001 — Décisions techniques initiales

**Statut :** Validé  
**Date :** 2026-12-22  
**Périmètre :** socle technique et workflow de développement

## Contexte

Le projet vise une simulation riche, extensible et multiplateforme, tout en devant rester exploitable sur une configuration PC modeste. Les décisions ci-dessous ont été explicitement validées par le porteur du projet.

## P1 — Profil matériel de référence

**Décision :** utiliser le PC de référence communiqué pour le projet comme profil bas officiel initial. La résolution de test de référence est 1280 × 720.

**Conséquences :** les choix de mémoire, rendu, chargement et simulation doivent être évalués sur ce profil. Les extensions de qualité ou de population ne sont activées que si les mesures le permettent.

## P2 — Fréquence d'affichage

**Décision :** viser 60 FPS dans les scènes courantes, avec un mode de repli adaptatif visant 30 FPS en cas de charge.

**Conséquences :** budget de 16,67 ms par image à 60 FPS et 33,33 ms à 30 FPS. Les scènes et systèmes doivent être profilés ; aucune promesse de fréquence sans test sur matériel réel.

## P3 — Renderer Godot

**Décision :** commencer les prototypes avec le renderer Compatibility. Comparer le renderer Mobile lorsque le GPU et le pilote le permettent.

**Conséquences :** le choix final sera documenté à partir de tests représentatifs. Ce choix ne remet pas en cause la direction artistique 3D de niveau A retenue.

## P4 — Versions Godot et .NET

**Décision :** utiliser Godot 4.8 .NET et cibler .NET 10 LTS. Installer le SDK .NET 10 x64 en parallèle du SDK .NET 11 déjà installé ; ne pas désinstaller .NET 11.

**Conséquences :** vérifier les versions effectives de l'éditeur .NET, du SDK et du runtime sur les postes de développement et dans la CI. Réaliser tôt un prototype d'export Android, car le support C# Android doit être considéré comme une zone de risque à valider expérimentalement.

## P5 — Formats de données

**Décision :** JSON versionné pour les contenus éditables ; SQLite pour les sauvegardes, l'état persistant et les index nécessaires ; blocs binaires compressés uniquement si des mesures démontrent leur utilité.

**Conséquences :** les schémas JSON doivent être validés, versionnés et migrables. La persistance doit prévoir transactions, intégrité, sauvegardes distinctes et migrations.

## P6 — Parallélisme

**Décision :** réserver le thread principal aux interactions Godot, scènes, interface et rendu. Utiliser des workers C# pour les calculs purs.

**Conséquences :** aucun worker ne modifie directement les nœuds ou scènes Godot. Les tâches sont bornées, priorisées, annulables et adaptées au nombre de cœurs disponibles.

## P7 — Git et intégration

**Décision :** utiliser le dépôt privé officiel `SUITEDMH/Libert-`, avec les branches `main`, `feature/*`, `fix/*` et `docs/*`. Les Pull Requests sont le mode normal d'intégration. Prévoir compilation, tests et analyse dans la CI. Git LFS sera utilisé pour les gros assets appropriés ; caches et artefacts de compilation seront exclus du dépôt.

**Conséquences :** `main` est destinée à l'intégration et aux versions stables ; les branches de travail en partent et y reviennent par Pull Request. Les protections GitHub doivent être configurées selon les permissions réellement disponibles et vérifiées avant de considérer le processus comme verrouillé.

## P8 — Sécurité GitHub

**Décision :** privilégier la connexion GitHub autorisée de ChatGPT pour les opérations sur le dépôt. Ne jamais transmettre de clé privée SSH, jeton ou secret dans une conversation.

**Conséquences :** si une clé SSH personnelle est créée, sa clé privée reste sur la machine de son propriétaire ; seule la clé publique peut être ajoutée à GitHub. L'accès du connecteur est limité aux dépôts et permissions explicitement accordés.

## Suivi et vérifications

- [ ] Confirmer la compilation d'un projet Godot 4.8 .NET avec .NET 10 sur le poste de référence.
- [x] Comparer Compatibility et Mobile avec une scène de test représentative : fait le 2026-12-24, en rendu logiciel (Xvfb, llvmpipe pour Compatibility en OpenGL 4.5, lavapipe pour Mobile en Vulkan 1.4) sur la scène du jeu actuel (carte 2D, texte, PNJ errants) : les deux renderers affichent la scène sans aucune erreur de rendu et avec le même résultat visible. Reste ouvert pour le choix final : GPU réel et scène 3D (conséquence de P3 inchangée).
- [x] Prototyper l'export Android C# et consigner les limites : fait le 2026-12-24 sous Linux, export CLI headless de l'APK debug (44 Mo, `com.suitedmh.libert`, arm64-v8a, minSdk 24, target/compileSdk 36, signé keystore debug, activité de lancement `com.godot.game.GodotAppLauncher`) avec la publication .NET arm64 complète (`Libert.Host.dll`, bibliothèques du moteur, `libmonosgen-2.0.so`, `GodotSharp.dll`) ; limites : aucun exécution sur appareil ou émulateur dans la sandbox (validation statique `aapt` et `apksigner` seulement), templates pré-construits sans Gradle (TFM `net10.0` exact exigé par les jar du template), ETC2/ASTC obligatoire, keystore debug uniquement (release à fournir), solution `.sln` classique versionnée (le SDK .NET 10 produit `.slnx` par défaut), un seul ABI arm64-v8a, icône provisoire, APK uniquement (pas d'AAB pour Google Play), chemins d'éditeur machine-specific hors dépôt, export d'environ 5 min (publication android-arm64), bruit d'arrêt Godot `shutdown_adb_on_exit` sans impact (exit 0).
- [ ] Mesurer CPU, RAM, VRAM, temps de chargement et FPS.
- [ ] Mettre en place les workflows CI et les protections de branches.
- [ ] Évaluer Git LFS et définir les règles de taille/format des assets.

## Historique

- 2026-12-22 : P1 à P8 validées par le porteur du projet.
- 2026-12-24 : comparaison Compatibility/Mobile exécutée en rendu logiciel sous Xvfb sur la scène 2D actuelle : rendu identique des deux côtés, zéro erreur de rendu, une seule erreur audio bénigne (aucune carte son dans la bac). La configuration par défaut reste `gl_compatibility` pour le bureau et le mobile ; le arbitrage final se fera sur GPU réel avec la scène 3D.
- 2026-12-22 : P7 modifiée par décision du porteur du projet. Elle prévoyait une branche `develop` pour l'intégration ; cette branche est supprimée, car aucune Pull Request n'y a jamais été fusionnée.
