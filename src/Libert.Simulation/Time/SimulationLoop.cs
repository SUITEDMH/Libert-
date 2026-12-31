using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Time;

/// <summary>
/// Converts host elapsed time into fixed simulation ticks while preserving
/// all pending time when per-update work limits are reached.
/// </summary>
internal sealed class SimulationLoop
{
    private readonly SessionId _sessionId;
    private readonly SimulationClock _clock;
    private readonly IMonotonicTimeSource _timeSource;
    private readonly SimulationLoopOptions _options;
    private readonly SimulationSpeedMeter _speedMeter;
    private SimulationSpeed _measuredSpeed;
    private long _nextTickIndex;

    public long NextTickIndex => _nextTickIndex;
    public long? LastCompletedTickIndex => _nextTickIndex == 0 ? null : _nextTickIndex - 1;

    /// <summary>
    /// Sets the index the next tick will receive, from a capture taken before this
    /// loop ran any tick. It refuses to move the index of a loop that already runs.
    /// </summary>
    internal void RestoreTickIndex(long nextTickIndex)
    {
        if (nextTickIndex < 0)
            throw new ArgumentOutOfRangeException(
                nameof(nextTickIndex), "The tick index cannot be negative.");
        if (_nextTickIndex != 0 && _nextTickIndex != nextTickIndex)
            throw new InvalidOperationException(
                "A loop that has already run ticks cannot move to a different index.");

        _nextTickIndex = nextTickIndex;
    }

    public SimulationLoop(
        SessionId sessionId,
        SimulationClock clock,
        SimulationLoopOptions? options = null,
        IMonotonicTimeSource? timeSource = null,
        long initialTickIndex = 0)
    {
        if (sessionId.IsEmpty)
            throw new ArgumentException("A non-empty session ID is required.", nameof(sessionId));
        if (initialTickIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(initialTickIndex));

        _sessionId = sessionId;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _options = options ?? new SimulationLoopOptions();
        _timeSource = timeSource ?? new StopwatchTimeSource();
        _speedMeter = new SimulationSpeedMeter(KeptUpTicks);
        _measuredSpeed = clock.Speed;
        _nextTickIndex = initialTickIndex;
    }

    /// <summary>
    /// Simulated time that is up to date. Less than one step pending is not a delay,
    /// because that tick is not due yet. Once a tick is late, only completed ones count.
    /// </summary>
    private decimal KeptUpTicks
        => _clock.CurrentInstant.Ticks + (_clock.CanCompleteTick
            ? 0m
            : _clock.PendingDuration.Ticks + _clock.PendingFractionalTicks);

    /// <summary>
    /// Adds elapsed host time and executes complete ticks until either work
    /// limit is reached. A failed tick is not committed and stops this update.
    /// <paramref name="canContinue"/> is asked before each tick; when it returns
    /// false, the update ends normally and the remaining time stays pending.
    /// <paramref name="onTickCompleted"/> is called after each completed tick, once
    /// the clock and the tick index have moved.
    /// </summary>
    public Result<SimulationLoopUpdateResult> Update(
        TimeSpan elapsed,
        Func<SimulationStepContext, Result> executeTick,
        Func<bool>? canContinue = null,
        Action? onTickCompleted = null)
    {
        ArgumentNullException.ThrowIfNull(executeTick);

        if (_clock.Speed != _measuredSpeed)
        {
            _measuredSpeed = _clock.Speed;
            _speedMeter.Restart();
        }

        var startTimestamp = _timeSource.GetTimestamp();
        try
        {
            _clock.Accumulate(elapsed);
        }
        catch (OverflowException exception)
        {
            return Result<SimulationLoopUpdateResult>.Failure(Error.FromException(
                "simulation_loop.time_overflow",
                "The simulation clock cannot accept the elapsed duration",
                ErrorSeverity.Critical, exception));
        }

        var ticksExecuted = 0;
        var timeBudgetReached = false;
        var tickLimitReached = false;

        while (_clock.CanCompleteTick && _clock.Speed.Factor > 0m
            && canContinue?.Invoke() != false)
        {
            var elapsedWork = _timeSource.GetElapsedTime(
                startTimestamp, _timeSource.GetTimestamp());
            if (elapsedWork < TimeSpan.Zero)
                throw new InvalidOperationException(
                    "The monotonic time source returned a negative elapsed duration.");

            if (elapsedWork >= _options.MaxUpdateDuration)
            {
                timeBudgetReached = true;
                break;
            }

            if (ticksExecuted >= _options.MaxTicksPerUpdate)
            {
                tickLimitReached = true;
                break;
            }

            long nextTickIndex;
            try
            {
                nextTickIndex = checked(_nextTickIndex + 1);
            }
            catch (OverflowException exception)
            {
                return Result<SimulationLoopUpdateResult>.Failure(Error.FromException(
                    "simulation_loop.tick_index_overflow",
                    "The next simulation tick index exceeds the supported range",
                    ErrorSeverity.Critical, exception));
            }
            var context = new SimulationStepContext(
                _sessionId,
                _nextTickIndex,
                _clock.CurrentInstant,
                _clock.Step);

            Result execution;
            try
            {
                execution = executeTick(context);
            }
            catch (Exception exception)
            {
                return Result<SimulationLoopUpdateResult>.Failure(Error.FromException(
                    "simulation_loop.tick_exception",
                    "Tick execution threw unexpectedly", ErrorSeverity.Critical, exception));
            }

            if (!execution.IsSuccess)
            {
                var error = execution.Error
                    ?? new Error("simulation_loop.tick_failed",
                        "A simulation tick did not complete successfully.",
                        ErrorSeverity.Critical);
                return Result<SimulationLoopUpdateResult>.Failure(error);
            }

            if (!_clock.TryCompleteTick(out _))
                throw new InvalidOperationException(
                    "The simulation clock lost a pending tick during execution.");

            ticksExecuted++;
            _nextTickIndex = nextTickIndex;
            onTickCompleted?.Invoke();
        }

        var totalElapsed = _timeSource.GetElapsedTime(
            startTimestamp, _timeSource.GetTimestamp());
        if (totalElapsed < TimeSpan.Zero)
            throw new InvalidOperationException(
                "The monotonic time source returned a negative elapsed duration.");

        var isBehind = _clock.CanCompleteTick;
        if (isBehind && ticksExecuted >= _options.MaxTicksPerUpdate)
            tickLimitReached = true;
        if (totalElapsed >= _options.MaxUpdateDuration)
            timeBudgetReached = true;
        _speedMeter.Record(elapsed, KeptUpTicks);

        return Result<SimulationLoopUpdateResult>.Success(
            new SimulationLoopUpdateResult(
                ticksExecuted,
                _clock.PendingDuration,
                isBehind,
                tickLimitReached,
                timeBudgetReached,
                totalElapsed,
                _clock.Speed,
                _speedMeter.Factor));
    }
}
