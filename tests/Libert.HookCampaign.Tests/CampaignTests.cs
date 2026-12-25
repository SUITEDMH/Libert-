using Libert.Hooks;
using Xunit;

namespace Libert.HookCampaign.Tests;

/// <summary>
/// The campaign decides, it does not narrate. What matters: a hook that fails, a hook
/// that hangs, and a name nobody knows each produce one verdict and a non-zero code.
/// </summary>
public sealed class CampaignTests
{
    private sealed class FakeRunner : IHookRunner
    {
        private readonly Dictionary<string, Func<HookOutcome>> _answers = [];

        public List<string> Ran { get; } = [];

        public FakeRunner Answer(string name, HookOutcome outcome)
        {
            _answers[name] = () => outcome;
            return this;
        }

        public Task<HookOutcome> RunAsync(
            HookSpec spec, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Ran.Add(spec.Name);
            return Task.FromResult(_answers.TryGetValue(spec.Name, out var answer)
                ? answer()
                : new HookOutcome(0, false, string.Empty));
        }
    }

    private static HookSpec Spec(string name) => new(name, $"--{name}-test", "quelque chose");

    private static async Task<(int Code, string Log)> Run(
        IReadOnlyList<HookSpec> hooks, IHookRunner runner)
    {
        using var writer = new StringWriter();
        var code = await Campaign.RunAsync(hooks, runner, writer);
        return (code, writer.ToString());
    }

    [Fact]
    public async Task WhenEveryHookPasses_TheCampaignIsGreen()
    {
        var runner = new FakeRunner();
        var (code, log) = await Run([Spec("a"), Spec("b")], runner);

        Assert.Equal(0, code);
        Assert.Equal(["a", "b"], runner.Ran);
        Assert.Contains("campagne : a OK", log);
        Assert.Contains("campagne : 2 hook(s), tous verts", log);
    }

    /// <summary>
    /// A failing hook shows the tail of what it wrote: without that, the verdict says
    /// "something failed" and nobody knows what.
    /// </summary>
    [Fact]
    public async Task AFailingHook_FailsTheCampaignAndShowsItsOutput()
    {
        var runner = new FakeRunner().Answer("b",
            new HookOutcome(1, false, "ligne une\ncollision : ECHEC sur la diagonale\n"));
        var (code, log) = await Run([Spec("a"), Spec("b")], runner);

        Assert.Equal(1, code);
        Assert.Contains("campagne : b ECHEC (code de sortie 1)", log);
        Assert.Contains("collision : ECHEC sur la diagonale", log);
        Assert.Contains("campagne : 2 hook(s), 1 en echec", log);
    }

    [Fact]
    public async Task AHookThatNeverAnswers_IsAFailure()
    {
        var runner = new FakeRunner().Answer("a", new HookOutcome(-1, true, string.Empty));
        var (code, log) = await Run([Spec("a")], runner);

        Assert.Equal(1, code);
        Assert.Contains("sans repondre en 120 s", log);
    }

    [Fact]
    public async Task AnEmptyCampaign_IsAFailureNotASuccess()
    {
        var (code, log) = await Run([], new FakeRunner());

        Assert.Equal(1, code);
        Assert.Contains("aucun hook", log);
    }

    [Fact]
    public void WithoutNames_EveryHookIsSelected()
    {
        var selection = Campaign.Select(null);

        Assert.True(selection.IsSuccess);
        Assert.Equal(HookSpec.All.Count, selection.Value!.Count);
    }

    [Fact]
    public void SelectingByName_KeepsOnlyThoseHooks()
    {
        var selection = Campaign.Select(["resume", "COLLISION"]);

        Assert.True(selection.IsSuccess);
        Assert.Equal(["collision", "resume"],
            selection.Value!.Select(hook => hook.Name).OrderBy(name => name));
    }

    [Fact]
    public void AnUnknownName_IsRefusedWithTheListOfKnownOnes()
    {
        var selection = Campaign.Select(["transtion"]);

        Assert.False(selection.IsSuccess);
        Assert.Contains("transtion", selection.Error);
        Assert.Contains("collision", selection.Error);
    }

    /// <summary>
    /// Two hooks sharing a name or an argument would make the campaign lie about which
    /// proof it ran.
    /// </summary>
    [Fact]
    public void TheHooksOfTheGame_HaveUniqueNamesAndArguments()
    {
        Assert.Equal(HookSpec.All.Count,
            HookSpec.All.Select(hook => hook.Name).Distinct().Count());
        Assert.Equal(HookSpec.All.Count,
            HookSpec.All.Select(hook => hook.Argument).Distinct().Count());
        Assert.All(HookSpec.All, hook => Assert.StartsWith("--", hook.Argument));
        Assert.All(HookSpec.All, hook => Assert.False(string.IsNullOrWhiteSpace(hook.Proves)));
    }
}
