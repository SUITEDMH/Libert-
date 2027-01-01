using Godot;
using Libert.Characters;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using Libert.Simulation.Sessions;

namespace Libert.Host;

/// <summary>Headless proof of the real testament panel and of the engine write.
/// The database is isolated by the host just like the other panel hooks.</summary>
public partial class Main
{
    private async Task RunTestamentTestAsync()
    {
        _testamentTestStarted = true;
        try
        {
            await RunTestamentTestCoreAsync();
        }
        catch (Exception exception)
        {
            _hooks.Check(false, exception.Message);
            Log($"testament-test : ÉCHEC, {exception.Message}");
        }
        finally
        {
            Log($"testament-test : {_hooks.Summary()}");
            GetTree().Quit(_hooks.Passed ? 0 : 1);
        }
    }

    private async Task RunTestamentTestCoreAsync()
    {
        var session = RequireSession();
        if (session.State == SessionState.Running)
        {
            var paused = await session.PauseAsync();
            RequireTestament(paused.IsSuccess,
                $"la session doit être figée pour le testament ({paused.Error?.Code})");
        }
        else
        {
            RequireTestament(session.State == SessionState.Paused,
                $"la session de testament doit être en pause ({session.State})");
        }

        var store = RequireStore();
        if (StoredTestamentPlan() is not null)
        {
            RequireTestament(InheritancePlans.Clear(store, _habitant).IsSuccess,
                "le testament initial doit pouvoir être remis au défaut de famille");
        }
        RequireTestament(StoredTestamentPlan() is null,
            "l’absence de testament personnalisé doit correspondre au patrimoine familial");

        // The host normally has several NPCs. Create only the missing fixtures
        // so this proof also works on a minimal world.
        var now = session.Clock.CurrentInstant;
        var otherCharacters = store.With<CharacterIdentity>().Count(id => id != _habitant);
        for (var index = otherCharacters; index < 2; index++)
        {
            var created = CharacterFactory.Create(
                store, $"Bénéficiaire testament {index + 1}", now);
            RequireTestament(created.IsSuccess,
                $"la création du bénéficiaire de test {index + 1} doit réussir");
        }

        var family = store.With<Family>().FirstOrDefault();
        if (family.IsEmpty)
        {
            var createdFamily = Families.Create(store, "Famille testament");
            RequireTestament(createdFamily.IsSuccess,
                "la création de la famille de test doit réussir");
            family = createdFamily.Value;
        }

        var panel = EnsureTestamentPanel();
        panel.Show();
        RequireTestament(RefreshTestamentPanel(),
            "le panneau doit relire le testament du moteur");
        RequireTestament(panel.UseFamilyPatrimony,
            "le panneau doit proposer le patrimoine familial par défaut");
        var candidates = panel.CandidateIds;
        RequireTestament(candidates.Count >= 2 && !candidates.Contains(_habitant),
            "le panneau doit proposer d’autres personnages, sans le propriétaire");
        RequireTestament(candidates.Contains(family),
            "le panneau doit proposer la famille comme bénéficiaire mixte");
        var first = candidates[0];
        var second = candidates[1];

        panel.SetFamilyDefault(false);
        RequireTestament(!panel.RequestSave(),
            "un testament personnalisé sans bénéficiaire doit être refusé");
        RequireTestament(StoredTestamentPlan() is null,
            "un refus de sélection vide ne doit pas écrire de testament");

        RequireTestament(panel.SetBeneficiarySelected(first, true)
                && panel.SetBeneficiarySelected(second, true),
            "le panneau doit permettre de sélectionner deux bénéficiaires");
        panel.SetMode(InheritanceDistributionMode.Weighted);
        RequireTestament(!panel.RequestSave(),
            "un nouveau testament pondéré doit demander des poids explicites");
        RequireTestament(StoredTestamentPlan() is null,
            "des poids implicites ne doivent pas être enregistrés");
        panel.SetMode(InheritanceDistributionMode.Equal);
        RequireTestament(panel.RequestSave(),
            "le panneau doit transmettre une répartition en parts égales");
        var equal = StoredTestamentPlan()!;
        RequireTestament(equal is not null
                && equal.Mode == InheritanceDistributionMode.Equal
                && equal.Beneficiaries.Length == 2
                && equal.Beneficiaries.Any(beneficiary =>
                    beneficiary.Recipient == first && beneficiary.Weight == 1)
                && equal.Beneficiaries.Any(beneficiary =>
                    beneficiary.Recipient == second && beneficiary.Weight == 1),
            "le moteur doit enregistrer les deux bénéficiaires avec des parts égales");

        panel.SetMode(InheritanceDistributionMode.Weighted);
        RequireTestament(panel.SetBeneficiaryWeight(first, 2)
                && panel.SetBeneficiaryWeight(second, 5),
            "le panneau doit permettre de saisir les poids pondérés");
        RequireTestament(panel.RequestSave(),
            "le panneau doit transmettre une répartition pondérée");
        var weighted = StoredTestamentPlan()!;
        RequireTestament(weighted is not null
                && weighted.Mode == InheritanceDistributionMode.Weighted
                && weighted.Beneficiaries.Length == 2
                && weighted.Beneficiaries.Any(beneficiary =>
                    beneficiary.Recipient == first && beneficiary.Weight == 2)
                && weighted.Beneficiaries.Any(beneficiary =>
                    beneficiary.Recipient == second && beneficiary.Weight == 5),
            "le moteur doit enregistrer les poids pondérés exacts");

        panel.SetBeneficiaryWeight(first, 0);
        RequireTestament(!panel.RequestSave(),
            "un poids nul doit être refusé avant l’écriture");
        var unchanged = StoredTestamentPlan()!;
        RequireTestament(unchanged is not null
                && unchanged.Beneficiaries.Any(beneficiary =>
                    beneficiary.Recipient == first && beneficiary.Weight == 2),
            "un poids invalide ne doit pas modifier le testament déjà enregistré");
        panel.SetBeneficiaryWeight(first, 2);

        // Prove the mixed family/person path through the real panel, not only
        // through the engine API. Keep exactly one family and one person so the
        // persisted weights and the remainder rule are unambiguous.
        var person = candidates.First(id => id != family && id != _habitant);
        foreach (var candidate in panel.CandidateIds)
            panel.SetBeneficiarySelected(candidate, candidate == family || candidate == person);
        panel.SetMode(InheritanceDistributionMode.Weighted);
        RequireTestament(panel.SetBeneficiaryWeight(family, 3)
                && panel.SetBeneficiaryWeight(person, 4),
            "le panneau doit permettre de pondérer la famille et la personne");
        RequireTestament(panel.RequestSave(),
            "le panneau doit transmettre un testament mixte famille/personne");
        var mixed = StoredTestamentPlan();
        RequireTestament(mixed is not null
                && mixed.Beneficiaries.Length == 2
                && mixed.Beneficiaries.Any(beneficiary =>
                    beneficiary.Recipient == family && beneficiary.Weight == 3)
                && mixed.Beneficiaries.Any(beneficiary =>
                    beneficiary.Recipient == person && beneficiary.Weight == 4),
            "le moteur doit enregistrer les deux parts mixtes avec leurs poids exacts");

        // Save through the real session writer into the isolated test database,
        // then read the exact snapshot back. The codec is already covered by the
        // .NET suite; this assertion proves that the UI write reaches that path.
        var saved = await session.SaveAsync(SnapshotKind.Manual);
        RequireTestament(saved.IsSuccess,
            $"la sauvegarde du testament doit réussir ({saved.Error?.Code})");
        var database = _saves ?? throw new InvalidOperationException(
            "la base isolée du testament n’est pas ouverte");
        var listed = await database.ListAsync(session.Id, SaveSlotId.Default);
        RequireTestament(listed.IsSuccess && listed.Value.Count == 1
                && listed.Value[0].Kind == SnapshotKind.Manual,
            "la sauvegarde du testament doit produire une ligne manuelle isolée");
        var loaded = await database.LoadAsync(listed.Value[0].Id, SaveSlotId.Default);
        RequireTestament(loaded.IsSuccess && loaded.Value is not null,
            "la sauvegarde du testament doit être relue par son identifiant exact");
        var payload = loaded.Value!.PayloadJson;
        RequireTestament(payload.Contains("character.inheritance_plan", StringComparison.Ordinal)
                && payload.Contains("Weighted", StringComparison.Ordinal)
                && payload.Contains(family.Value.ToString("D"), StringComparison.Ordinal),
            "la capture doit contenir le testament mixte et la famille sérialisés par le moteur");

        panel.SetFamilyDefault(true);
        RequireTestament(panel.RequestSave(),
            "le panneau doit permettre de revenir au patrimoine familial par défaut");
        RequireTestament(StoredTestamentPlan() is null,
            "le retour au défaut doit supprimer le testament personnalisé");

        panel.Hide();
        Log("testament-test : défaut familial, sélection, égal, pondéré, mixte famille/personne, refus et sauvegarde vérifiés");
    }

    private InheritancePlan? StoredTestamentPlan()
    {
        var current = InheritancePlans.Get(RequireStore(), _habitant);
        RequireTestament(current.IsSuccess,
            $"la relecture du testament doit réussir ({current.Error?.Code})");
        return current.Value;
    }

    private void RequireTestament(bool condition, string message)
    {
        _hooks.Check(condition, message);
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
