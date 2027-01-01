using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Composition.Tests;

/// <summary>
/// Session codecs must not silently accept ambiguous component payloads.
/// Each case also proves that its ordinary valid payload still round-trips.
/// </summary>
public sealed class SessionCodecHardeningTests
{
    private const string Id = "00000000-0000-0000-0000-000000000001";

    private static readonly (string Key, string Valid, string Unknown, string Duplicate)[] Cases =
    [
        ("world.location", "{\"x\":1,\"y\":2}",
            "{\"x\":1,\"y\":2,\"extra\":true}", "{\"x\":1,\"x\":1,\"y\":2}"),
        ("world.climate", "{\"season\":0,\"weather\":0}",
            "{\"season\":0,\"weather\":0,\"extra\":true}", "{\"season\":0,\"season\":0,\"weather\":0}"),
        ("world.carried_by", $"{{\"carrier\":\"{Id}\"}}",
            $"{{\"carrier\":\"{Id}\",\"extra\":true}}", $"{{\"carrier\":\"{Id}\",\"carrier\":\"{Id}\"}}"),
        ("character.identity", "{\"name\":\"Ada\",\"bornAtTicks\":1}",
            "{\"name\":\"Ada\",\"bornAtTicks\":1,\"extra\":true}", "{\"name\":\"Ada\",\"name\":\"Ada\",\"bornAtTicks\":1}"),
        ("character.parentage", $"{{\"parents\":[{{\"parent\":\"{Id}\",\"kind\":0}}]}}",
            "{\"parents\":[],\"extra\":true}", "{\"parents\":[],\"parents\":[]}"),
        ("family.name", "{\"name\":\"Dawn\"}",
            "{\"name\":\"Dawn\",\"extra\":true}", "{\"name\":\"Dawn\",\"name\":\"Dawn\"}"),
        ("character.family", $"{{\"family\":\"{Id}\",\"role\":0}}",
            $"{{\"family\":\"{Id}\",\"role\":0,\"extra\":true}}", $"{{\"family\":\"{Id}\",\"family\":\"{Id}\",\"role\":0}}"),
        ("character.personality", "{\"traits\":[\"trait.calm\"]}",
            "{\"traits\":[],\"extra\":true}", "{\"traits\":[],\"traits\":[]}"),
        ("ai.needs", "{\"hunger\":10,\"energy\":90}",
            "{\"hunger\":10,\"energy\":90,\"extra\":true}", "{\"hunger\":10,\"hunger\":10,\"energy\":90}"),
        ("ai.walker", "{\"targetX\":1,\"targetY\":2,\"speedPerSecond\":3,\"carryUnitTicks\":4}",
            "{\"targetX\":1,\"targetY\":2,\"speedPerSecond\":3,\"carryUnitTicks\":4,\"extra\":true}", "{\"targetX\":1,\"targetX\":1,\"targetY\":2,\"speedPerSecond\":3,\"carryUnitTicks\":4}"),
        ("character.appearance", "{\"features\":[{\"feature\":\"appearance.body\",\"value\":\"round\"}]}",
            "{\"features\":[],\"extra\":true}", "{\"features\":[],\"features\":[]}"),
        ("character.vitals", "{\"health\":80}",
            "{\"health\":80,\"extra\":true}", "{\"health\":80,\"health\":80}"),
        ("character.skills", "{\"levels\":[{\"skill\":\"skill.farming\",\"level\":50}]}",
            "{\"levels\":[],\"extra\":true}", "{\"levels\":[],\"levels\":[]}"),
        ("character.occupation", "{\"job\":\"job.farmer\"}",
            "{\"job\":\"job.farmer\",\"extra\":true}", "{\"job\":\"job.farmer\",\"job\":\"job.farmer\"}"),
        ("family.succession", $"{{\"heir\":\"{Id}\",\"designatedAt\":1}}",
            $"{{\"heir\":\"{Id}\",\"designatedAt\":1,\"extra\":true}}", $"{{\"heir\":\"{Id}\",\"heir\":\"{Id}\",\"designatedAt\":1}}"),
    ];

    [Fact]
    public void SessionCodecs_AcceptValidPayloadsRoundTripAndRefuseAmbiguousOnes()
    {
        var codecs = SessionCodecs.Build();
        foreach (var test in Cases)
        {
            var codec = GetCodec(codecs, test.Key);
            var valid = codec.Read(test.Valid);
            Assert.True(valid.IsSuccess, $"{test.Key} valid payload: {valid.Error?.Message}");

            var written = codec.Write(valid.Value);
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(test.Valid), JsonNode.Parse(written)),
                $"{test.Key} did not preserve its valid payload");
            var roundTrip = codec.Read(written);
            Assert.True(roundTrip.IsSuccess, $"{test.Key} round-trip: {roundTrip.Error?.Message}");
            Assert.True(JsonNode.DeepEquals(
                    JsonNode.Parse(written), JsonNode.Parse(codec.Write(roundTrip.Value))),
                $"{test.Key} was not stable after a round-trip");

            Assert.True(codec.Read(test.Unknown).IsFailure, $"{test.Key} accepted an unknown field");
            Assert.True(codec.Read(test.Duplicate).IsFailure, $"{test.Key} accepted a duplicate field");
            Assert.True(codec.Read(null!).IsFailure, $"{test.Key} threw or accepted null");
            Assert.True(codec.Read("{").IsFailure, $"{test.Key} accepted malformed JSON");
            Assert.True(codec.Read("[]").IsFailure, $"{test.Key} accepted a non-object root");
            Assert.True(codec.Read("null").IsFailure, $"{test.Key} accepted a null root");
        }
    }

    [Fact]
    public void SessionCodecs_RefuseAmbiguousNestedObjects()
    {
        var codecs = SessionCodecs.Build();
        AssertNestedAmbiguity(codecs, "character.parentage",
            $"{{\"parents\":[{{\"parent\":\"{Id}\",\"kind\":0,\"extra\":true}}]}}",
            $"{{\"parents\":[{{\"parent\":\"{Id}\",\"parent\":\"{Id}\",\"kind\":0}}]}}");
        AssertNestedAmbiguity(codecs, "character.appearance",
            "{\"features\":[{\"feature\":\"appearance.body\",\"value\":\"round\",\"extra\":true}]}",
            "{\"features\":[{\"feature\":\"appearance.body\",\"feature\":\"appearance.body\",\"value\":\"round\"}]}");
        AssertNestedAmbiguity(codecs, "character.skills",
            "{\"levels\":[{\"skill\":\"skill.farming\",\"level\":50,\"extra\":true}]}",
            "{\"levels\":[{\"skill\":\"skill.farming\",\"skill\":\"skill.farming\",\"level\":50}]}");
    }

    [Fact]
    public void SessionCodecs_RefuseValuesOutsideTheirDomain()
    {
        var codecs = SessionCodecs.Build();
        (string Key, string Json)[] invalidValues =
        [
            ("world.climate", "{\"season\":255,\"weather\":0}"),
            ("world.carried_by", "{\"carrier\":\"00000000-0000-0000-0000-000000000000\"}"),
            ("character.identity", "{\"name\":\" \",\"bornAtTicks\":1}"),
            ("character.identity", "{\"name\":\"Ada\",\"name\":\"Ada\"}"),
            ("character.parentage", $"{{\"parents\":[{{\"parent\":\"{Id}\",\"kind\":0}},{{\"parent\":\"{Id}\",\"kind\":0}}]}}"),
            ("family.name", "{\"name\":\" \"}"),
            ("character.family", $"{{\"family\":\"{Id}\",\"role\":255}}"),
            ("character.personality", "{\"traits\":[\"trait.calm\",\"trait.calm\"]}"),
            ("ai.needs", "{\"hunger\":101,\"energy\":90}"),
            ("ai.walker", "{\"targetX\":1,\"targetY\":2,\"speedPerSecond\":0,\"carryUnitTicks\":4}"),
            ("ai.walker", "{\"targetX\":1,\"targetX\":2,\"targetY\":2,\"speedPerSecond\":3}"),
            ("character.appearance", "{\"features\":[{\"feature\":\"appearance.body\",\"value\":\" \"}]}"),
            ("character.vitals", "{\"health\":101}"),
            ("character.skills", "{\"levels\":[{\"skill\":\"skill.farming\",\"level\":101}]}"),
            ("character.occupation", "{\"job\":\"\"}"),
            ("family.succession", $"{{\"heir\":\"{Id}\",\"designatedAt\":-1}}"),
        ];

        foreach (var test in invalidValues)
        {
            var codec = GetCodec(codecs, test.Key);
            Assert.True(codec.Read(test.Json).IsFailure,
                $"{test.Key} accepted an out-of-domain value: {test.Json}");
        }
    }

    private static IComponentCodecEntry GetCodec(
        ComponentCodecRegistry codecs, string key)
    {
        Assert.True(codecs.TryGetByKey(ContentId.Parse(key), out var codec), key);
        return codec;
    }

    private static void AssertNestedAmbiguity(
        ComponentCodecRegistry codecs, string key, string unknown, string duplicate)
    {
        var codec = GetCodec(codecs, key);
        Assert.True(codec.Read(unknown).IsFailure, $"{key} accepted a nested unknown field");
        Assert.True(codec.Read(duplicate).IsFailure, $"{key} accepted a nested duplicate field");
    }
}
