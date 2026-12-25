using System.Text.Json.Nodes;
using Godot;
using Libert.Content;
using Libert.Core.Identity;
using CoreError = Libert.Core.Results.Error;

namespace Libert.Host;

/// <summary>
/// Creating an entry from a name, and removing one. Nobody types an identifier:
/// the name is enough, the identifier is built from it and shown before the
/// button is pressed, so what lands in the file is never a surprise.
/// </summary>
public partial class ContentEditorPanel
{
    private readonly VBoxContainer _creator = new() { Visible = false };
    private readonly OptionButton _newCategory = new();
    private readonly LineEdit _newName = new();
    private readonly OptionButton _newEra = new();
    private readonly Label _newId = new();
    private readonly Button _create = new();

    /// <summary>Removal waits for a second press on the same entry.</summary>
    private string? _pendingRemoval;

    private void BuildCreator(Node parent)
    {
        _creator.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _creator.AddThemeConstantOverride("separation", 8);
        parent.AddChild(_creator);

        var title = new Label { Text = "Nouvel élément" };
        title.AddThemeFontSizeOverride("font_size", 17);
        _creator.AddChild(title);

        var explain = new Label
        {
            Text = "Donnez-lui un nom : le reste se remplit tout seul,"
                + " et rien n'est écrit avant Enregistrer.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        explain.AddThemeFontSizeOverride("font_size", 11);
        explain.AddThemeColorOverride("font_color", Quiet);
        _creator.AddChild(explain);

        FieldLine("Catégorie", _newCategory);
        _newCategory.ItemSelected += _ => UpdateCreatorPreview();

        _newName.PlaceholderText = "Bois";
        _newName.TextChanged += _ => UpdateCreatorPreview();
        FieldLine("Nom", _newName);

        FieldLine("Époque", _newEra);

        _newId.AddThemeFontSizeOverride("font_size", 11);
        _newId.AddThemeColorOverride("font_color", Quiet);
        _newId.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _creator.AddChild(_newId);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 8);
        _create.Text = "Créer";
        _create.Pressed += OnCreatePressed;
        buttons.AddChild(_create);
        var cancel = new Button { Text = "Annuler" };
        cancel.Pressed += CloseCreator;
        buttons.AddChild(cancel);
        _creator.AddChild(buttons);
    }

    private void FieldLine(string label, Control field)
    {
        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", 8);
        var name = new Label
        {
            Text = label,
            CustomMinimumSize = new Vector2(168, 0)
        };
        field.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        line.AddChild(name);
        line.AddChild(field);
        _creator.AddChild(line);
    }

    /// <summary>Fills the two lists: the categories of the catalogue, and the eras of the document.</summary>
    private void RefreshCreator()
    {
        if (_creator.GetChildCount() == 0)
            return;

        var chosen = _newCategory.ItemCount > 0
            ? _newCategory.GetItemMetadata(_newCategory.Selected).AsString()
            : "item";

        _newCategory.Clear();
        foreach (var category in Enum.GetValues<ContentCategory>())
        {
            var raw = category.ToString().ToLowerInvariant();
            var at = _newCategory.ItemCount;
            _newCategory.AddItem(ContentVocabulary.CategoryName(raw));
            _newCategory.SetItemMetadata(at, raw);
            if (raw == chosen)
                _newCategory.Select(at);
        }

        _newEra.Clear();
        _newEra.AddItem("Aucune");
        _newEra.SetItemMetadata(0, string.Empty);
        if (_contents is not null)
        {
            foreach (var node in _contents)
            {
                if (node is not JsonObject entry
                    || entry["category"]?.GetValue<string>() != "era")
                    continue;

                var id = entry["id"]?.GetValue<string>() ?? string.Empty;
                var at = _newEra.ItemCount;
                _newEra.AddItem(ContentVocabulary.EntryName(id));
                _newEra.SetItemMetadata(at, id);
            }
        }

        UpdateCreatorPreview();
    }

    private void UpdateCreatorPreview()
    {
        var id = SuggestedId();
        _create.Disabled = id.Length == 0;
        _newId.Text = id.Length == 0
            ? "Tapez un nom pour voir l'identifiant."
            : $"identifiant : {id}";
        _newId.AddThemeColorOverride("font_color", id.Length == 0 ? Quiet : Calm);
    }

    private void OpenCreator()
    {
        _entryView.Visible = false;
        _creator.Visible = true;
        _newName.Text = string.Empty;
        RefreshCreator();
        _newName.GrabFocus();
        Say(Calm, "Nouvel élément : donnez-lui un nom, puis Créer.");
    }

    private void CloseCreator()
    {
        _creator.Visible = false;
        _entryView.Visible = true;
        UpdateButtons();
    }

    private void OnCreatePressed()
    {
        if (_editor is null)
            return;

        var name = _newName.Text.Trim();
        var id = SuggestedId();
        if (id.Length == 0)
        {
            Say(Bad, "Donnez d'abord un nom à cet élément.");
            return;
        }

        var category = _newCategory.GetItemMetadata(_newCategory.Selected).AsString();
        if (!ContentId.TryParse(id, out _))
        {
            Say(Bad, "Ce nom ne donne pas un identifiant valide :"
                + " ajoutez une lettre ou un chiffre.");
            return;
        }

        var era = _newEra.ItemCount > 0
            ? _newEra.GetItemMetadata(_newEra.Selected).AsString()
            : string.Empty;

        // Pending changes go in first: creating an entry must not throw away
        // what was typed before.
        var applied = _draft.ApplyTo(_editor);
        if (applied.IsFailure)
        {
            Explain(applied.Error);
            return;
        }

        var added = _editor.AddEntry(id, category,
            string.IsNullOrEmpty(era) ? null : era,
            ContentEntryDefaults.Parameters(category, name, NextOrder(category)));
        if (added.IsFailure)
        {
            Explain(added.Error);
            return;
        }

        var saved = _editor.Save(_documentPath);
        if (saved.IsFailure)
        {
            Explain(saved.Error);
            return;
        }

        _draft.Clear();
        CloseCreator();
        Refresh();
        RevealSelection(id);
        Say(Good, $"« {ContentVocabulary.EntryName(id, name)} » créé et enregistré.");
        Log($"éditeur : élément créé, {id}");
    }

    /// <summary>
    /// Copies the entry on screen: same parameters, same era, same references,
    /// a new identifier and a name that says it is a copy. Faster than a form
    /// when the new element looks like an existing one.
    /// </summary>
    private void OnDuplicatePressed()
    {
        if (_editor is null || _contents is null || _selectedId is null)
            return;

        var source = _contents
            .OfType<JsonObject>()
            .FirstOrDefault(entry => entry["id"]?.GetValue<string>() == _selectedId);
        if (source is null)
            return;

        var category = source["category"]?.GetValue<string>() ?? "item";
        var era = source["era"]?.GetValue<string>();
        var lastSegment = _selectedId[( _selectedId.LastIndexOf('.') + 1)..];
        var id = ContentEntryDefaults.SuggestId(lastSegment, category, ExistingIds());
        if (id.Length == 0)
        {
            Say(Bad, "Impossible de trouver un identifiant libre pour la copie.");
            return;
        }

        var copiedName = (_entryTitle.Text.Trim() + " 2").Trim();
        var parameters = ContentEntryDefaults.CopiedParameters(
            source["parameters"] as JsonObject, copiedName);

        var applied = _draft.ApplyTo(_editor);
        if (applied.IsFailure)
        {
            Explain(applied.Error);
            return;
        }

        var added = _editor.AddEntry(id, category, era, parameters,
            source["references"]?.DeepClone() as JsonArray);
        if (added.IsFailure)
        {
            Explain(added.Error);
            return;
        }

        var saved = _editor.Save(_documentPath);
        if (saved.IsFailure)
        {
            Explain(saved.Error);
            return;
        }

        _draft.Clear();
        Refresh();
        RevealSelection(id);
        Say(Good, $"« {copiedName} » dupliqué et enregistré.");
        Log($"éditeur : élément dupliqué, {id}");
    }

    private void OnDeletePressed()
    {
        if (_editor is null || _selectedId is null)
            return;

        if (_pendingRemoval != _selectedId)
        {
            _pendingRemoval = _selectedId;
            _delete.Text = "Confirmer";
            Say(Calm, $"Supprimer « {_entryTitle.Text} » ?"
                + " Appuyez sur Confirmer : le fichier sera réécrit sans cet élément.");
            return;
        }

        ForgetPendingRemoval();

        var applied = _draft.ApplyTo(_editor);
        if (applied.IsFailure)
        {
            Explain(applied.Error);
            return;
        }

        var id = _selectedId;
        var removed = _editor.RemoveEntry(id);
        if (removed.IsFailure)
        {
            ExplainRemoval(removed.Error);
            return;
        }

        var saved = _editor.Save(_documentPath);
        if (saved.IsFailure)
        {
            Explain(saved.Error);
            return;
        }

        _draft.Clear();
        _selectedId = null;
        Refresh();
        Say(Good, "Élément supprimé. Enregistré.");
        Log($"éditeur : élément supprimé, {id}");
    }

    private void ForgetPendingRemoval()
    {
        _pendingRemoval = null;
        _delete.Text = "Supprimer";
    }

    /// <summary>The identifier the name would get, against the entries already there.</summary>
    private string SuggestedId()
        => ContentEntryDefaults.SuggestId(
            _newName.Text,
            _newCategory.ItemCount == 0
                ? "item"
                : _newCategory.GetItemMetadata(_newCategory.Selected).AsString(),
            ExistingIds());

    private List<string> ExistingIds()
    {
        var ids = new List<string>();
        if (_contents is null)
            return ids;
        foreach (var node in _contents)
        {
            if (node is JsonObject entry
                && entry["id"]?.GetValue<string>() is { } id)
                ids.Add(id);
        }

        return ids;
    }

    /// <summary>The free place of a new entry in its category's list.</summary>
    private int NextOrder(string category)
    {
        var highest = 0;
        if (_contents is null)
            return 1;
        foreach (var node in _contents)
        {
            if (node is not JsonObject entry
                || entry["category"]?.GetValue<string>() != category)
                continue;
            if (entry["parameters"] is JsonObject parameters
                && parameters["order"] is JsonObject order
                && order["value"] is JsonValue value
                && value.TryGetValue<int>(out var number))
                highest = Math.Max(highest, number);
        }

        return Math.Min(highest + 1, 100);
    }

    private void ExplainRemoval(CoreError? error)
    {
        var explanation = ContentVocabulary.ExplainRemoval(error);
        Say(Bad, explanation.Sentence);
        _statusDetail.Text = explanation.Detail ?? string.Empty;
    }
}
