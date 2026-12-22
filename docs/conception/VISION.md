# Vision du projet Libert-

**Statut :** référence de cadrage.

## Vision

Créer un jeu de simulation multi-univers et multi-époques dans lequel le joueur incarne une lignée plutôt qu'un héros unique. Le monde présente une histoire cohérente pendant les périodes jouées, avec des personnages autonomes, des sociétés évolutives, des activités et des conséquences durables.

Le premier univers de référence est la préhistoire. Le socle technique doit permettre d'ajouter d'autres époques et univers sans reconstruire le moteur.

## Piliers

1. **Lignée et héritage :** continuité familiale, descendance, transmission, succession et possibilité de poursuivre avec un parent éloigné ou un héritier désigné.
2. **Simulation vivante :** besoins, personnalités, relations, mémoire, métiers, économie, démographie et événements.
3. **Liberté d'action :** le joueur peut reprendre le contrôle, déléguer, accepter ou refuser des possibilités et assumer les conséquences.
4. **Deux dimensions complémentaires :** exploration et gestion en 2D ; espaces d'activité en 3D à la troisième personne, partageant une base de personnage et de commandes.
5. **Pluralité des univers :** systèmes activables selon le contexte historique ou fictionnel ; pas de magie fonctionnelle par défaut dans les univers réalistes.
6. **Évolutivité :** ajout de contenu par configuration lorsque possible, outils internes et architecture modulaire.
7. **Accessibilité matérielle :** niveaux de détail adaptatifs et priorité aux PC modestes.

## Personnages et monde

Les personnages disposent d'une identité, d'une apparence, d'une famille, d'une personnalité, d'une histoire, de relations, d'objectifs et, lorsque le contexte le permet, de connaissances documentées. Les personnages historiques doivent être distingués des personnages fictifs et ne pas recevoir de faits inventés présentés comme réels.

La simulation couvre notamment cycles de vie, génétique, grossesse, maladies, blessures, métiers, migrations, démographie, relations, conflits, politique et économie. Les systèmes précis seront définis dans des documents spécialisés.

La représentation géographique peut s'étendre à l'échelle planétaire lorsque pertinent. La population de référence initiale est de 1 000 habitants par ville, avec extension conditionnée par les performances mesurées.

## Temps, contrôle et persistance

- Le joueur peut accélérer le temps pendant les périodes ordinaires.
- Les événements graves peuvent provoquer une pause automatique.
- Le jeu ne simule pas le monde lorsque le jeu est fermé ou que la ligne d'époque n'est pas active.
- La reprise restitue l'état sauvegardé sans progression hors session.
- Les sauvegardes locales sont toujours disponibles ; la synchronisation cloud est facultative.
- Le jeu doit rester jouable hors ligne.

## Plateformes et outils

Windows PC en priorité, Android ensuite. C# porte la logique du moteur et des systèmes ; Godot .NET porte les scènes, le rendu et les interfaces. Blender et Krita participent au pipeline de création. GDScript n'est envisagé qu'en cas de nécessité technique exceptionnelle.

## Périmètre de réalisation

La vision est large, mais toutes les fonctionnalités ne seront pas développées au premier jalon. Le premier objectif est de concevoir et tester un socle vertical cohérent, puis d'étendre les systèmes par étapes.
