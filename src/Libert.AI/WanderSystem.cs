using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Randomness;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.AI;

/// <summary>
/// The first measurable NPC behaviour: every tick, each character carrying a
/// <see cref="Walker"/> walks toward its target at its own speed, and on
/// arrival draws the next one anywhere inside the deepest zone containing
/// it. The draws come from the session stream named after the system, so the
/// same seed replays the same paths (SES-007); the stream is resolved
/// through the randomness on every run, which keeps a restored session on
/// its restored state instead of an object grabbed at composition time and
/// left behind by the restore. Movement lands on whole world units: whole
/// steps are integer, the one square root only picks the direction, and a
/// step too small to register still creeps one unit along the dominant axis
/// rather than freezing. A walker without a location is a composition bug
/// and fails the system loudly; a character outside every zone simply keeps
/// its current target and stops when it reaches it.
/// </summary>
public sealed class WanderSystem : ISimulationSystem
{
    /// <summary>
    /// Upper bound of whole units one run may advance, applied after the
    /// arrival check. Only a speed set straight on the store, bypassing the
    /// codec, can reach it; it keeps the direction math inside a long.
    /// </summary>
    private const long MaxWalkPerRun = 1_000_000_000L;

    private readonly EntityStore _store;
    private readonly SimulationRandomness _randomness;

    private readonly EntityId? _focus;
    private readonly Func<EntityId?>? _focusProvider;
    private readonly long _radiusCells;

    /// <summary>
    /// With a focus and a radius, walkers outside the area freeze: they
    /// are neither moved nor re-targeted until the focus comes back
    /// (ARCH-007 §3.3). The defaults simulate everyone, which keeps the
    /// rule explicit for tests and small fixtures. A focus provider is resolved
    /// on every run, so a host can supply the player after creating or restoring
    /// it instead of freezing an empty id at composition time.
    /// </summary>
    public WanderSystem(
        EntityStore store, SimulationRandomness randomness,
        EntityId? focus = null, long radiusCells = long.MaxValue,
        Func<EntityId?>? focusProvider = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(randomness);
        if (focus is not null && focusProvider is not null)
            throw new ArgumentException(
                "Choose either a fixed focus or a focus provider, not both.",
                nameof(focusProvider));
        _store = store;
        _randomness = randomness;
        _focus = focus;
        _focusProvider = focusProvider;
        _radiusCells = radiusCells;
    }

    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse("ai.wander"),
        contractVersion: 1,
        SimulationPhase.ScheduledSystems,
        SystemPriority.Normal,
        interval: SimulationDuration.Zero);

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public SystemExecutionResult Execute(in SimulationStepContext context)
    {
        var random = _randomness.ForSystem(Descriptor.Id);

        // Read once per tick: the focus is the same for every walker, and the
        // per-walker read turned one component lookup into one per entity.
        var focusPoint = Interest.FocusPoint(
            _store, _focusProvider?.Invoke() ?? _focus);

        // Same idea for the hierarchy: asking the store per step allocated an
        // ancestor set per candidate zone, for every walker, on every step
        // (ARCH-007 §3.3). A refused hierarchy keeps the old per-step path, so
        // the behaviour on a broken save is the one it always had.
        var zoneIndex = ZoneIndex.Read(_store);

        foreach (var id in _store.With<Walker>())
        {
            var walker = _store.Get<Walker>(id);
            if (walker.IsFailure)
                return SystemExecutionResult.Failed(walker.Error!);

            var location = _store.Get<Location>(id);
            if (location.IsFailure)
                return SystemExecutionResult.Failed(location.Error?.Code
                    == "entity.component_missing"
                    ? new Error("ai.walker_without_location",
                        $"Entity '{id}' carries a walker but no location.",
                        ErrorSeverity.Error)
                    : location.Error!);

            var position = location.Value.Position;

            // Out of the focus area: frozen this run, no step and no new
            // goal, exactly like a zone the player cannot see yet.
            if (focusPoint is { } focus
                && !Interest.IsNear(focus, position, _radiusCells))
                continue;

            var target = walker.Value.Target;
            var speed = walker.Value.SpeedPerSecond;
            var carry = walker.Value.CarryUnitTicks;
            var walkerChanged = false;

            // Already there: draw the next goal before walking on. No zone
            // means no new goal, and the character stays where it stands.
            if (position == target)
            {
                var drawn = DrawTarget(random, position, zoneIndex);
                if (drawn.IsFailure)
                {
                    if (drawn.Error?.Code != "world.no_zone")
                        return SystemExecutionResult.Failed(drawn.Error!);
                }
                else
                {
                    target = drawn.Value;
                    carry = 0;
                    walkerChanged = true;
                }
            }

            if (position != target)
            {
                var walked = Walk(
                    position, target, speed, carry, context.Delta);
                if (walked.IsFailure)
                    return SystemExecutionResult.Failed(walked.Error!);

                Result<bool> blocked;
                if (walked.Value.Position == position)
                {
                    blocked = Result<bool>.Success(false);
                }
                else if (zoneIndex.IsSuccess)
                {
                    blocked = Result<bool>.Success(
                        zoneIndex.Value.IsBlocked(walked.Value.Position));
                }
                else
                {
                    blocked = Zones.IsBlocked(_store, walked.Value.Position);
                }

                if (blocked.IsFailure || blocked.Value)
                {
                    // A step into a collision zone (or an unreadable
                    // hierarchy) never lands: the walker stays where it
                    // stands and draws another goal instead of entering.
                    var drawn = DrawTarget(random, position, zoneIndex);
                    if (drawn.IsFailure)
                    {
                        if (drawn.Error?.Code != "world.no_zone")
                            return SystemExecutionResult.Failed(drawn.Error!);
                    }
                    else
                    {
                        target = drawn.Value;
                        carry = 0;
                        walkerChanged = true;
                    }
                }
                else
                {
                    if (walked.Value.Position != position)
                    {
                        var moved = _store.Set(
                            id, new Location(walked.Value.Position));
                        if (moved.IsFailure)
                            return SystemExecutionResult.Failed(moved.Error!);
                        position = walked.Value.Position;
                    }

                    if (walked.Value.Carry != carry)
                    {
                        carry = walked.Value.Carry;
                        walkerChanged = true;
                    }

                    // Landed exactly on the goal: draw the next one now, so no
                    // run is spent standing still on purpose.
                    if (walked.Value.Arrived)
                    {
                        var drawn = DrawTarget(random, position, zoneIndex);
                        if (drawn.IsFailure)
                        {
                            if (drawn.Error?.Code != "world.no_zone")
                                return SystemExecutionResult.Failed(drawn.Error!);
                        }
                        else
                        {
                            target = drawn.Value;
                            carry = 0;
                            walkerChanged = true;
                        }
                    }
                }
            }

            if (walkerChanged)
            {
                var stored = _store.Set(id, new Walker(target, speed, carry));
                if (stored.IsFailure)
                    return SystemExecutionResult.Failed(stored.Error!);
            }
        }

        return SystemExecutionResult.Completed();
    }

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    /// <summary>
    /// Advances one walker by the whole units it earned since its last run.
    /// The earned distance is carried in unit-ticks so a sub-second session
    /// step keeps its fraction instead of rounding every run to nothing.
    /// </summary>
    private static Result<WalkResult> Walk(
        WorldPosition position,
        WorldPosition target,
        long speed,
        long carry,
        SimulationDuration delta)
    {
        var earned = (Int128)carry + (Int128)speed * delta.Ticks;
        var steps = earned / TimeSpan.TicksPerSecond;
        var rest = (long)(earned % TimeSpan.TicksPerSecond);
        if (steps <= 0)
            return Result<WalkResult>.Success(
                new(position, rest, Arrived: false));

        var dx = (double)target.X - position.X;
        var dy = (double)target.Y - position.Y;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        if (distance <= (double)steps)
            return Result<WalkResult>.Success(
                new(target, 0, Arrived: true));

        if (steps > MaxWalkPerRun)
            steps = MaxWalkPerRun;

        // At most the earned steps along the straight line: the division
        // cannot overshoot because the steps are shorter than the distance.
        var moveX = (long)(dx * (double)steps / distance);
        var moveY = (long)(dy * (double)steps / distance);
        if (moveX == 0 && moveY == 0)
        {
            // A shallow line truncates to nothing: creep one unit toward the
            // dominant axis instead of freezing in place.
            if (Math.Abs(dx) >= Math.Abs(dy))
                moveX = dx < 0 ? -1 : 1;
            else
                moveY = dy < 0 ? -1 : 1;
        }

        return Result<WalkResult>.Success(new(
            new WorldPosition(position.X + moveX, position.Y + moveY),
            rest,
            Arrived: false));
    }

    /// <summary>
    /// A fresh point inside the deepest zone containing <paramref name="position"/>.
    /// `world.no_zone` is a normal outcome outside every zone, not a failure
    /// of the system; anything else is reported to the caller.
    /// </summary>
    private Result<WorldPosition> DrawTarget(
        SimulationRandomStream random, WorldPosition position,
        Result<ZoneIndex> zoneIndex)
    {
        EntityId zoneId;
        if (zoneIndex.IsSuccess)
        {
            var found = zoneIndex.Value.DeepestAt(position);
            if (found is null)
                return Result<WorldPosition>.Failure(new Error(
                    "world.no_zone",
                    $"No zone contains ({position.X}, {position.Y}).",
                    ErrorSeverity.Error));
            zoneId = found.Value;
        }
        else
        {
            // A refused snapshot keeps the original per-point path, including
            // its precise broken-hierarchy behaviour on a tampered save.
            var zone = Zones.At(_store, position);
            if (zone.IsFailure)
                return Result<WorldPosition>.Failure(zone.Error!);
            zoneId = zone.Value;
        }

        var bounds = _store.Get<Zone>(zoneId);
        if (bounds.IsFailure)
            return Result<WorldPosition>.Failure(bounds.Error!);

        var area = bounds.Value.Bounds;
        return Result<WorldPosition>.Success(new WorldPosition(
            NextLong(random, area.MinX, area.MaxX),
            NextLong(random, area.MinY, area.MaxY)));
    }

    /// <summary>
    /// Uniform point in [minInclusive, maxInclusive], rejection-sampled like
    /// the streams' own integers. The unsigned wrap keeps the result inside
    /// the range even when the bounds cross zero and span more than half of
    /// the long domain.
    /// </summary>
    private static long NextLong(
        SimulationRandomStream random, long minInclusive, long maxInclusive)
    {
        if (minInclusive >= maxInclusive)
            return minInclusive;

        var range = (ulong)maxInclusive - (ulong)minInclusive + 1;
        if (range == 0)
            return unchecked((long)random.NextUInt64());

        var threshold = (0UL - range) % range;
        ulong value;
        do
        {
            value = random.NextUInt64();
        }
        while (value < threshold);

        return unchecked((long)((ulong)minInclusive + value % range));
    }

    private readonly record struct WalkResult(
        WorldPosition Position, long Carry, bool Arrived);
}
