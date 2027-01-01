using Godot;
using Libert.AI;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Simulation.Entities;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Randomness;
using Libert.Simulation.Sessions;
using Libert.World;

namespace Libert.Host;

/// <summary>
/// The resume hook: save the running session, then open a second session on the
/// capture, on a fresh store, with the same composition. What is compared is what
/// the player would notice: where the character stands, what it needs, its appearance,
/// and when the world was. It then proves the selective region restore in an
/// isolated host store, without changing the full-resume contract.
/// </summary>
/// <remarks>
/// The second session uses a brand new store, because a restore refuses to fill a
/// store that is not empty. That is also what makes the check honest: nothing of
/// the running world is reused except the save.
/// </remarks>
public partial class Main
{
    private bool _resumeTest;
    private bool _carriedResumeTest;
    private bool _resumeTestDone;
    private bool _resumeTestFailed;

    /// <summary>
    /// Saves, reads the capture back the way the startup does, restores it into a
    /// fresh world, and compares. Every step is logged, pass or fail.
    /// </summary>
    private async Task RunResumeTestAsync()
    {
        _resumeTestDone = true;
        var store = RequireStore();
        var session = RequireSession();

        // Freeze the source before taking the "before" snapshot. Otherwise the
        // NPCs can move while the asynchronous test database is being opened,
        // and a correct restore would be compared with a newer live world.
        if (session.State == SessionState.Running)
        {
            var paused = await session.PauseAsync();
            if (paused.IsFailure)
            {
                Fail($"impossible de figer la session pour la reprise : {paused.Error?.Code}");
                return;
            }
        }
        else if (session.State != SessionState.Paused)
        {
            Fail($"session non capturable pour la reprise : {session.State}");
            return;
        }

        if (_carriedResumeTest && !PrepareCarriedStoneForResumeTest())
            return;

        var before = Describe(store, _habitant);
        var socialBefore = DescribeSocial(store);
        var appearanceBefore = DescribeAppearance(store, _habitant);
        Log($"reprise-test : avant, {before}");
        Log($"reprise-test : apparence avant, {appearanceBefore}");

        // A capture that writes nothing: the player's database is not touched by a
        // test hook. It is then written into the hook's own database, so that the
        // read path below is the real one, the same code the startup uses.
        var captured = session.CaptureNow(SnapshotKind.Decisive);
        if (captured.IsFailure)
        {
            Fail($"capture impossible : {captured.Error?.Code} - {captured.Error?.Message}");
            return;
        }

        var testStore = await OpenResumeTestStoreAsync();
        if (testStore is null)
            return;

        var written = await new SqliteSessionCaptureWriter(
            testStore, gameVersion: "resume-test",
            universeContext: EraId,
            contentVersions: _catalog?.DefinitionVersions)
            .WriteAsync(captured.Value, CancellationToken.None);
        if (written.IsFailure)
        {
            Fail($"écriture dans la base de test refusée : {written.Error?.Code}");
            return;
        }

        var decision = await SessionResume.DecideAsync(
            testStore, _catalog?.DefinitionVersions,
            expectedUniverseContext: EraId,
            allowLegacyUniverseContext: _eraName == ContentEraCatalog.DefaultName);
        if (decision.Outcome != ResumeOutcome.Resumable || decision.Capture is null)
        {
            Fail($"reprise de la sauvegarde de test refusée : "
                + $"{decision.Reason?.Code ?? decision.Outcome.ToString()}");
            return;
        }

        var capture = decision.Capture;
        var restoredStore = new EntityStore();
        var codecs = SessionCodecs.Build();
        var randomness = new SimulationRandomness();
        DynamicRegionStreamer? restoredDynamic = null;
        if (_dynamicWorld)
        {
            restoredDynamic = new DynamicRegionStreamer(
                restoredStore, codecs, focusProvider: () => _habitant,
                radiusCells: _simulationRadius,
                asyncOptions: new DynamicRegionAsyncOptions(
                    () => SessionCodecs.Build()));
        }
        var scheduler = BuildScheduler(restoredStore, codecs, randomness, () => _habitant,
            dynamicRegions: restoredDynamic, restoreCapture: capture).Scheduler;
        var restoredSession = new SessionCoordinator(
            capture.SessionId, scheduler, randomness: randomness, saveOptions: null);

        var opened = await restoredSession.InitializeRestoredAsync(capture);
        if (opened.IsFailure)
        {
            Fail($"restauration refusée : {opened.Error?.Code} - {opened.Error?.Message}");
            await restoredSession.StopAsync();
            return;
        }

        var player = CharacterLookup.PlayerOrLegacyName(
            restoredStore, PlayerName, out var usedLegacyName);
        if (player.IsFailure)
        {
            Fail($"joueur introuvable après restauration : {player.Error?.Code}");
            await restoredSession.StopAsync();
            return;
        }
        if (usedLegacyName)
        {
            var marked = restoredStore.Add(player.Value, new PlayerCharacter());
            if (marked.IsFailure)
            {
                Fail($"migration du joueur après restauration refusée : {marked.Error?.Code}");
                await restoredSession.StopAsync();
                return;
            }
        }
        if (player.Value != _habitant)
        {
            Fail($"identité du joueur changée après restauration : "
                + $"{_habitant} au lieu de {player.Value}");
            await restoredSession.StopAsync();
            return;
        }

        if (restoredDynamic is not null)
        {
            var projected = restoredDynamic.Update();
            if (projected.IsFailure)
            {
                Fail($"projection dynamique après reprise refusée : {projected.Error?.Code}");
                await restoredSession.StopAsync();
                return;
            }
        }

        var after = Describe(restoredStore, player.Value);
        var socialAfter = DescribeSocial(restoredStore);
        var appearanceAfter = DescribeAppearance(restoredStore, player.Value);
        Log($"reprise-test : après, {after}");
        Log($"reprise-test : apparence après, {appearanceAfter}");

        var problems = new List<string>();
        if (_catalog is not null
            && !SameContentVersions(capture.ContentVersions, _catalog.DefinitionVersions))
            problems.Add("les versions de contenu restaurées diffèrent du catalogue");
        if (before != after)
            problems.Add("l'état du personnage diffère");
        if (socialBefore != socialAfter)
            problems.Add("les familles ou appartenances diffèrent après restauration");
        if (appearanceBefore != appearanceAfter)
            problems.Add("l'apparence restaurée diffère");

        var sourceWorld = _dynamicRegions?.ArchiveStore ?? store;
        var restoredWorld = restoredDynamic?.ArchiveStore ?? restoredStore;

        if (_carriedResumeTest)
        {
            var restoredStone = restoredWorld.With<Location>()
                .FirstOrDefault(id => restoredWorld.GetEntity(id) is { IsSuccess: true } info
                    && info.Value.DefinitionId?.Value == StoneId);
            if (restoredStone == default)
            {
                problems.Add("pierre portée introuvable après restauration");
            }
            else
            {
                var carriedAfter = StoneInteractions.IsCarriedBy(
                    restoredWorld, restoredStone, player.Value);
                if (carriedAfter.IsFailure || !carriedAfter.Value)
                    problems.Add("le porteur de la pierre diffère après restauration");
            }
        }

        var camp = FindCampZone(restoredWorld);
        if (camp == default)
            problems.Add("camp introuvable après restauration");
        else
            problems.AddRange(CompareWorldState(sourceWorld, restoredWorld, camp));

        if (restoredSession.Clock.CurrentInstant.Ticks != capture.Instant.Ticks)
            problems.Add($"instant restauré {restoredSession.Clock.CurrentInstant.Ticks}"
                + $" au lieu de {capture.Instant.Ticks}");

        if (restoredSession.Clock.Step != capture.Step)
            problems.Add("le pas de simulation a changé");

        if (restoredSession.LastCompletedTickIndex != capture.LastCompletedTickIndex)
            problems.Add($"tick {restoredSession.LastCompletedTickIndex?.ToString() ?? "-"}"
                + $" au lieu de {capture.LastCompletedTickIndex?.ToString() ?? "-"}");

        var npcs = restoredWorld.With<Walker>().Length;
        if (npcs != sourceWorld.With<Walker>().Length)
            problems.Add($"{npcs} PNJ restaurés au lieu de {sourceWorld.With<Walker>().Length}");

        await restoredSession.StopAsync();

        // The host also exercises the selective API on the real composed world,
        // in an isolated store. This does not replace the full resume above and
        // does not write to the player's save database.
        var regionRestoreProblems = CheckRegionRestoreInHost(sourceWorld);
        if (regionRestoreProblems is not null)
            problems.AddRange(regionRestoreProblems);

        foreach (var problem in problems)
            _hooks.Check(false, problem);
        if (problems.Count == 0)
        {
            _hooks.Check(true, "le personnage, l'apparence, le monde, l'horloge et les PNJ");
            if (regionRestoreProblems is not null)
                _hooks.Check(true, "restauration partielle d'une région dans le store hôte");
        }

        if (_hooks.Passed)
        {
            Log($"reprise-test : RÉUSSI, {_hooks.Summary()}");
            SetNotice("Reprise vérifiée : état identique après restauration.");
            GetTree().Quit(0);
            return;
        }

        _resumeTestFailed = true;
        foreach (var problem in problems)
            Log($"reprise-test : ÉCHEC, {problem}");
        Log($"reprise-test : {_hooks.Summary()}");
        SetNotice($"Reprise en échec : {problems[0]}");
        GetTree().Quit(1);
    }

    /// <summary>Puts the stone in the player's hands through the real use case,
    /// so the resume proof covers the persistent carrier rather than a ground stone.</summary>
    private bool PrepareCarriedStoneForResumeTest()
    {
        var store = RequireStore();
        if (_stone == default)
        {
            Fail("aucune pierre disponible pour le test de reprise portée");
            return false;
        }

        var stone = store.Get<Location>(_stone);
        if (stone.IsFailure)
        {
            Fail($"position de la pierre illisible : {stone.Error?.Code}");
            return false;
        }

        var placed = store.Set(_habitant, new Location(stone.Value.Position));
        if (placed.IsFailure)
        {
            Fail($"placement du joueur pour le test porté refusé : {placed.Error?.Code}");
            return false;
        }

        var picked = StoneInteractions.TryPickUp(
            store, _habitant, _stone, stone.Value.Position, _interactionReach);
        if (picked.IsFailure || picked.Value != StoneInteractionStatus.PickedUp)
        {
            Fail($"ramassage pour le test de reprise refusé : {picked.Error?.Code}");
            return false;
        }

        Log("reprise-test : pierre ramassée avant la capture");
        return true;
    }

    /// <summary>
    /// The hook's own database, wiped at each run: what it proves must not depend on
    /// what a previous run left behind.
    /// </summary>
    private async Task<SqliteSessionSnapshotStore?> OpenResumeTestStoreAsync()
    {
        var path = ProjectSettings.GlobalizePath("user://test/resume-test.db");
        try
        {
            foreach (var candidate in new[] { path, path + "-wal", path + "-shm" })
            {
                if (File.Exists(candidate))
                    File.Delete(candidate);
            }
        }
        catch (Exception exception)
        {
            Fail($"base de test impossible à effacer : {exception.Message}");
            return null;
        }

        var store = new SqliteSessionSnapshotStore(path, automaticSnapshotsToKeep: 3);
        var opened = await store.InitializeAsync();
        if (opened.IsFailure)
        {
            Fail($"base de test impossible à ouvrir : {opened.Error?.Code}");
            return null;
        }

        Log($"reprise-test : base dédiée {path}");
        return store;
    }

    private void Fail(string reason)
    {
        _resumeTestFailed = true;
        _hooks.Check(false, reason);
        Log($"reprise-test : ÉCHEC, {reason}");
        SetNotice($"Reprise en échec : {reason}");
        GetTree().Quit(1);
    }

    /// <summary>Every appearance feature, sorted for an exact comparison.</summary>
    private static string DescribeAppearance(EntityStore store, EntityId id)
    {
        var features = Appearances.FeaturesOf(store, id);
        if (features.IsFailure)
            return $"apparence illisible ({features.Error?.Code})";
        return string.Join("; ", features.Value
            .Select(feature => $"{feature.Feature.Value}={feature.Value}")
            .OrderBy(feature => feature, StringComparer.Ordinal));
    }

    /// <summary>Stable social state compared across a real save/restore.</summary>
    private static string DescribeSocial(EntityStore store)
    {
        var lines = new List<string>();
        foreach (var id in store.With<Family>())
        {
            var family = store.Get<Family>(id);
            var info = store.GetEntity(id);
            var familyName = family.IsSuccess ? family.Value.Name : family.Error?.Code;
            var definition = info.IsSuccess ? info.Value.DefinitionId?.ToString() : info.Error?.Code;
            lines.Add($"family:{id}:{familyName}:{definition}");
            var members = Families.Members(store, id);
            if (members.IsFailure)
            {
                lines.Add($"members:{id}:{members.Error?.Code}");
                continue;
            }
            foreach (var member in members.Value)
            {
                var membership = Families.Membership(store, member);
                var memberState = membership.IsSuccess
                    ? $"{membership.Value.Family}:{membership.Value.Role}"
                    : membership.Error?.Code;
                lines.Add($"member:{member}:{memberState}");
            }
            var allies = Alliances.Allies(store, id);
            var conflicts = Conflicts.ConflictPartners(store, id);
            var allyState = allies.IsSuccess
                ? string.Join(",", allies.Value.Select(ally => ally.ToString()))
                : allies.Error?.Code;
            var conflictState = conflicts.IsSuccess
                ? string.Join(",", conflicts.Value.Select(conflict => conflict.ToString()))
                : conflicts.Error?.Code;
            lines.Add($"relations:{id}:{allyState}:{conflictState}");
        }
        return string.Join(";", lines.OrderBy(line => line, StringComparer.Ordinal));
    }

    /// <summary>What a player would notice about the character, as one comparable line.</summary>
    private static string Describe(EntityStore store, EntityId id)
    {
        var location = store.Get<Location>(id);
        var needs = store.Get<Needs>(id);
        var identity = store.Get<CharacterIdentity>(id);
        var position = location.IsSuccess
            ? $"({location.Value.Position.X}, {location.Value.Position.Y})"
            : $"position illisible ({location.Error?.Code})";
        var hunger = needs.IsSuccess
            ? $"faim {needs.Value.Hunger}, énergie {needs.Value.Energy}"
            : $"besoins illisibles ({needs.Error?.Code})";
        var name = identity.IsSuccess ? identity.Value.Name : "sans nom";
        return $"{name} en {position}, {hunger}";
    }
}
