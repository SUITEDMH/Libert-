using System.Text.Json.Nodes;
using Godot;
using Libert.Content;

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
        var source = ProjectSettings.GlobalizePath(_contentDocumentPath);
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
        var shown = _contentPanel.ShowEntry($"{_eraName}.appearance.outfit_red");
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
            .GlobalizePath(_contentDocumentPath));
        AddChild(_contentPanel);
        return _contentPanel;
    }

    /// <summary>
    /// The two editor hooks, run from _Process. They live here with the rest
    /// of the panel wiring rather than in the middle of the frame logic.
    /// </summary>
    private void RunEditorHooks()
    {
        // --checkpoint-test: use the real session save queue with an isolated
        // database, then prove that the default save and the checkpoint stay distinct.
        if (_checkpointTest && !_checkpointTestDone && _frameCount == 90 && _session is not null)
            _ = RunCheckpointTestAsync();

        // --slots-test: use the real panel and exact-slot resume API on an
        // isolated database, without opening the player's database.
        if (_slotsTest && !_slotsTestStarted && _frameCount == 90 && _session is not null)
            _ = RunSlotSelectionTestAsync();

        // --named-saves-test: exercise the real F5/history panels and host writer
        // on an isolated database, including invalid names and cross-slot refusal.
        if (_namedSavesTest && !_namedSavesTestStarted && _frameCount == 90 && _session is not null)
            _ = RunNamedSavesTestAsync();

        // --resume-test: once the world is up, save it and open a second session
        // on the capture, on a fresh store, then compare what a player would see.
        if (_resumeTest && !_resumeTestDone && _frameCount == 90 && _session is not null)
            _ = RunResumeTestAsync();

        // --j06-deferred-restore-test: schedule a real risky J06 activity,
        // capture its pending queue, restore the isolated SQLite save, and
        // replay the same tick on the restored and paused source sessions.
        if (_j06DeferredRestoreTest && !_j06DeferredRestoreDone
            && _frameCount == 90 && _session is not null)
            _ = RunJ06DeferredRestoreTestAsync();

        // --slots-test: the real panel and the real slot-resume API, on an
        // isolated database, including adversarial cross-slot and corruption cases.
        if (_slotsTest && !_slotsTestStarted && _frameCount == 90 && _session is not null)
            _ = RunSlotSelectionTestAsync();

        // --named-saves-test: the real F5/history panels and host writer on an
        // isolated database, including invalid names and cross-slot refusal.
        if (_namedSavesTest && !_namedSavesTestStarted && _frameCount == 90 && _session is not null)
            _ = RunNamedSavesTestAsync();

        // --soak-test: two isolated sessions run the real host composition for
        // 1000 ticks, with repeated save/stop/restore checkpoints.
        if (_soakTest && !_soakTestStarted && _frameCount == 90 && _session is not null)
            _ = RunSoakTestAsync();

        // --multi-world-test: two isolated worlds use the real host composition,
        // then the coordinator proves that only the selected world advances.
        if (_multiWorldTest && !_multiWorldTestStarted && _frameCount == 90 && _session is not null)
            _ = RunMultiWorldTestAsync();

        // --world-switch-test: drive the real F8 panel and host operations on an
        // isolated database, rather than inferring player UX from the engine hook.
        if (_worldSwitchTest && !_worldSwitchTestStarted && _frameCount == 90 && _session is not null)
            _ = RunWorldSwitchTestAsync();

        // --testament-test: drive the real T panel and the character-module write,
        // then read the exact snapshot from an isolated database.
        if (_testamentTest && !_testamentTestStarted && _frameCount == 90 && _session is not null)
            _ = RunTestamentTestAsync();

        // --editor-shot: the panel opened on a copy, then the engine
        // photographs its own window, so the rendering can be looked at
        // without describing it.
        if (_editorShot && _frameCount == 30)
            OpenEditorForShot();

        if (_editorShot && _frameCount == 60)
            SaveEditorShot();

        // --editor-test: a copy of the document, one staged value,
        // one save through the real rules: the proof runs on the
        // same path a click on Enregistrer takes, minus the repo.
        if (_editorTest && _frameCount == 30)
        {
            var source = ProjectSettings.GlobalizePath(_contentDocumentPath);
            var copy = ProjectSettings.GlobalizePath(
                "user://editor-test.json");
            try
            {
                File.Copy(source, copy, overwrite: true);

                // Add declaration metadata only to the isolated test copy. The
                // shipped document remains untouched and legacy entries remain
                // available for the second assertion below.
                var editor = ContentEditor.Load(File.ReadAllText(copy));
                if (editor.IsFailure)
                    throw new InvalidOperationException(
                        editor.Error?.Message ?? "lecture de la fixture impossible");
                var metadata = JsonNode.Parse("""
                    {
                      "version": 1,
                      "status": "draft",
                      "provenance": {
                        "kind": "fiction",
                        "source": "Fixture Agent B"
                      },
                      "labels": { "fr": "Ère de test" }
                    }
                    """)!.AsObject();
                var tagged = editor.Value.SetMetadata(EraId, metadata);
                var savedFixture = editor.Value.Save(copy);
                if (tagged.IsFailure || savedFixture.IsFailure)
                    throw new InvalidOperationException(
                        "la fixture de métadonnées doit être valide et enregistrable");

                _contentPanel = new ContentEditorPanel(copy);
                AddChild(_contentPanel);
                var opened = _contentPanel.Refresh();
                _hooks.Check(opened, "le panneau doit s'ouvrir sur la copie");
                if (opened)
                {
                    _contentPanel.Show();
                    Log($"éditeur : ouvert sur la copie,"
                        + $" {_contentPanel.EntryCount} entrées");
                }
                else
                {
                    Log("éditeur : ouverture impossible");
                }
            }
            catch (Exception exception)
            {
                _contentPanel = null;
                Log($"éditeur : copie ou ouverture impossible : {exception.Message}");
                _hooks.Check(false, "la copie et le panneau doivent être initialisés");
            }
        }

        if (_editorTest && _frameCount == 45
            && _contentPanel is not null)
        {
            var staged = _contentPanel.StageValue(
                EraId, "wander_speed_per_second", "9");
            Log($"éditeur : valeur9 épinglée = {staged}");
            _hooks.Check(staged, "la valeur doit être épinglée dans le panneau");
        }

        if (_editorTest && _frameCount == 60)
        {
            if (_contentPanel is null)
            {
                _hooks.Check(false, "le panneau doit exister au moment de l'enregistrement");
            }
            else
            {
                var saved = _contentPanel.ApplyChanges();
                Log(saved.IsSuccess
                    ? "éditeur : copie écrite avec les règles"
                    : $"éditeur : refus {saved.Error?.Code}"
                        + $" - {saved.Error?.Message}");
                var copy = ProjectSettings.GlobalizePath(
                    "user://editor-test.json");
                var onDisk = false;
                try
                {
                    onDisk = File.Exists(copy)
                        && File.ReadAllText(copy).Contains("\"value\": 9");
                }
                catch (Exception exception)
                {
                    Log($"éditeur : lecture de la copie impossible : {exception.Message}");
                }
                Log($"éditeur : valeur9 sur le disque = {onDisk}");
                _hooks.Check(saved.IsSuccess, "l'enregistrement doit passer les règles");
                _hooks.Check(onDisk, "la valeur 9 doit être sur le disque après écriture");
                _hooks.Check(
                    _contentPanel.MetadataText.Contains("Fixture Agent B", StringComparison.Ordinal)
                    && _contentPanel.MetadataText.Contains("fr: Ère de test", StringComparison.Ordinal),
                    "le panneau doit afficher la provenance et les labels de la fixture");
                _contentPanel.ShowEntry("prehistoire.item.stone");
                _hooks.Check(
                    _contentPanel.MetadataText.Contains("non déclarées", StringComparison.Ordinal),
                    "une entrée legacy sans métadonnées doit rester explicitement non déclarée");
            }
            Log($"éditeur : {_hooks.Summary()}");
            GetTree().Quit(_hooks.Passed ? 0 : 1);
        }
    }
}
