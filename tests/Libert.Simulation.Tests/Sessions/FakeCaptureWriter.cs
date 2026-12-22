using System.Collections.Concurrent;
using Libert.Core.Results;
using Libert.Simulation.Sessions;

namespace Libert.Simulation.Tests.Sessions;

/// <summary>Writer that keeps the captures it receives and answers as the test decides.</summary>
internal sealed class FakeCaptureWriter : ISessionCaptureWriter
{
    private readonly ConcurrentQueue<SessionCapture> _received = [];
    private readonly SemaphoreSlim _arrivals = new(0);

    public SessionCapture[] Received => _received.ToArray();

    public Func<CancellationToken, ValueTask<Result>> OnWrite { get; set; }
        = _ => ValueTask.FromResult(Result.Success());

    public ValueTask<Result> WriteAsync(SessionCapture capture, CancellationToken cancellationToken)
    {
        _received.Enqueue(capture);
        _arrivals.Release();
        return OnWrite(cancellationToken);
    }

    /// <summary>Makes the next writes wait until the test gives their result.</summary>
    public TaskCompletionSource<Result> BlockWrites()
    {
        var answer = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnWrite = _ => new(answer.Task);
        return answer;
    }

    /// <summary>Waits until one more capture has reached the writer.</summary>
    public async Task WaitForCaptureAsync()
        => Assert.True(await _arrivals.WaitAsync(TimeSpan.FromSeconds(30)), "No capture was written.");
}
