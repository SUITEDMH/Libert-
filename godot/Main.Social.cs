using Godot;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using CoreError = Libert.Core.Results.Error;

namespace Libert.Host;

// Player commands for the social world. The view chooses a target; the engine
// remains the only authority for membership, alliances and conflicts.
public partial class Main
{
    private EntityId? _socialTarget;
    private bool _socialCycleWasDown;
    private bool _socialAllianceWasDown;
    private bool _socialConflictWasDown;
    private bool _socialEscalationWasDown;
    private bool _socialTest;
    private bool _socialTestDone;

    private List<(EntityId Id, string Name)> SocialFamilies()
    {
        var families = new List<(EntityId Id, string Name)>();
        if (_store is null)
            return families;
        foreach (var id in _store.With<Family>())
        {
            var family = _store.Get<Family>(id);
            if (family.IsSuccess)
                families.Add((id, family.Value.Name));
        }
        return families;
    }

    private string FamilyName(EntityId id)
    {
        if (_store is null)
            return id.ToString();
        var family = _store.Get<Family>(id);
        return family.IsSuccess ? family.Value.Name : id.ToString();
    }

    private EntityId? PlayerFamilyId()
    {
        if (_store is null)
            return null;
        var membership = Families.Membership(_store, _habitant);
        return membership.IsSuccess ? membership.Value.Family : null;
    }

    private bool TrySocialPair(out EntityId family, out EntityId otherFamily)
    {
        family = default;
        otherFamily = default;
        if (_store is null || _session is null)
        {
            SetNotice("Le monde social n'est pas prêt.");
            return false;
        }

        var membership = Families.Membership(_store, _habitant);
        if (membership.IsFailure)
        {
            SetNotice($"Refus social : {membership.Error?.Code}");
            return false;
        }
        var ownFamily = membership.Value.Family;
        family = ownFamily;
        var candidates = SocialFamilies()
            .Where(candidate => candidate.Id != ownFamily)
            .ToList();
        if (candidates.Count == 0)
        {
            SetNotice("Refus social : aucune autre famille.");
            return false;
        }

        if (_socialTarget is { } target
            && candidates.Any(candidate => candidate.Id == target))
            otherFamily = target;
        else
        {
            otherFamily = candidates[0].Id;
            _socialTarget = otherFamily;
        }
        return true;
    }

    private void CycleSocialTarget()
    {
        var ownFamily = PlayerFamilyId();
        var candidates = SocialFamilies()
            .Where(candidate => candidate.Id != ownFamily)
            .ToList();
        if (candidates.Count == 0)
        {
            SetNotice("Aucune autre famille à choisir.");
            return;
        }

        var index = _socialTarget is { } current
            ? candidates.FindIndex(candidate => candidate.Id == current)
            : -1;
        var next = candidates[(index + 1) % candidates.Count];
        _socialTarget = next.Id;
        SetNotice($"Famille choisie : {next.Name}");
        Log($"social : cible {next.Name} ({next.Id})");
    }

    private void ToggleAlliance()
    {
        if (!TrySocialPair(out var family, out var otherFamily))
            return;
        var session = RequireSession();
        var allied = Alliances.AreAllied(_store!, family, otherFamily);
        if (allied.IsFailure)
        {
            ReportSocialFailure(allied.Error!);
            return;
        }

        var result = allied.Value
            ? Alliances.Dissolve(_store!, family, otherFamily,
                session.Clock.CurrentInstant, _events, session.Id)
            : Alliances.Form(_store!, family, otherFamily,
                session.Clock.CurrentInstant, _events, session.Id);
        ReportSocialResult(result, allied.Value
            ? $"Alliance dissoute avec {FamilyName(otherFamily)}."
            : $"Alliance formée avec {FamilyName(otherFamily)}.");
    }

    private void ToggleConflict()
    {
        if (!TrySocialPair(out var family, out var otherFamily))
            return;
        var session = RequireSession();
        var conflict = Conflicts.AreInConflict(_store!, family, otherFamily);
        if (conflict.IsFailure)
        {
            ReportSocialFailure(conflict.Error!);
            return;
        }

        var result = conflict.Value
            ? Conflicts.Resolve(_store!, family, otherFamily,
                session.Clock.CurrentInstant, _events, session.Id)
            : Conflicts.Declare(_store!, family, otherFamily,
                session.Clock.CurrentInstant, _events, session.Id);
        ReportSocialResult(result, conflict.Value
            ? $"Conflit résolu avec {FamilyName(otherFamily)}."
            : $"Conflit déclaré avec {FamilyName(otherFamily)}.");
    }

    private void EscalateConflict()
    {
        if (!TrySocialPair(out var family, out var otherFamily))
            return;
        var session = RequireSession();
        var result = Conflicts.Escalate(_store!, family, otherFamily,
            session.Clock.CurrentInstant, _events, session.Id);
        ReportSocialResult(result,
            $"Conflit escaladé avec {FamilyName(otherFamily)}.");
    }

    private void ReportSocialResult(Result result, string success)
    {
        if (result.IsSuccess)
        {
            SetNotice(success);
            Log(success);
            return;
        }
        ReportSocialFailure(result.Error!);
    }

    private void ReportSocialFailure(CoreError error)
    {
        var text = $"Refus social : {error.Code} - {error.Message}";
        SetNotice(text);
        Log(text);
    }

    private string SocialLine()
    {
        if (_store is null)
            return "Famille : -";
        var membership = Families.Membership(_store, _habitant);
        if (membership.IsFailure)
            return "Famille : aucune";
        var ownFamily = membership.Value.Family;
        var candidates = SocialFamilies()
            .Where(candidate => candidate.Id != ownFamily)
            .ToList();
        var target = _socialTarget is { } selected
            && candidates.Any(candidate => candidate.Id == selected)
            ? selected
            : candidates.Count > 0 ? candidates[0].Id : (EntityId?)null;
        if (target is not { } otherFamily)
            return $"Famille : {FamilyName(ownFamily)} - aucune autre famille";

        var allied = Alliances.AreAllied(_store, ownFamily, otherFamily);
        var conflict = Conflicts.AreInConflict(_store, ownFamily, otherFamily);
        var relation = allied.IsSuccess && allied.Value
            ? "alliance"
            : conflict.IsSuccess && conflict.Value
                ? "conflit"
                : "libre";
        return $"Famille : {FamilyName(ownFamily)} - cible : "
            + $"{FamilyName(otherFamily)} ({relation})";
    }

    private void RunSocialTest()
    {
        var store = RequireStore();
        var ownFamily = PlayerFamilyId();
        var otherFamily = SocialFamilies()
            .Where(candidate => candidate.Id != ownFamily)
            .Select(candidate => (EntityId?)candidate.Id)
            .FirstOrDefault();
        if (ownFamily is not { } own || otherFamily is not { } other)
        {
            _hooks.Check(false, "deux familles et une appartenance sont nécessaires");
            FinishSocialTest();
            return;
        }
        _socialTarget = other;
        var now = RequireSession().Clock.CurrentInstant;

        ToggleAlliance();
        var allied = Alliances.AreAllied(store, own, other);
        _hooks.Check(allied.IsSuccess && allied.Value,
            "F doit former l'alliance avec la famille choisie");

        var duplicate = Alliances.Form(store, own, other, now);
        _hooks.Check(duplicate.IsFailure && duplicate.Error?.Code == "alliance.exists",
            "une alliance dupliquée doit être refusée");
        var conflictWithAlly = Conflicts.Declare(store, own, other, now);
        _hooks.Check(conflictWithAlly.IsFailure
            && conflictWithAlly.Error?.Code == "conflict.allied",
            "un conflit avec une alliée doit être refusé");
        ToggleConflict();
        var stillAllied = Alliances.AreAllied(store, own, other);
        var noConflict = Conflicts.AreInConflict(store, own, other);
        _hooks.Check(stillAllied.IsSuccess && stillAllied.Value
            && noConflict.IsSuccess && !noConflict.Value,
            "un refus de commande ne doit pas changer la relation");

        ToggleAlliance();
        allied = Alliances.AreAllied(store, own, other);
        _hooks.Check(allied.IsSuccess && !allied.Value,
            "F doit dissoudre une alliance active");
        ToggleConflict();
        var conflict = Conflicts.AreInConflict(store, own, other);
        _hooks.Check(conflict.IsSuccess && conflict.Value,
            "G doit déclarer un conflit après la dissolution");

        EscalateConflict();
        _hooks.Check(SocialConflictLevel(store, own, other) == FamilyConflictLevel.Rivalry,
            "K doit faire passer le conflit de dispute à rivalité");
        EscalateConflict();
        _hooks.Check(SocialConflictLevel(store, own, other) == FamilyConflictLevel.War,
            "K doit permettre l'escalade à la guerre");
        EscalateConflict();
        _hooks.Check(SocialConflictLevel(store, own, other) == FamilyConflictLevel.War,
            "un conflit au niveau guerre ne doit pas escalader davantage");

        ToggleConflict();
        conflict = Conflicts.AreInConflict(store, own, other);
        _hooks.Check(conflict.IsSuccess && !conflict.Value,
            "G doit résoudre un conflit actif");
        FinishSocialTest();
    }

    private static FamilyConflictLevel? SocialConflictLevel(
        EntityStore store, EntityId first, EntityId second)
    {
        foreach (var id in new[] { first, second })
        {
            var component = store.Get<FamilyConflicts>(id);
            if (component.IsFailure)
                continue;
            var expectedOther = id == first ? second : first;
            foreach (var link in component.Value.Links)
            {
                if (link.OtherFamily == expectedOther)
                    return link.Level;
            }
        }
        return null;
    }

    private void FinishSocialTest()
    {
        Log($"social-test : {_hooks.Summary()}");
        GetTree().Quit(_hooks.Passed ? 0 : 1);
    }

    private void PollSocialCommands()
    {
        var cycle = Input.IsPhysicalKeyPressed(Key.H);
        var alliance = Input.IsPhysicalKeyPressed(Key.F);
        var conflict = Input.IsPhysicalKeyPressed(Key.G);
        var escalation = Input.IsPhysicalKeyPressed(Key.K);
        var allowed = _room is null
            && GetViewport().GuiGetFocusOwner() is not LineEdit;

        if (allowed && cycle && !_socialCycleWasDown)
            CycleSocialTarget();
        if (allowed && alliance && !_socialAllianceWasDown)
            ToggleAlliance();
        if (allowed && conflict && !_socialConflictWasDown)
            ToggleConflict();
        if (allowed && escalation && !_socialEscalationWasDown)
            EscalateConflict();

        _socialCycleWasDown = cycle;
        _socialAllianceWasDown = alliance;
        _socialConflictWasDown = conflict;
        _socialEscalationWasDown = escalation;
    }
}
