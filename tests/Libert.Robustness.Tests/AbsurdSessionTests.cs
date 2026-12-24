using Libert.AI;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;

namespace Libert.Robustness.Tests;

/// <summary>
/// Adversarial order against the session state machine: every call in the
/// wrong order, twice, or with absurd time values. The contract: no
/// unexpected exception, every refusal carries an error code, the state
/// stays a defined enum value, and one Update never exceeds the tick cap.
/// </summary>
public sealed class AbsurdSessionTests
{
    [Fact]
    public async Task Update_BeforeInitialize_IsRefused_ThenInitializeWorks()
    {
        var world = new TestWorld(seed: 5ul);

        var early = world.Session.Update(TimeSpan.FromSeconds(1));
        Assert.True(early.IsFailure);
        Assert.False(string.IsNullOrEmpty(early.Error?.Code));

        await world.InitializeAsync();
        Assert.True(world.Session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
    }

    [Fact]
    public async Task Initialize_Twice_KeepsTheSessionUsable()
    {
        var world = new TestWorld(seed: 6ul);
        await world.InitializeAsync();

        // Whatever the second call answers, the session must stay usable.
        _ = await world.Session.InitializeAsync();
        Assert.True(world.Session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.True(Enum.IsDefined(world.Session.State));
    }

    [Fact]
    public async Task Stop_TwiceAndUpdateAfterStop_DoNotThrow()
    {
        var world = new TestWorld(seed: 7ul);
        await world.InitializeAsync();
        Assert.True((await world.Session.StopAsync()).IsSuccess);

        _ = await world.Session.StopAsync();
        var afterStop = world.Session.Update(TimeSpan.FromSeconds(1));
        Assert.True(afterStop.IsFailure);
        Assert.False(string.IsNullOrEmpty(afterStop.Error?.Code));
        Assert.True(Enum.IsDefined(world.Session.State));
    }

    [Fact]
    public async Task PauseResume_BeforeInitialize_DoNotCorruptTheSession()
    {
        var world = new TestWorld(seed: 8ul);

        _ = await world.Session.PauseAsync();
        _ = await world.Session.ResumeAsync();

        await world.InitializeAsync();
        Assert.True(world.Session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
    }

    [Fact]
    public async Task Save_BeforeInitialize_IsRefused()
    {
        var world = new TestWorld(seed: 9ul);

        var save = await world.Session.SaveAsync();

        Assert.True(save.IsFailure);
        Assert.False(string.IsNullOrEmpty(save.Error?.Code));
        Assert.Null(world.Writer.Last);
    }

    [Fact]
    public async Task Pause_ThenSave_ThenRestore_ResumeKeepsRunning()
    {
        var world = new TestWorld(seed: 10ul);
        await world.InitializeAsync();
        var id = world.Store.Create().Value;
        Assert.True(world.Store.Set(id, new Needs(40, 60)).IsSuccess);
        Assert.True(world.Session.Update(TimeSpan.FromSeconds(3)).IsSuccess);
        Assert.True((await world.Session.PauseAsync()).IsSuccess);

        var save = await world.Session.SaveAsync();
        if (save.IsFailure)
        {
            // Saving while paused is refused: that is a valid contract too,
            // as long as the refusal is explicit and the session survives.
            Assert.False(string.IsNullOrEmpty(save.Error?.Code));
            Assert.True((await world.Session.ResumeAsync()).IsSuccess);
            Assert.True(world.Session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
            return;
        }

        Assert.NotNull(world.Writer.Last);
        Assert.True((await world.Session.StopAsync()).IsSuccess);
        await world.RestoreFromLastCaptureAsync();
        Assert.True((await world.Session.ResumeAsync()).IsSuccess);
        Assert.True(world.Session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.True(world.Store.Get<Needs>(id).IsSuccess);
    }

    [Fact]
    public async Task Restore_WithAForeignSessionId_IsRefused()
    {
        var source = new TestWorld(seed: 11ul);
        await source.InitializeAsync();
        Assert.True(source.Session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.True((await source.Session.SaveAsync()).IsSuccess);
        var capture = source.Writer.Last;
        Assert.NotNull(capture);

        var stranger = new TestWorld(seed: 12ul);
        await stranger.InitializeAsync();
        var result = await stranger.Session.InitializeRestoredAsync(capture!);

        // A coordinator bound to another session must not silently adopt a
        // foreign capture.
        Assert.True(result.IsFailure);
        Assert.False(string.IsNullOrEmpty(result.Error?.Code));
    }

    [Fact]
    public async Task Restore_TheSameCaptureTwice_BothWorldsCoherent()
    {
        var source = new TestWorld(seed: 13ul);
        await source.InitializeAsync();
        var id = source.Store.Create().Value;
        Assert.True(source.Store.Set(id, new Needs(70, 30)).IsSuccess);
        Assert.True(source.Session.Update(TimeSpan.FromSeconds(2)).IsSuccess);
        Assert.True((await source.Session.SaveAsync()).IsSuccess);
        var capture = source.Writer.Last;
        Assert.NotNull(capture);

        foreach (var seed in new ulong[] { 14ul, 15ul })
        {
            var target = new TestWorld(seed: seed);
            await target.InitializeAsync();
            target.Writer.Last = capture;
            await target.Session.StopAsync();

            // The restore helper rebuilds the session around the capture's
            // own id and seed, then rebinds this world onto it.
            await target.RestoreFromLastCaptureAsync();

            // The capture holds the needs as they were when the source
            // saved, two simulated seconds after the explicit set.
            Assert.Equal(source.Store.Count, target.Store.Count);
            Assert.Equal(
                source.Store.Get<Needs>(id).Value,
                target.Store.Get<Needs>(id).Value);
            Assert.True((await target.Session.ResumeAsync()).IsSuccess);
            Assert.True(target.Session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        }
    }

    [Fact]
    public async Task ConcurrentUpdatePauseSave_TheSessionStaysCoherent()
    {
        var world = new TestWorld(seed: 77ul);
        await world.InitializeAsync();
        for (var i = 0; i < 500; i++)
        {
            var id = world.Store.Create().Value;
            Assert.True(world.Store.Set(
                id, new Needs(i % 101, (i * 3) % 101)).IsSuccess);
        }

        using var cts = new CancellationTokenSource();
        var updater = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                // Refusals while paused are fine: exceptions are not.
                _ = world.Session.Update(TimeSpan.FromMilliseconds(16));
            }
        });

        // Another thread hammers the lifecycle while ticks are running:
        // pause, save, resume, over and over, then let it settle.
        for (var round = 0; round < 50; round++)
        {
            _ = await world.Session.PauseAsync();
            _ = await world.Session.SaveAsync();
            _ = await world.Session.ResumeAsync();
            await Task.Delay(1);
        }

        cts.Cancel();
        await updater;

        Assert.True(Enum.IsDefined(world.Session.State));
        Assert.Equal(500, world.Store.Count);
        Assert.Equal(500, world.Store.With<Needs>().Length);
        Assert.True((await world.Session.SaveAsync()).IsSuccess);
        Assert.NotNull(world.Writer.Last);
    }

    [Fact]
    public void NegativeSpeed_ThrowsAtConstruction_PositiveHugeIsAccepted()
    {
        Assert.ThrowsAny<ArgumentException>(
            () => new SimulationSpeed(-1m));
        Assert.ThrowsAny<ArgumentException>(
            () => new SimulationSpeed(decimal.MinValue));

        var huge = new SimulationSpeed(1_000_000_000m);
        Assert.Equal(1_000_000_000m, huge.Factor);
    }

    [Fact]
    public async Task OneUpdate_NeverExceedsTheTickCap_WhateverTheTime()
    {
        var world = new TestWorld(seed: 16ul);
        await world.InitializeAsync();
        var before = world.Session.LastCompletedTickIndex ?? -1;

        var absurd = world.Session.Update(TimeSpan.FromDays(365 * 10));
        Assert.True(absurd.IsSuccess);
        var after = world.Session.LastCompletedTickIndex ?? -1;

        // The loop options cap ticks per update: ten years of elapsed time
        // must not become ten years of ticks in one call.
        Assert.True(after - before <= 100,
            $"{after - before} ticks en un seul Update");

        Assert.True(world.Session.Update(TimeSpan.Zero).IsSuccess);
        Assert.True(Enum.IsDefined(world.Session.State));
    }
}
