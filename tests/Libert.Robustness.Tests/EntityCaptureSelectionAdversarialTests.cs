using Libert.AI;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Entities;
using Libert.World;
using Xunit;

namespace Libert.Robustness.Tests;

/// <summary>
/// Attacks the selected-capture boundary with decoded states that could not be
/// produced by a valid store. A refusal must be a Result, never an unreadable
/// fragment or an exception escaping the capture API.
/// </summary>
public sealed class EntityCaptureSelectionAdversarialTests
{
    private static readonly EntityId Id =
        new(Guid.Parse("11111111-1111-1111-1111-111111111111"));

    [Fact]
    public void ADuplicateComponent_IsRefusedInsteadOfWritingAnUnreadableFragment()
    {
        var codecs = Codecs();
        var capture = Capture(
            new EntityInfo(Id, null, 0),
            NeedsComponent(codecs), NeedsComponent(codecs));
        var system = new EntityStoreSystem(new EntityStore(), codecs);

        var encoded = system.EncodeSelectedState(capture, [Id]);

        Assert.True(encoded.IsFailure);
        Assert.Equal("entity.capture_duplicate_component", encoded.Error?.Code);
    }

    [Fact]
    public void ADefinitionVersionWithoutDefinition_IsRefusedBeforeEncoding()
    {
        var codecs = Codecs();
        var capture = Capture(
            new EntityInfo(Id, null, 1), NeedsComponent(codecs));
        var system = new EntityStoreSystem(new EntityStore(), codecs);

        var encoded = system.EncodeSelectedState(capture, [Id]);

        Assert.True(encoded.IsFailure);
        Assert.Equal("entity.capture_invalid_state", encoded.Error?.Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AComponentWithAnInvalidValue_IsRefusedBeforeEncoding(bool nullValue)
    {
        var codecs = Codecs();
        Assert.True(codecs.TryGetByKey(ContentId.Parse("ai.needs"), out var codec));
        object? value = nullValue ? null : new Location(new WorldPosition(5, 6));
        var capture = Capture(
            new EntityInfo(Id, null, 0),
            new CapturedComponentState(codec, value!));
        var system = new EntityStoreSystem(new EntityStore(), codecs);

        var encoded = system.EncodeSelectedState(capture, [Id]);

        Assert.True(encoded.IsFailure);
        Assert.Equal("entity.capture_invalid_state", encoded.Error?.Code);
    }

    [Fact]
    public void ACodecFailure_IsReturnedAsAResultInsteadOfEscaping()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new ThrowingNeedsCodec()).IsSuccess);
        var capture = Capture(
            new EntityInfo(Id, null, 0), NeedsComponent(codecs));
        var system = new EntityStoreSystem(new EntityStore(), codecs);

        var encoded = system.EncodeSelectedState(capture, [Id]);

        Assert.True(encoded.IsFailure);
        Assert.Equal("entity.capture_state_failed", encoded.Error?.Code);
    }

    private static ComponentCodecRegistry Codecs()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new NeedsCodec()).IsSuccess);
        return codecs;
    }

    private static CapturedEntityStoreState Capture(
        EntityInfo info,
        params CapturedComponentState[] components)
        => new([new CapturedEntityState(info, components)]);

    private static CapturedComponentState NeedsComponent(
        ComponentCodecRegistry codecs)
    {
        Assert.True(codecs.TryGetByKey(ContentId.Parse("ai.needs"), out var codec));
        return new CapturedComponentState(codec, new Needs(50, 70));
    }

    private sealed class ThrowingNeedsCodec : IComponentCodec<Needs>
    {
        public ContentId Key { get; } = ContentId.Parse("ai.needs");

        public string Write(Needs component)
            => throw new FormatException("Adversarial codec failure.");

        public Result<Needs> Read(string json)
            => Result<Needs>.Failure(new Error(
                "test.throwing_codec", "The adversarial codec cannot read.",
                ErrorSeverity.Error));
    }
}
