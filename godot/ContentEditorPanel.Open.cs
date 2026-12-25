using System.Text.Json.Nodes;
using Godot;
using Libert.Content;

namespace Libert.Host;

// Opening the document: the strict door, the repair door for a file the catalog
// refuses, and the date the file carries. Nothing here decides what is legal,
// the catalog does that on every save.
public partial class ContentEditorPanel
{
    /// <summary>Re-reads the document and refills the list and the fields.</summary>
    public bool Refresh() => OpenDocument(allowRepair: false);
    /// <summary>
    /// Opens a document the catalog refuses, so it can be repaired: the panel
    /// says what is wrong, lets the values change, and only writes through
    /// SaveRepair, exactly like the CLI's --repair.
    /// </summary>
    public bool OpenForRepair() => OpenDocument(allowRepair: true);
    private bool OpenDocument(bool allowRepair)
    {
        string json;
        try
        {
            json = File.ReadAllText(_documentPath);
        }
        catch (Exception exception)
        {
            Say(Bad, $"Fichier illisible : {exception.Message}");
            return false;
        }

        var loaded = allowRepair
            ? ContentEditor.LoadForRepair(json)
            : ContentEditor.Load(json);
        if (loaded.IsFailure)
        {
            Explain(loaded.Error);
            _repair.Visible = !allowRepair;
            return false;
        }

        _repair.Visible = false;
        ShowLoaded(loaded.Value);
        return true;
    }
    private void ShowLoaded(ContentEditor editor)
    {
        _editor = editor;

        // Read once per opening: it answers "who uses this entry", and a document
        // opened to be repaired has no catalogue to ask, so it stays null.
        var catalog = ContentCatalog.Load(_editor.Serialize());
        _catalog = catalog.IsSuccess ? catalog.Value : null;

        var display = JsonNode.Parse(_editor.Serialize()) as JsonObject;
        _contents = display?["contents"] as JsonArray ?? [];

        var version = display?["version"]?.ToJsonString() ?? "?";
        _subtitle.Text = $"{Path.GetFileName(_documentPath)}"
            + $" · version {version}"
            + (ReadableDate(display?["date"]) is { } date ? $" · {date}" : string.Empty);

        var rawDate = display?["date"]?.GetValue<string>() ?? string.Empty;
        _filling = true;
        _dateField.Text = rawDate;
        _filling = false;

        FillCategories();
        RefreshCreator();
        ApplyFilter();

        if (editor.IsRepair && !editor.Problems.IsEmpty)
        {
            var first = ContentVocabulary.Explain(editor.Problems[0]);
            Say(Bad, $"Ce fichier est refusé : {first.Sentence}");
            _statusDetail.Text = string.Join("\n", editor.Problems
                .Select(problem => ContentVocabulary.Explain(problem).Detail));
        }
        else
        {
            Say(Calm, EntryCount == 1
                ? "1 élément. Choisissez-le, changez ses valeurs, puis Enregistrez."
                : $"{EntryCount} éléments. Choisissez-en un, changez ses valeurs,"
                    + " puis Enregistrez.");
        }

        UpdateButtons();
    }
}
