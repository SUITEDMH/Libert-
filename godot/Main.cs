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
/// </summary>
public partial class Main : Node
{
    private SessionCoordinator? _session;
    private EntityStore? _store;
    private EntityId _habitant;
    private Label? _status;
    private bool _announcedFirstTick;

    public override async void _Ready()
    {
        _status = new Label { Position = new Vector2(16, 16) };
        AddChild(_status);

        _store = new EntityStore();
        var codecs = new ComponentCodecRegistry();
        if (!codecs.Register(new NeedsCodec()).IsSuccess)
        {
            Fail("codec.needs", "Enregistrement du codec des besoins impossible");
            return;
        }

        var scheduler = new SimulationScheduler();
        if (!scheduler.Register(new EntityStoreSystem(_store, codecs)).IsSuccess
            || !scheduler.Register(new NeedsSystem(_store)).IsSuccess)
        {
            Fail("scheduler.register", "Enregistrement des systèmes impossible");
            return;
        }

        _session = new SessionCoordinator(SessionId.New(), scheduler);
        var initialized = await _session.InitializeAsync();
        if (!initialized.IsSuccess)
        {
            Fail(initialized.Error?.Code ?? "session.initialize",
                initialized.Error?.Message ?? "Initialisation de la session impossible");
            return;
        }

        var created = _store.Create();
        if (!created.IsSuccess)
        {
            Fail(created.Error?.Code ?? "entity.create",
                created.Error?.Message ?? "Création de l'habitant impossible");
            return;
        }

        _habitant = created.Value;
        var equipped = _store.Set(_habitant, Needs.Fresh);
        if (!equipped.IsSuccess)
        {
            Fail(equipped.Error?.Code ?? "entity.set",
                equipped.Error?.Message ?? "Équipement de l'habitant impossible");
            return;
        }

        GD.Print($"[Libert] session {_session.Id} initialisée — tick 0");
    }

    public override void _Process(double delta)
    {
        if (_session is null || _status is null || _store is null)
            return;

        if (_session.State != SessionState.Running)
        {
            _status.Text = $"État : {_session.State}"
                + (_session.FailureReason is { } failure
                    ? $"\n{failure.Code} — {failure.Message}"
                    : string.Empty);
            return;
        }

        var update = _session.Update(TimeSpan.FromSeconds(delta));
        if (!update.IsSuccess)
        {
            _status.Text = $"Erreur de tick : {update.Error?.Code}\n{update.Error?.Message}";
            return;
        }

        if (!_announcedFirstTick && _session.LastCompletedTickIndex is not null)
        {
            _announcedFirstTick = true;
            GD.Print($"[Libert] premier tick exécuté (index {_session.LastCompletedTickIndex})");
        }

        var needs = _store.Get<Needs>(_habitant);
        _status.Text =
            "Libert — hôte Godot\n"
            + $"Tick : {_session.LastCompletedTickIndex?.ToString() ?? "—"}\n"
            + $"Horloge : {_session.Clock.CurrentInstant.Ticks} ticks"
            + $" (vitesse {_session.Clock.Speed.Factor}×)\n"
            + (needs.IsSuccess
                ? $"Habitant — faim {needs.Value.Hunger}/100, énergie {needs.Value.Energy}/100"
                : $"Lecture des besoins impossible : {needs.Error?.Code}");
    }

    private void Fail(string code, string message)
    {
        GD.PrintErr($"[Libert] {code} — {message}");
        _status!.Text = $"Échec du démarrage : {code}\n{message}";
        _session = null;
    }
}
