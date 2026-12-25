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
