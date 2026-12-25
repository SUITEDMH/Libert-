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
