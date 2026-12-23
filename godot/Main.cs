using Godot;
using Libert.AI;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;

namespace Libert.Host;

/// <summary>
/// Minimal Godot host: starts a Libert session, feeds it wall-clock time every
/// frame, and shows the live tick and one inhabitant's needs on screen.
/// Every step is journaled to user://libert-host.log so a black screen can be
/// diagnosed from the log alone.
/// </summary>
public partial class Main : Control
{
    private SessionCoordinator? _session;
    private EntityStore? _store;
    private EntityId _habitant;
    private Label? _status;
    private bool _announcedFirstTick;
    private bool _journaledFirstFrame;
    private readonly List<string> _log = [];

    public override void _Ready()
    {
        // The Status label is declared in the scene, so the window shows
        // something even if this script never runs. The root must be a
        // Control (a CanvasItem): a Label under a plain Node is never drawn.
        _status = GetNodeOrNull<Label>("Status");
        if (_status is null)
        {
            _status = new Label
            {
                Position = new Vector2(16, 16),
                MouseFilter = MouseFilterEnum.Ignore
            };
            _status.AddThemeFontSizeOverride("font_size", 20);
            _status.AddThemeColorOverride("font_color", Colors.White);
            AddChild(_status);
        }

        // Distinct from the scene default: if this text is on screen, the
        // script ran. If the scene default is still shown, the assembly is
        // stale and Godot has not rebuilt it.
        _status.Text = "Script chargé - démarrage…";
        Log("hôte démarré");
        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            _store = new EntityStore();
            var codecs = new ComponentCodecRegistry();
            if (!codecs.Register(new NeedsCodec()).IsSuccess)
                throw new InvalidOperationException("Enregistrement du codec des besoins impossible");

            var scheduler = new SimulationScheduler();
            if (!scheduler.Register(new EntityStoreSystem(_store, codecs)).IsSuccess
                || !scheduler.Register(new NeedsSystem(_store)).IsSuccess)
                throw new InvalidOperationException("Enregistrement des systèmes impossible");

            _session = new SessionCoordinator(SessionId.New(), scheduler);
            Log("initialisation de la session…");
            var initialized = await _session.InitializeAsync();
            if (!initialized.IsSuccess)
                throw new InvalidOperationException(
                    $"Initialisation impossible : {initialized.Error?.Code} - {initialized.Error?.Message}");

            var created = _store.Create();
            if (!created.IsSuccess)
                throw new InvalidOperationException(
                    $"Création de l'habitant impossible : {created.Error?.Code} - {created.Error?.Message}");

            _habitant = created.Value;
            var equipped = _store.Set(_habitant, Needs.Fresh);
            if (!equipped.IsSuccess)
                throw new InvalidOperationException(
                    $"Équipement de l'habitant impossible : {equipped.Error?.Code} - {equipped.Error?.Message}");

            Log($"session {_session.Id} initialisée - tick 0");
        }
        catch (Exception exception)
        {
            Log($"échec du démarrage : {exception}");
            GD.PrintErr($"[Libert] échec du démarrage : {exception}");
            _session = null;
            _status!.Text = $"Échec du démarrage :\n{exception.Message}";
        }
    }

    public override void _Process(double delta)
    {
        if (_session is null || _status is null || _store is null)
            return;

        if (!_journaledFirstFrame)
        {
            _journaledFirstFrame = true;
            Log("premier passage de _Process");
        }

        if (_session.State != SessionState.Running)
        {
            _status.Text = $"État : {_session.State}"
                + (_session.FailureReason is { } failure
                    ? $"\n{failure.Code} - {failure.Message}"
                    : string.Empty);
            return;
        }

        try
        {
            var update = _session.Update(TimeSpan.FromSeconds(delta));
            if (!update.IsSuccess)
            {
                Log($"erreur de tick : {update.Error?.Code} - {update.Error?.Message}");
                _status.Text = $"Erreur de tick : {update.Error?.Code}\n{update.Error?.Message}";
                return;
            }

            if (!_announcedFirstTick && _session.LastCompletedTickIndex is not null)
            {
                _announcedFirstTick = true;
                Log($"premier tick exécuté (index {_session.LastCompletedTickIndex})");
            }

            var needs = _store.Get<Needs>(_habitant);
            _status.Text =
                "Libert - hôte Godot\n"
                + $"Tick : {_session.LastCompletedTickIndex?.ToString() ?? "-"}\n"
                + $"Horloge : {_session.Clock.CurrentInstant.Ticks} ticks"
                + $" (vitesse {_session.Clock.Speed.Factor}×)\n"
                + (needs.IsSuccess
                    ? $"Habitant - faim {needs.Value.Hunger}/100, énergie {needs.Value.Energy}/100"
                    : $"Lecture des besoins impossible : {needs.Error?.Code}");
        }
        catch (Exception exception)
        {
            Log($"erreur de boucle : {exception}");
            GD.PrintErr($"[Libert] erreur de boucle : {exception}");
            _session = null;
            _status.Text = $"Erreur de boucle :\n{exception.Message}";
        }
    }

    private void Log(string line)
    {
        var entry = $"{DateTimeOffset.Now:O} {line}";
        GD.Print($"[Libert] {line}");
        _log.Add(entry);
        try
        {
            using var file = Godot.FileAccess.Open(
                "user://libert-host.log", Godot.FileAccess.ModeFlags.Write);
            if (file is null)
            {
                GD.PrintErr($"[Libert] journal impossible (erreur {Godot.FileAccess.GetOpenError()})");
                return;
            }

            foreach (var existing in _log)
                file.StoreLine(existing);
        }
        catch (Exception exception)
        {
            GD.PrintErr($"[Libert] journal indisponible : {exception.Message}");
        }
    }
}
