using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Tests.Scheduling;

/// <summary>Configurable system that records how the scheduler uses it.</summary>
internal sealed class FakeSystem(
    string id,
    bool isCritical = false,
    SimulationDuration interval = default,
    params string[] dependencies) : ISimulationSystem
{
    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse(id), 1, SimulationPhase.ScheduledSystems, SystemPriority.Normal, interval,
        dependencies.Select(ContentId.Parse), isCritical);

    public ContentId Id => Descriptor.Id;
    public List<SimulationStepContext> Contexts { get; } = [];
    public int InitializeCount { get; private set; }
    public int StopCount { get; private set; }

    public Func<CancellationToken, ValueTask<Result>> OnInitialize { get; init; }
        = _ => ValueTask.FromResult(Result.Success());

    public Func<SimulationStepContext, SystemExecutionResult> OnExecute { get; init; }
        = _ => SystemExecutionResult.Completed();

    public Func<Result> OnStop { get; set; } = Result.Success;

    public Func<CancellationToken, ValueTask<Result>>? OnStopAsync { get; set; }

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
    {
        InitializeCount++;
        return OnInitialize(cancellationToken);
    }

    public SystemExecutionResult Execute(in SimulationStepContext context)
    {
        Contexts.Add(context);
        return OnExecute(context);
    }

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
    {
        StopCount++;
        return OnStopAsync?.Invoke(cancellationToken) ?? ValueTask.FromResult(OnStop());
    }

    public static Error Error(string code) => new(code, $"Message of {code}.", ErrorSeverity.Error);
}
