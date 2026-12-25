using Godot;
using Libert.AI;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.Host;

// Moving the player one cell at a time, and deciding whether a cell can be
// entered. The engine owns the rules; this asks it and reports the refusal.
public partial class Main
{
    /// <summary>The player position the activity must use: the live cube
    /// while the room is open, the store otherwise.</summary>
    private WorldPosition EffectivePlayerPosition()
    {
        if (_room is not null)
            return _room.GetWorldPosition();
        if (_store is not null)
        {
            var location = _store.Get<Location>(_habitant);
            if (location.IsSuccess)
                return location.Value.Position;
        }

        return new WorldPosition(0, 0);
    }
    /// <summary>Chebyshev reach of two whole cells, from the era rules of
    /// the loaded prehistoric document.</summary>
    private bool IsWithinReach(WorldPosition a, WorldPosition b)
        => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= _interactionReach;
    /// <summary>
    /// The keys that ask for a step: WASD, the arrows, and ZQSD because the
    /// developer machine is on an AZERTY layout. Physical keys are read, so
    /// the letter printed on the cap is what counts, not the layout mapping.
    /// </summary>
    private static (int X, int Y) ReadMoveKeys()
    {
        var x = 0;
        if (Input.IsPhysicalKeyPressed(Key.A) || Input.IsPhysicalKeyPressed(Key.Q)
            || Input.IsPhysicalKeyPressed(Key.Left))
            x -= 1;
        if (Input.IsPhysicalKeyPressed(Key.D) || Input.IsPhysicalKeyPressed(Key.Right))
            x += 1;
        var y = 0;
        if (Input.IsPhysicalKeyPressed(Key.W) || Input.IsPhysicalKeyPressed(Key.Z)
            || Input.IsPhysicalKeyPressed(Key.Up))
            y -= 1;
        if (Input.IsPhysicalKeyPressed(Key.S) || Input.IsPhysicalKeyPressed(Key.Down))
            y += 1;
        return (x, y);
    }
    /// <summary>Moves the inhabitant from physical keys (WASD and arrows, plus ZQSD on
    /// AZERTY layouts) and stores the new position in the engine. The view
    /// only mirrors the Location component.
    /// </summary>
    private void MovePlayer(double delta)
    {
        if (_store is null || _player is null)
            return;

        var location = _store.Get<Location>(_habitant);
        if (!location.IsSuccess)
            return;

        var (x, y) = ReadMoveKeys();
        if (x == 0 && y == 0)
            return;

        var length = Mathf.Sqrt(x * x + y * y);
        _moveFraction += new Vector2(x, y) / length
            * (PlayerSpeedUnitsPerSecond * (float)delta);

        var position = location.Value.Position;
        var next = new WorldPosition(
            ClampWorld(position.X + (long)Math.Truncate(_moveFraction.X)),
            ClampWorld(position.Y + (long)Math.Truncate(_moveFraction.Y)));
        _moveFraction.X -= (float)Math.Truncate(_moveFraction.X);
        _moveFraction.Y -= (float)Math.Truncate(_moveFraction.Y);
        if (next == position)
        {
            UpdatePlayerVisual();
            return;
        }

        TryStepPlayer(next);
    }
    /// <summary>One whole-cell step of the player, refused before entry
    /// when the target cell is collision: a blocking zone (the deepest
    /// zone at the point decides) or the stone resting on the ground.
    /// The character never occupies any part of a forbidden cell.</summary>
    private bool TryStepPlayer(WorldPosition next)
    {
        if (_store is null)
            return false;

        var blocked = Zones.IsBlocked(_store, next);
        if (blocked.IsFailure || blocked.Value)
        {
            SetNotice("Impossible d'y entrer.");
            LogRefusal(next, "déplacement refusé : collision sur");
            return false;
        }

        if (!_carried && _stone != default)
        {
            var stone = _store.Get<Location>(_stone);
            if (stone.IsSuccess && stone.Value.Position == next)
            {
                SetNotice("La pierre bloque le passage.");
                LogRefusal(next, "déplacement refusé : obstacle sur");
                return false;
            }
        }

        if (_store.Set(_habitant, new Location(next)).IsSuccess)
        {
            _lastRefusedCell = NoCell;
            UpdatePlayerVisual();
            return true;
        }

        return false;
    }
    /// <summary>
    /// Records one refusal line per refused cell, not one per frame. Holding
    /// a key against a wall used to write sixty lines a second, and every
    /// line rewrites the whole journal file, so the cost grew with the log.
    /// </summary>
    private void LogRefusal(WorldPosition cell, string reason)
    {
        if (_lastRefusedCell == cell)
            return;

        _lastRefusedCell = cell;
        Log($"{reason} ({cell.X}, {cell.Y})");
    }
    private static long ClampWorld(long value)
        => value < WorldMin ? WorldMin : value > WorldMax ? WorldMax : value;
}
