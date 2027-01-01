using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Robustness.Tests;

/// <summary>
/// Adversarial and randomized checks for the pure deferred-effect contracts.
/// No Godot host, queue, persistence or automatic registration is involved.
/// </summary>
public sealed class DeferredActivityEffectAdversarialTests
{
    [Fact]
    public void Selection_IsDeterministicAcrossPermutationsAndRejectsDuplicates()
    {
        var effects = Enumerable.Range(0, 24)
            .Select(index => Effect(
                id: index + 1,
                context: Context(0),
                dueAt: new SimulationInstant(index % 7 * 10)))
            .ToArray();
        var expected = effects
            .Where(effect => effect.DueAt.Ticks <= 50)
            .OrderBy(effect => effect.DueAt.Ticks)
            .ThenBy(effect => effect.Id.Value)
            .Select(effect => effect.Id)
            .ToArray();
        var random = new Random(1234);

        for (var iteration = 0; iteration < 100; iteration++)
        {
            var shuffled = effects.ToArray();
            Shuffle(shuffled, random);
            var before = shuffled.Select(effect => effect.Id).ToArray();

            var selected = DeferredActivityEffectSchedule.GetDue(
                shuffled, new SimulationInstant(50));

            Assert.True(selected.IsSuccess, $"permutation {iteration}");
            Assert.Equal(expected, selected.Value.Select(effect => effect.Id).ToArray());
            Assert.Equal(before, shuffled.Select(effect => effect.Id).ToArray());

            var withDuplicate = shuffled.Concat(new[] { shuffled[0] }).ToArray();
            var duplicateInputBefore = withDuplicate.Select(effect => effect.Id).ToArray();
            var duplicate = DeferredActivityEffectSchedule.GetDue(
                withDuplicate, new SimulationInstant(50));
            Assert.True(duplicate.IsFailure, $"duplicate permutation {iteration}");
            Assert.Equal("activity.effect_duplicate_id", duplicate.Error?.Code);
            Assert.Equal(duplicateInputBefore,
                withDuplicate.Select(effect => effect.Id).ToArray());
        }
    }

    [Fact]
    public void BugHunter_RandomizedRefusalsDoNotMutateOrExecute()
    {
        var random = new Random(5678);

        for (var iteration = 0; iteration < 500; iteration++)
        {
            var context = Context(10 + random.Next(0, 100));
            var dueTicks = context.Instant.Ticks + random.Next(0, 20);
            var effect = Effect(
                id: iteration + 1,
                context: context,
                dueAt: new SimulationInstant(dueTicks));
            var store = new EntityStore();
            var applier = new MutatingApplier(store);

            var beforeDue = DeferredActivityEffectApplication.Apply(
                effect, new SimulationInstant(dueTicks - 1), applier);
            Assert.Equal(ActivityResultStatus.Refused, beforeDue.Status);
            Assert.Equal("activity.effect_not_due", beforeDue.Error?.Code);
            Assert.Equal(0, applier.Calls);
            Assert.Equal(0, store.Count);

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var cancelled = DeferredActivityEffectApplication.Apply(
                effect, new SimulationInstant(dueTicks), applier, cancellation.Token);
            Assert.Equal(ActivityResultStatus.Refused, cancelled.Status);
            Assert.Equal("activity.effect_cancelled", cancelled.Error?.Code);
            Assert.Equal(0, applier.Calls);
            Assert.Equal(0, store.Count);

            var duplicate = DeferredActivityEffectSchedule.GetDue(
                new[] { effect, effect }, new SimulationInstant(dueTicks));
            Assert.True(duplicate.IsFailure, $"bug hunter iteration {iteration}");
            Assert.Equal("activity.effect_duplicate_id", duplicate.Error?.Code);

            var negativeDelay = DeferredActivityEffectSchedule.DueAt(
                context, new SimulationDuration(-1));
            Assert.True(negativeDelay.IsFailure);
            Assert.Equal("activity.effect_invalid_delay", negativeDelay.Error?.Code);

            var overflow = DeferredActivityEffectSchedule.DueAt(
                Context(long.MaxValue), new SimulationDuration(1));
            Assert.True(overflow.IsFailure);
            Assert.Equal("activity.effect_deadline_overflow", overflow.Error?.Code);
        }
    }

    private static ActivityContext Context(long instant)
        => new(
            new ActivityDefinition(ContentId.Parse("activity.probe"), 1),
            SessionId.New(), EntityId.New(), new SimulationInstant(instant));

    private static DeferredActivityEffect Effect(
        int id,
        ActivityContext context,
        SimulationInstant dueAt)
        => new(
            Id(id), 1, context, dueAt, new Guid(id, 0, 0, new byte[8]),
            ContentId.Parse("effect.probe"));

    private static EventId Id(int value)
        => new(new Guid(value, 0, 0, new byte[8]));

    private static void Shuffle<T>(T[] values, Random random)
    {
        for (var index = values.Length - 1; index > 0; index--)
        {
            var other = random.Next(index + 1);
            (values[index], values[other]) = (values[other], values[index]);
        }
    }

    private sealed class MutatingApplier : IDeferredActivityEffectApplier
    {
        private readonly EntityStore _store;

        public MutatingApplier(EntityStore store) => _store = store;

        public int Calls { get; private set; }

        public ActivityResult Apply(
            DeferredActivityEffect effect,
            SimulationInstant appliedAt,
            CancellationToken cancellationToken)
        {
            Calls++;
            var added = _store.AddEntity(EntityId.New());
            if (added.IsFailure)
                throw new InvalidOperationException("The probe mutation failed.");
            return ActivityResult.Completed();
        }
    }
}
