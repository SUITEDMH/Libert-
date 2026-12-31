using Godot;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Persistence.Snapshots;
using Libert.Simulation.Sessions;
using Libert.World;

namespace Libert.Host;

/// <summary>Headless proof of the player-facing world panel. It uses the same
/// panel events and host operations as F8, on an isolated database.</summary>
public partial class Main
{
    private async Task RunWorldSwitchTestAsync()
    {
        _worldSwitchTestStarted = true;
        try
        {
            await RunWorldSwitchTestCoreAsync();
        }
        catch (Exception exception)
        {
            _hooks.Check(false, $"world-switch-test : {exception.Message}");
            Log($"world-switch-test : ÉCHEC, {exception.Message}");
        }
        finally
        {
            Log($"world-switch-test : {_hooks.Summary()}");
            GetTree().Quit(_hooks.Passed ? 0 : 1);
        }
    }

    private async Task RunWorldSwitchTestCoreAsync()
    {
        var panel = EnsureWorldPanel();
        var database = _saves ?? throw new InvalidOperationException(
            "la base isolée du parcours monde n'est pas ouverte");
        var initialSession = RequireSession();
        var initialStore = RequireStore();
        var initialId = initialSession.Id;
        var initialSlot = WorldSaveSlot(initialId);
        var initialCheckpointSlot = WorldCheckpointSaveSlot(initialId);

        // The original world already uses its dedicated writer before F8 is
        // ever opened, and F7 can see that snapshot in the known slots.
        var defaultBefore = await database.ListAsync(null, SaveSlotId.Default);
        RequireWorldSwitch(defaultBefore.IsSuccess, "la liste default doit être lisible");
        var defaultCount = defaultBefore.Value.Count;
        var namePanel = EnsureSaveNamePanel();
        namePanel.Open("Monde initial");
        RequireWorldSwitch(namePanel.RequestSubmit(),
            "le panneau F5 doit accepter le nom du monde initial");
        RequireWorldSwitch(_manualSaveOperation is not null,
            "F5 doit démarrer la sauvegarde du monde initial");
        await _manualSaveOperation!;
        var initialNamed = await database.ListAsync(initialId, initialSlot);
        RequireWorldSwitch(initialNamed.IsSuccess && initialNamed.Value.Count == 1
                && initialNamed.Value[0].Name?.Value == "Monde initial",
            "F5 doit écrire le monde initial dans son slot dédié");
        var initialDefault = await database.ListAsync(initialId, SaveSlotId.Default);
        RequireWorldSwitch(initialDefault.IsSuccess && initialDefault.Value.Count == 0,
            "le monde initial ne doit pas écrire dans default");
        await SaveCheckpointAsync(initialSession);
        var initialCheckpoints = await database.ListAsync(initialId, initialCheckpointSlot);
        RequireWorldSwitch(initialCheckpoints.IsSuccess
                && initialCheckpoints.Value.Count == 1,
            "F6 doit écrire le checkpoint initial dans son slot dédié");
        var globalInitialCheckpoints = await database.ListAsync(initialId, CheckpointSlot);
        RequireWorldSwitch(globalInitialCheckpoints.IsSuccess
                && globalInitialCheckpoints.Value.Count == 0,
            "le checkpoint initial ne doit pas utiliser le slot global");
        var initialHistory = await ReadHistoryEntriesAsync();
        RequireWorldSwitch(initialHistory.Any(entry => entry.SlotId.Value == initialSlot.Value),
            "F7 doit voir le slot dédié avant la première ouverture de F8");

        TryEnterRoom();
        var initialRoom = _room;
        RequireWorldSwitch(initialRoom is not null,
            "la salle 3D doit être ouverte avant le premier choix de monde");

        await OpenWorldPanelAsync();
        RequireWorldSwitch(panel.Visible, "F8 doit ouvrir le panneau des mondes");
        RequireWorldSwitch(_worldCoordinator is not null,
            "le panneau doit initialiser le coordinateur de mondes");
        var coordinator = _worldCoordinator ?? throw new InvalidOperationException(
            "coordinateur absent après ouverture du panneau");
        RequireWorldSwitch(initialSession.State == SessionState.Paused,
            "le monde de départ doit être en veille pendant le choix");
        RequireWorldSwitch(coordinator.WorldIds.Count == 1,
            "le monde initial doit être le seul monde enregistré");
        RequireWorldSwitch(
            _hostWorlds[initialId].SaveSlot.Value == WorldSaveSlot(initialId).Value
                && _hostWorlds[initialId].CheckpointSaveSlot.Value
                    == WorldCheckpointSaveSlot(initialId).Value,
            "le monde initial doit aussi posséder deux slots dédiés");

        // Closing the very first panel must restore the running world it came from.
        panel.RequestClose();
        await _worldPanelOperation!;
        RequireWorldSwitch(!panel.Visible && initialSession.State == SessionState.Running
                && coordinator.ActiveWorldId == initialId,
            "annuler la première ouverture doit reprendre le monde initial");
        RequireWorldSwitch(ReferenceEquals(_room, initialRoom),
            "annuler F8 sur le même monde doit conserver la salle 3D existante");
        await OpenWorldPanelAsync();
        RequireWorldSwitch(panel.Visible && initialSession.State == SessionState.Paused,
            "la deuxième ouverture doit de nouveau mettre le monde en veille");

        // This is the same event raised by the Nouveau monde button.
        panel.RequestNewWorld();
        RequireWorldSwitch(_worldPanelOperation is not null,
            "le bouton Nouveau monde doit démarrer une opération hôte");
        await _worldPanelOperation!;

        var secondId = RequireSession().Id;
        RequireWorldSwitch(!panel.Visible, "une création réussie doit fermer le panneau");
        RequireWorldSwitch(secondId != initialId, "le nouveau monde doit avoir une session distincte");
        RequireWorldSwitch(coordinator.WorldIds.Count == 2,
            "deux mondes doivent être enregistrés après la création");
        RequireWorldSwitch(coordinator.ActiveWorldId == secondId,
            "le nouveau monde doit être le monde actif");
        RequireWorldSwitch(_hostWorlds[initialId].Session.State == SessionState.Paused,
            "le monde initial doit rester en veille après la création");
        RequireWorldSwitch(RequireSession().State == SessionState.Running,
            "le nouveau monde doit démarrer explicitement");
        RequireWorldSwitch(!ReferenceEquals(RequireStore(), initialStore),
            "le nouveau monde doit posséder son propre store");
        RequireWorldSwitch(RequireStore().Get<Location>(_habitant).IsSuccess,
            "le joueur du nouveau store doit être lisible");
        RequireWorldSwitch(_npcs.Count > 0,
            "les vues doivent être repeuplées depuis le nouveau store");
        var secondRoom = _room;
        var secondLocation = RequireStore().Get<Location>(_habitant);
        RequireWorldSwitch(secondRoom is not null && !ReferenceEquals(secondRoom, initialRoom)
                && secondLocation.IsSuccess
                && secondRoom.GetWorldPosition() == secondLocation.Value.Position,
            "la création doit rouvrir la salle 3D depuis le store du nouveau monde");

        var secondSlot = WorldSaveSlot(secondId);
        var secondCheckpointSlot = WorldCheckpointSaveSlot(secondId);
        var secondDefault = await database.ListAsync(secondId, SaveSlotId.Default);
        var secondDedicated = await database.ListAsync(secondId, secondSlot);
        RequireWorldSwitch(secondDefault.IsSuccess && secondDefault.Value.Count == 0
                && secondDedicated.IsSuccess && secondDedicated.Value.Count == 0,
            "la création et la bascule ne doivent écrire aucune sauvegarde implicite");
        var defaultAfterSwitch = await database.ListAsync(null, SaveSlotId.Default);
        RequireWorldSwitch(defaultAfterSwitch.IsSuccess
                && defaultAfterSwitch.Value.Count == defaultCount,
            "la bascule ne doit pas modifier le slot default");

        // F5 uses the active world's own writer and dedicated slot.
        namePanel.Open("Monde secondaire");
        RequireWorldSwitch(namePanel.RequestSubmit(),
            "le panneau F5 doit accepter le nom du monde secondaire");
        RequireWorldSwitch(_manualSaveOperation is not null,
            "F5 doit démarrer la sauvegarde du monde actif");
        await _manualSaveOperation!;
        var named = await database.ListAsync(secondId, secondSlot);
        RequireWorldSwitch(named.IsSuccess && named.Value.Count == 1
                && named.Value[0].Name?.Value == "Monde secondaire",
            "F5 doit écrire dans le slot dédié au second monde");
        var namedDefault = await database.ListAsync(secondId, SaveSlotId.Default);
        RequireWorldSwitch(namedDefault.IsSuccess && namedDefault.Value.Count == 0,
            "F5 ne doit pas mélanger le second monde dans default");

        // F6 keeps its distinct checkpoint contract inside the same world isolation.
        await SaveCheckpointAsync(RequireSession());
        var checkpoints = await database.ListAsync(secondId, secondCheckpointSlot);
        RequireWorldSwitch(checkpoints.IsSuccess && checkpoints.Value.Count == 1,
            "F6 doit écrire dans le checkpoint dédié au second monde");
        var globalCheckpoints = await database.ListAsync(secondId, CheckpointSlot);
        RequireWorldSwitch(globalCheckpoints.IsSuccess && globalCheckpoints.Value.Count == 0,
            "le checkpoint du second monde ne doit pas utiliser le slot global");

        // Return through the actual selection event, not a direct coordinator call.
        await OpenWorldPanelAsync();
        RequireWorldSwitch(panel.Visible && panel.SelectWorld(initialId),
            "le panneau doit proposer le monde initial");
        RequireWorldSwitch(panel.RequestSelectedWorld(),
            "le bouton Changer de monde doit émettre la sélection");
        await _worldPanelOperation!;
        RequireWorldSwitch(RequireSession().Id == initialId && ReferenceEquals(RequireStore(), initialStore),
            "la bascule retour doit réattacher le store initial");
        RequireWorldSwitch(coordinator.ActiveWorldId == initialId
                && _hostWorlds[secondId].Session.State == SessionState.Paused,
            "le second monde doit redevenir en veille lors de la bascule retour");
        RequireWorldSwitch(RequireSession().State == SessionState.Running,
            "le monde initial doit reprendre explicitement après sa sélection");
        var returnedLocation = RequireStore().Get<Location>(_habitant);
        RequireWorldSwitch(_room is not null && !ReferenceEquals(_room, secondRoom)
                && returnedLocation.IsSuccess
                && _room.GetWorldPosition() == returnedLocation.Value.Position,
            "la bascule retour doit réattacher la salle 3D au store initial");

        var defaultAfterReturn = await database.ListAsync(null, SaveSlotId.Default);
        RequireWorldSwitch(defaultAfterReturn.IsSuccess
                && defaultAfterReturn.Value.Count == defaultCount,
            "la bascule retour ne doit pas écrire dans default");

        // Closing a panel opened on an already paused world must preserve pause.
        var paused = await coordinator.PauseActiveAsync();
        RequireWorldSwitch(paused.IsSuccess, "la pause de contrôle doit réussir");
        await OpenWorldPanelAsync();
        panel.RequestClose();
        await _worldPanelOperation!;
        RequireWorldSwitch(!panel.Visible && RequireSession().Id == initialId
                && RequireSession().State == SessionState.Paused,
            "fermer sans changer de monde doit conserver la pause");

        foreach (var id in coordinator.WorldIds.ToArray())
        {
            var stopped = await coordinator.StopAsync(id);
            RequireWorldSwitch(stopped.IsSuccess,
                $"arrêt du monde {id.Value:D} après le test");
        }
        _worldCoordinator = null;
        _hostWorlds.Clear();
        _hostWorldOrder.Clear();
    }

    private void RequireWorldSwitch(bool condition, string message)
    {
        _hooks.Check(condition, message);
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
