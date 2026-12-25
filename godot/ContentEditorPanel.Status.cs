using System.Globalization;
using System.Text.Json.Nodes;
using Godot;
using Libert.Content;
using Libert.Core.Results;
using CoreError = Libert.Core.Results.Error;

namespace Libert.Host;

// Saving, cancelling, and what the two lines under the buttons say. Every
// refusal comes out as a sentence, with the technical line kept underneath for
// whoever has to debug it.
public partial class ContentEditorPanel
{
    /// <summary>
    /// The date is staged like the rest: it waits for Enregistrer and travels
    /// with the other changes, so one save writes one coherent version.
    /// </summary>
    private void OnDateTyped(string text)
    {
        if (_filling)
            return;
        _draft.StageDate(text);
        UpdateButtons();
    }

    private void OnTodayPressed()
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _filling = true;
        _dateField.Text = today;
        _filling = false;
        _draft.StageDate(today);
        UpdateButtons();
        Say(Calm, $"Date préparée : {today}. Enregistrez pour l'écrire.");
    }

    private void OnRepairPressed() => OpenForRepair();

    /// <summary>
    /// The save policy of the CLI, here too: a strict save first, and the repair
    /// write only for a document opened to be repaired, never bypassing a write
    /// that failed on the file system.
    /// </summary>
    private bool SaveThroughRepairDoor(Result saved)
    {
        if (_editor is not { IsRepair: true }
            || saved.Error?.Code == "content.save_failed")
            return false;

        var written = _editor.SaveRepair(_documentPath);
        if (written.IsFailure)
        {
            Explain(written.Error);
            return false;
        }

        var explanation = ContentVocabulary.Explain(saved.Error);
        Say(Bad, $"Enregistré, mais le fichier reste refusé : {explanation.Sentence}");
        _statusDetail.Text = explanation.Detail ?? string.Empty;
        _draft.Clear();
        Log("éditeur : écriture de réparation acceptée");
        Refresh();
        return true;
    }

    private void OnSavePressed()
    {
        var saved = ApplyChanges();
        if (saved.IsSuccess)
        {
            _draft.Clear();
            Say(Good, "Enregistré. Le jeu utilisera ces valeurs au prochain démarrage.");
            _statusDetail.Text = string.Empty;
            Log("éditeur : écriture acceptée (règles du catalogue)");
            var selected = _selectedId;
            Refresh();
            RevealSelection(selected);
            return;
        }

        if (SaveThroughRepairDoor(saved))
            return;

        Explain(saved.Error);
        Log($"éditeur refusé : {saved.Error?.Code}");
    }

    private void OnRevertPressed()
    {
        _draft.Clear();
        var selected = _selectedId;
        Refresh();
        RevealSelection(selected);
        Say(Calm, "Changements annulés. Le fichier n'a pas été touché.");
    }

    private void UpdateButtons()
    {
        var dirty = _draft.Count;
        _save.Disabled = dirty == 0;
        _revert.Disabled = dirty == 0;
        _save.Text = dirty > 0
            ? $"Enregistrer ({dirty} changement{(dirty > 1 ? "s" : string.Empty)})"
            : "Enregistrer";
    }

    private void Explain(CoreError? error)
    {
        var explanation = ContentVocabulary.Explain(error);
        Say(Bad, explanation.Sentence);
        _statusDetail.Text = explanation.Detail ?? string.Empty;
    }

    private void Say(Color colour, string sentence)
    {
        _status.Text = sentence;
        _status.AddThemeColorOverride("font_color", colour);
        _statusDetail.Text = string.Empty;
    }
}
