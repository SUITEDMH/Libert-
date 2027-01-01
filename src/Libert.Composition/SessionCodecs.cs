using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Economy;
using Libert.Simulation.Activities;
using Libert.World;

namespace Libert.Composition;

/// <summary>
/// The set of component codecs a session registers, in one place, so that the
/// host, the tests and any future loader agree on it.
/// It must stay the union of every codec the modules ship: the entity store
/// refuses to capture a component whose codec is missing, and that refusal
/// takes the whole save with it. A module that adds a component adds its codec
/// here, and <c>SessionCodecsCoverageTests</c> fails until it is done.
/// </summary>
public static class SessionCodecs
{
    /// <summary>
    /// Builds a fresh registry holding every codec of every module. The result
    /// is thrown away rather than shared: a registry is mutable and one session
    /// must not be able to change the codecs of another.
    /// </summary>
    public static ComponentCodecRegistry Build()
    {
        var codecs = new ComponentCodecRegistry();
        Register(codecs, new NeedsCodec());
        Register(codecs, new NpcObjectiveRuntimeStateCodec());
        Register(codecs, new NpcMemoryCodec());
        Register(codecs, new NpcCanonicalSimulationCodec());
        Register(codecs, new CareerProgressCodec());
        Register(codecs, new WalkerCodec());
        Register(codecs, new LocationCodec());
        Register(codecs, new CarriedByCodec());
        Register(codecs, new ZoneCodec());
        Register(codecs, new WorldRegionCodec());
        Register(codecs, new ClimateCodec());
        Register(codecs, new CharacterIdentityCodec());
        Register(codecs, new PlayerCharacterCodec());
        Register(codecs, new AppearanceCodec());
        Register(codecs, new VitalAttributesCodec());
        Register(codecs, new ParentageCodec());
        Register(codecs, new HistoryCodec());
        Register(codecs, new FamilyCodec());
        Register(codecs, new FamilyMembershipCodec());
        Register(codecs, new FamilySuccessionCodec());
        Register(codecs, new InheritancePlanCodec());
        Register(codecs, new FamilyAlliancesCodec());
        Register(codecs, new FamilyConflictsCodec());
        Register(codecs, new SocialRelationsCodec());
        Register(codecs, new PersonalityCodec());
        Register(codecs, new SkillsCodec());
        Register(codecs, new OccupationCodec());
        Register(codecs, new StockCodec());
        Register(codecs, new MarketStateCodec());
        Register(codecs, new InheritanceSettlementCodec());
        Register(codecs, new ResourceNodeCodec());
        Register(codecs, new DeferredActivityEffectQueueCodec());
        return codecs;
    }

    /// <summary>
    /// A codec whose key or component type is already taken cannot happen in
    /// this list unless a module declares two codecs for the same thing, which
    /// is a programming error, not a runtime condition: it is thrown at
    /// composition so no session ever starts with an ambiguous save format.
    /// </summary>
    private static void Register<TComponent>(
        ComponentCodecRegistry codecs, IComponentCodec<TComponent> codec)
        where TComponent : IEntityComponent
    {
        var registered = codecs.Register(codec);
        if (registered.IsFailure)
            throw new InvalidOperationException(
                $"Registering the session codecs failed on '{codec.Key}': " +
                $"{registered.Error?.Code} {registered.Error?.Message}");
    }
}
