namespace Libert.Hooks;

/// <summary>
/// One headless proof of the Godot host: the argument that arms it, and what it is
/// supposed to establish. The campaign runs them one by one and reports a verdict.
/// </summary>
public sealed record HookSpec(string Name, string Argument, string Proves)
{
    /// <summary>The hooks of the game, each with the promise it carries.</summary>
    public static IReadOnlyList<HookSpec> All { get; } =
    [
        new("collision", "--collision-test",
            "l'eau et la pierre refusent le pas, la case libre l'accepte, la diagonale "
            + "et le saut sont refuses, la marche s'arrete au bord de l'eau"),
        new("transition", "--transition-test",
            "la salle 3D s'ouvre au tick demande puis se ferme"),
        new("activity", "--activity-test",
            "entrer, agir, quitter : refus hors portee, ramassage, depot et reprise de la pierre"),
        new("deferred-activity", "--deferred-activity-test",
            "ramasser un fruit via harvest_differe : file, echeance et application au tick simule"),
        new("j06-activity", "--j06-activity-test",
            "panneau des 25 fiches J06, metier polyvalent, ramassage d'argile et livraison du stock au camp"),
        new("j06-deferred-restore", "--j06-deferred-restore-test",
            "une chasse J06 planifiee puis restauree rejoue le meme risque, CorrelationId et etat"),
        new("appearance", "--appearance-test",
            "la tenue a des caracteristiques, deux changements les changent, la salle s'ouvre"),
        new("economy", "--economy-test",
            "metier assigne, stock, echange accepte et quantites justes"),
        new("testament", "--testament-test",
            "panneau du testament : defaut familial, bénéficiaires, parts égales et pondérées, sauvegarde"),
        new("events", "--events-test",
            "une naissance est enregistree et l'abonne du journal l'entend"),
        new("editor", "--editor-test",
            "une valeur epinglee, enregistree, se retrouve sur le disque"),
        new("world", "--world-test",
            "le terrain de chaque zone, un gisement vide qui quitte le sol, et un gisement "
            + "laisse qui repousse"),
        new("resume", "--resume-test",
            "personnage, besoins, apparence, camp, horloge, tick et PNJ identiques apres restauration"),
        new("checkpoint", "--checkpoint-test",
            "sauvegarde manuelle conservee, checkpoints distincts, slots isoles et restauration"),
        new("slots", "--slots-test",
            "choix exact d'un slot, deduplication, identifiants invalides et refus sans fallback"),
        new("named-saves", "--named-saves-test",
            "nom a F5, historique, renommage exact et refus des noms ou slots invalides"),
        new("soak", "--soak-test",
            "1000 ticks avec captures identiques et quatre sauvegardes/restaurations repetees"),
        new("multi-world", "--multi-world-test",
            "deux mondes reals pilotés par l hote : un seul avance, les horloges en veille "
            + "sont conservees et chaque sauvegarde utilise son propre writer"),
        new("world-switch", "--world-switch-test",
            "panneau joueur F8 : creation, bascule retour, vues reparelles, slots dedies "
            + "et absence de sauvegarde implicite")
    ];
}
