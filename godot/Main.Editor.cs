using Godot;

namespace Libert.Host;

// The in-game content editor: opening it, closing it, and handing it the
// document the project ships. Everything the panel does to the document lives
// in ContentEditorPanel; this file only decides when it appears.
public partial class Main
{
    /// <summary>Opens or closes the in-game content editor on the
    /// document the project ships.</summary>
    private void ToggleContentEditor()
    {
        var panel = EnsureContentPanel();
        if (panel is null)
            return;
        if (panel.Visible)
        {
            panel.Hide();
            Log("éditeur : fermé");
            return;
        }

        if (panel.Refresh())
        {
            panel.Show();
            Log($"éditeur : ouvert, {panel.EntryCount} entrées");
        }
        else
        {
            SetNotice("Document illisible, éditeur fermé");
        }
    }

    /// <summary>
    /// Opens the editor on a copy of the document and picks the richest entry, so
    /// the screenshot shows the colours, their sliders and the swatch.
    /// </summary>
    private void OpenEditorForShot()
    {
        var source = ProjectSettings.GlobalizePath("res://content/prehistoire.json");
        var copy = ProjectSettings.GlobalizePath("user://editor-shot.json");
        try
        {
            File.Copy(source, copy, overwrite: true);
        }
        catch (Exception exception)
        {
            Log($"éditeur : copie impossible : {exception.Message}");
        }

        _contentPanel = new ContentEditorPanel(copy);
        AddChild(_contentPanel);
        if (!_contentPanel.Refresh())
        {
            Log("éditeur : ouverture impossible");
            return;
        }

        _contentPanel.Show();
        var shown = _contentPanel.ShowEntry("prehistoire.appearance.outfit_red");
        Log($"éditeur : ouvert pour la capture, tenue rouge affichée = {shown}");
    }

    /// <summary>Saves the window as it is, from inside the engine.</summary>
    private void SaveEditorShot()
    {
        var image = GetViewport().GetTexture().GetImage();
        var path = ProjectSettings.GlobalizePath("user://editor-panel.png");
        image.SavePng(path);
        Log($"éditeur : capture écrite dans {path}");
    }

    private ContentEditorPanel? EnsureContentPanel()
    {
        if (_contentPanel is not null)
            return _contentPanel;
        _contentPanel = new ContentEditorPanel(ProjectSettings
            .GlobalizePath("res://content/prehistoire.json"));
        AddChild(_contentPanel);
        return _contentPanel;
    }
}
