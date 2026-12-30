using Godot;
using Libert.Core.Entities;
using Libert.World;

namespace Libert.Host;

// The view: what the 2D map and the 3D room show of the world, and nothing
// else. Split out of Main.cs on 2026-12-22; the rules stay in the engine, this
// file only mirrors Location components onto nodes.
public partial class Main
{
    /// <summary>The view only mirrors the Location components.</summary>
    private void UpdateNpcVisuals()
    {
        if (_store is null)
            return;

        _visibleNpcs = 0;
        _detailedNpcs = 0;

        // One focus read per frame instead of one per NPC: the player did not
        // move between two iterations of the same loop.
        var focusPoint = _benchmarkFocusPoint
            ?? Interest.FocusPoint(_store, _habitant);
        foreach (var (id, visual) in _npcs)
        {
            var location = _store.Get<Location>(id);
            if (!location.IsSuccess)
            {
                visual.Hide();
                continue;
            }

            var position = location.Value.Position;
            // Culling is a view operation. It never changes the active store or
            // the complete archive used by the dynamic-region streamer.
            if (!PresentationDetailRules.IsVisible(
                    focusPoint, position, _presentationRadiusCells))
            {
                visual.Hide();
                continue;
            }

            var detail = _lodEnabled
                ? PresentationDetailRules.For(
                    focusPoint, position, _detailRadiusCells)
                : PresentationDetail.Detailed;
            visual.Show();
            _visibleNpcs++;
            if (detail == PresentationDetail.Detailed)
                _detailedNpcs++;
            ApplyMapVisual(visual, position, detail);
        }
    }

    private static void ApplyMapVisual(
        ColorRect visual, WorldPosition position, PresentationDetail detail)
    {
        var size = detail == PresentationDetail.Detailed
            ? NpcSquareSize
            : NpcPointSize;
        if (visual.Size != size)
            visual.Size = size;
        visual.Position = MapOrigin + new Vector2(
                position.X * PixelsPerUnit, position.Y * PixelsPerUnit)
            - size / 2;
    }

    /// <summary>Mirrors the wandering NPCs into the open room: green boxes
    /// that follow their Location components, like the stone.</summary>
    private void UpdateRoomNpcs()
    {
        if (_room is null || _store is null)
            return;

        // Only the wanderers standing in the camp belong to the room.
        // Passing every wanderer put green boxes outside the walls, since
        // the plain is far larger than the camp it is shown as.
        // The camp and an independent presentation radius limit this view;
        // they do not change the streamer's simulation selection (ADR-0010).
        // Both tests are constant time per NPC: the camp keeps no sub-zone
        // today, so its rectangle is the deepest zone of anything it contains.
        var focusPoint = _benchmarkFocusPoint ?? _room.GetWorldPosition();
        _visibleNpcPositions.Clear();
        foreach (var (id, _) in _npcs)
        {
            var location = _store.Get<Location>(id);
            if (!location.IsSuccess)
                continue;

            var position = location.Value.Position;
            if (!_campBounds.Contains(position))
                continue;

            if (!PresentationDetailRules.IsVisible(
                    focusPoint, position, _presentationRadiusCells))
                continue;

            _visibleNpcPositions.Add(position);
        }

        _room.SetNpcs(_visibleNpcPositions, _detailRadiusCells, _lodEnabled,
            _benchmarkFocusPoint);
    }

    private void UpdateBushVisuals()
    {
        if (_store is null)
            return;

        _detailedBushes = 0;
        var focusPoint = _benchmarkFocusPoint
            ?? Interest.FocusPoint(_store, _habitant);
        foreach (var (id, visual) in _bushVisuals)
        {
            var location = _store.Get<Location>(id);
            if (location.IsFailure)
            {
                // A frozen resource is archived, not deleted from the view's
                // bookkeeping; it reappears when its region is loaded again.
                visual.Hide();
                continue;
            }

            var position = location.Value.Position;
            if (!PresentationDetailRules.IsVisible(
                    focusPoint, position, _presentationRadiusCells))
            {
                visual.Hide();
                continue;
            }

            var detail = _lodEnabled
                ? PresentationDetailRules.For(
                    focusPoint, position, _detailRadiusCells)
                : PresentationDetail.Detailed;
            visual.Show();
            if (detail == PresentationDetail.Detailed)
                _detailedBushes++;
            ApplyMapVisual(visual, position, detail);
        }
    }

    private void Show2D()
    {
        _background?.Show();
        foreach (var overlay in _overlays)
            overlay.Show();
        UpdateNpcVisuals();
        UpdateBushVisuals();
        if (_store is not null && _stone != default && _store.Contains(_stone))
            _stoneVisual?.Show();
        else
            _stoneVisual?.Hide();
        ShowPlayer();
    }

    private void Hide2D()
    {
        _background?.Hide();
        foreach (var overlay in _overlays)
            overlay.Hide();
        foreach (var (_, visual) in _npcs)
            visual.Hide();
        foreach (var (_, visual) in _bushVisuals)
            visual.Hide();
        _stoneVisual?.Hide();
        HidePlayer();
    }

    /// <summary>Shows the inhabitant in the 2D views: the avatar when the
    /// sprites are there, the placeholder square otherwise.</summary>
    private void ShowPlayer()
    {
        if (_avatar is not null)
        {
            _avatar.Visible = true;
            return;
        }

        _player?.Show();
    }

    /// <summary>Hides the inhabitant in the 2D views, for the room.</summary>
    private void HidePlayer()
    {
        if (_avatar is not null)
        {
            _avatar.Visible = false;
            return;
        }

        _player?.Hide();
    }

    private void UpdatePlayerVisual()
    {
        if (_store is null || _player is null)
            return;

        var location = _store.Get<Location>(_habitant);
        if (!location.IsSuccess)
            return;

        var visual = MapOrigin
            + new Vector2(
                (location.Value.Position.X + _moveFraction.X) * PixelsPerUnit,
                (location.Value.Position.Y + _moveFraction.Y) * PixelsPerUnit);
        _player.Position = visual - _player.Size / 2;
        _avatar?.PlaceAt(visual);
    }

    /// <summary>Keeps the carried stone glued to the player in the store,
    /// then mirrors the store into the2D square and the3D box.</summary>
    private void UpdateStoneState()
    {
        if (_store is null || _stone == default)
            return;

        if (!_store.Contains(_stone))
        {
            _stoneVisual?.Hide();
            _room?.SetStoneVisible(false);
            return;
        }

        if (_room is null)
            _stoneVisual?.Show();
        else
            _stoneVisual?.Hide();
        _room?.SetStoneVisible(true);

        var stone = StoneInteractions.FollowPlayer(
            _store, _habitant, _stone, EffectivePlayerPosition());
        if (stone.IsFailure)
        {
            if (StoneCarried)
                Log($"suivi refusé : {stone.Error?.Code}");
            return;
        }

        var position = stone.Value;
        if (_stoneVisual is not null)
            _stoneVisual.Position = MapOrigin
                + new Vector2(
                    position.X * PixelsPerUnit,
                    position.Y * PixelsPerUnit)
                - new Vector2(6, 6);
        _room?.SetStonePosition(position);
    }
}
