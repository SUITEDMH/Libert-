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
        if (J06PanelVisible || _store is null || _player is null)
            return;

        var location = _store.Get<Location>(_habitant);
        if (!location.IsSuccess)
            return;

        var (x, y) = ReadMoveKeys();
        if (x == 0 && y == 0)
        {
            // A released key must not leave a fraction that moves the next tap.
            ResetMovementFraction();
            UpdatePlayerVisual();
            return;
        }

        var position = location.Value.Position;
        var advance = _movementAccumulator.Advance(
            position, x, y, PlayerSpeedUnitsPerSecond * (float)delta);
        _moveFraction = new Vector2(
            (float)advance.Fraction.X, (float)advance.Fraction.Y);

        if (advance.Next is not { } candidate)
        {
            // Less than one whole cell has accumulated. Keep the fraction:
            // resetting it here would prevent movement at high frame rates.
            UpdatePlayerVisual();
            return;
        }

        // One cell at most, whatever the frame took: a slow frame used to compute an
        // arrival several cells away and skip the cells in between, walls included.
        var next = new WorldPosition(
            ClampWorld(candidate.X), ClampWorld(candidate.Y));
        if (next == position)
        {
            // The requested step was clamped at the world boundary.
            ResetMovementFraction();
            UpdatePlayerVisual();
            return;
        }

        if (!TryStepPlayer(next))
        {
            // Do not leave the avatar visually inside a cell that refused entry.
            ResetMovementFraction();
            UpdatePlayerVisual();
        }
    }

    private void ResetMovementFraction()
    {
        _movementAccumulator.Reset();
        _moveFraction = Vector2.Zero;
    }
    /// <summary>One whole-cell step of the player, refused before entry
    /// when the target cell is collision: a blocking zone (the deepest
    /// zone at the point decides) or the stone resting on the ground.
    /// The character never occupies any part of a forbidden cell.</summary>
    private bool TryStepPlayer(WorldPosition next)
    {
        if (_store is null)
            return false;

        var step = PlayerSteps.TryStep(
            _store, _habitant, _stone == default ? (EntityId?)null : _stone, next);
        if (step.IsFailure)
        {
            LogRefusal(next, $"déplacement refusé ({step.Error?.Code}) sur");
            return false;
        }

        switch (step.Value)
        {
            case PlayerStepStatus.Moved:
                _lastRefusedCell = NoCell;
                UpdatePlayerVisual();
                SynchronizeDynamicRegions();
                return true;
            case PlayerStepStatus.Collision:
                SetNotice("Impossible d'y entrer.");
                LogRefusal(next, "déplacement refusé : collision sur");
                return false;
            case PlayerStepStatus.StoneBlocked:
                SetNotice("La pierre bloque le passage.");
                LogRefusal(next, "déplacement refusé : obstacle sur");
                return false;
            default:
                return false;
        }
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
