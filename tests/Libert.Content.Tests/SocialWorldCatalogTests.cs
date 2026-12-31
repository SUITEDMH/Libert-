using Libert.Characters;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Content.Tests;

public sealed class SocialWorldCatalogTests
{
    [Fact]
    public void Load_ReadsFamiliesMembersAndPlayerAssignment()
    {
        var result = Load("""
            {
              "families": [
                {
                  "id": "test.family.a", "name": "A",
                  "members": [
                    { "id": "test.character.a", "name": "Aya", "role": "head",
                      "position": { "x": 1, "y": 2 }, "walker": true }
                  ]
                }
              ],
              "player_family": "test.family.a", "player_role": "member"
            }
            """);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var world = result.Value.WorldContent!;
        var family = Assert.Single(world.Families);
        Assert.Equal(Id("test.family.a"), family.Id);
        var member = Assert.Single(family.Members);
        Assert.Equal(FamilyRole.Head, member.Role);
        Assert.Equal(new Libert.World.WorldPosition(1, 2), member.Position);
        Assert.True(member.Walker);
        Assert.Equal(Id("test.family.a"), world.PlayerFamily);
        Assert.Equal(FamilyRole.Member, world.PlayerRole);
    }

    [Fact]
    public void Load_RefusesMalformedSocialDefinitionsInsteadOfGuessing()
    {
        var cases = new (string World, string Code)[]
        {
            ("""
                { "families": [ { "id": "test.family.a", "name": "A", "members": [
                  { "id": "test.character.a", "name": "A", "role": "owner",
                    "position": { "x": 1, "y": 1 }, "walker": true }
                ] } ] }
                """, "content.invalid_parameter"),
            ("""
                { "families": [
                  { "id": "test.family.a", "name": "A", "members": [
                    { "id": "test.character.same", "name": "A", "role": "member",
                      "position": { "x": 1, "y": 1 }, "walker": true }
                  ] },
                  { "id": "test.family.b", "name": "B", "members": [
                    { "id": "test.character.same", "name": "B", "role": "member",
                      "position": { "x": 2, "y": 2 }, "walker": false }
                  ] }
                ] }
                """, "content.duplicate_id"),
            ("""
                { "families": [], "player_family": "test.family.missing",
                  "player_role": "member" }
                """, "content.missing_reference"),
            ("""
                { "families": [ { "id": "test.family.a", "name": "A", "members": [
                  { "id": "test.character.a", "name": "A", "role": "head",
                    "position": { "x": 1, "y": 1 }, "walker": true },
                  { "id": "test.character.b", "name": "B", "role": "head",
                    "position": { "x": 2, "y": 2 }, "walker": true }
                ] } ] }
                """, "content.incompatible_content"),
            ("""
                { "families": [ { "id": "test.family.a", "name": "A", "members": [
                  { "id": "test.character.a", "name": "A", "role": "head",
                    "position": { "x": 1, "y": 1 }, "walker": true, "bogus": true }
                ] } ] }
                """, "content.invalid_document"),
            ("""
                { "families": [], "player_role": "member" }
                """, "content.invalid_document")
        };

        foreach (var (world, code) in cases)
        {
            var result = Load(world);
            Assert.True(result.IsFailure, $"Expected {code}, but the document loaded.");
            Assert.Equal(code, result.Error?.Code);
        }
    }

    private static Result<ContentCatalog> Load(string world)
        => ContentCatalog.Load("{\"version\":1,\"date\":\"2026-12-30\","
            + "\"contents\":[],\"world\":" + world + "}");

    private static ContentId Id(string value) => ContentId.Parse(value);
}
