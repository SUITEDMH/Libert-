using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Composition.Tests;

/// <summary>
/// The save format is closed by <see cref="SessionCodecs" />: every component a
/// module can write must have its codec there, otherwise the first save after
/// that component appears is refused and the session becomes unsaveable. These
/// tests keep that list honest without anybody having to remember it: they look
/// at the modules themselves, not at a copy of the list.
/// </summary>
public sealed class SessionCodecsCoverageTests
{
    /// <summary>One type per module, to reach its assembly without naming it.</summary>
    private static readonly Type[] ModuleAnchors =
    [
        typeof(Libert.AI.NeedsCodec),
        typeof(Libert.Characters.AppearanceCodec),
        typeof(Libert.World.LocationCodec),
        typeof(Libert.Economy.StockCodec),
        typeof(Libert.Simulation.Activities.DeferredActivityEffectQueue)
    ];

    [Fact]
    public void EveryCodecOfEveryModule_IsRegistered()
    {
        var codecs = SessionCodecs.Build();
        var missing = new List<string>();

        foreach (var type in ConcreteCodecs())
        {
            var codec = Activator.CreateInstance(type);
            if (type.GetProperty("Key")?.GetValue(codec) is not ContentId key)
            {
                missing.Add($"{type.Name} (clé illisible)");
                continue;
            }

            if (!codecs.TryGetByKey(key, out _))
                missing.Add($"{type.Name} ({key})");
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void EveryCodecKey_IsDeclaredOnce()
    {
        // Two codecs on one key, or two codecs on one component type, would
        // make the save depend on registration order: SessionCodecs.Build
        // throws on that, and this test says which key is at fault.
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var type in ConcreteCodecs())
        {
            var codec = Activator.CreateInstance(type);
            if (type.GetProperty("Key")?.GetValue(codec) is not ContentId key)
                continue;

            Assert.False(keys.TryGetValue(key.Value, out var owner),
                $"deux codecs déclarent la clé '{key}' : {owner} et {type.Name}");
            keys[key.Value] = type.Name;
        }

        Assert.NotEmpty(keys);
    }

    [Fact]
    public void TwoSessions_DoNotShareTheirRegistry()
    {
        // A registry is mutable. Building the session codecs twice must give
        // two independent sets, so a session cannot add or remove a codec for
        // the next one.
        var first = SessionCodecs.Build();
        var second = SessionCodecs.Build();

        Assert.True(first.Register(new ProbeCodec()).IsSuccess);
        Assert.True(first.TryGetByKey(ProbeCodec.ProbeKey, out _));
        Assert.False(second.TryGetByKey(ProbeCodec.ProbeKey, out _));
    }

    private static IEnumerable<Type> ConcreteCodecs()
        => ModuleAnchors
            .Select(anchor => anchor.Assembly)
            .Distinct()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(IsConcreteCodec);

    private static bool IsConcreteCodec(Type type)
        => type is { IsAbstract: false, IsInterface: false, IsGenericTypeDefinition: false }
            && type.GetConstructor(Type.EmptyTypes) is not null
            && type.GetInterfaces().Any(contract =>
                contract.IsGenericType
                && contract.GetGenericTypeDefinition() == typeof(IComponentCodec<>));

    private readonly record struct ProbeComponent(int Value) : IEntityComponent;

    /// <summary>Codec of the test itself: it must never reach the session list.</summary>
    private sealed class ProbeCodec : IComponentCodec<ProbeComponent>
    {
        public static readonly ContentId ProbeKey = ContentId.Parse("test.probe");

        public ContentId Key => ProbeKey;

        public string Write(ProbeComponent component)
            => $"{{\"value\":{component.Value}}}";

        public Result<ProbeComponent> Read(string json)
            => Result<ProbeComponent>.Success(new ProbeComponent(0));
    }
}
