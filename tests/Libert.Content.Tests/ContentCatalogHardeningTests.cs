using System.Globalization;

namespace Libert.Content.Tests;

/// <summary>
/// The catalog is the door the game itself walks through, so its verdict has to
/// be the same on every machine and it must answer, never throw. These facts
/// check the two places where it could still have been otherwise: the date
/// header, read in the machine's culture, and a property written twice, which
/// two readers can read two ways.
/// </summary>
public sealed class ContentCatalogHardeningTests
{
    private static string Document(string date, string contents = "[]")
        => $$"""
            { "version": 1, "date": "{{date}}", "contents": {{contents}} }
            """;

    private static string Era(string parameter)
        => $$"""
            [
              {
                "id": "prehistoire.era.base",
                "category": "era",
                "parameters": { {{parameter}} }
              }
            ]
            """;

    private static TResult UnderCulture<TResult>(string culture, Func<TResult> read)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            return read();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Load_ANonIsoDate_IsRefusedTheSameWayOnEveryMachine()
    {
        // Whether a document loads must not depend on the country the machine
        // was bought in: 24/12/2026 is a French date, and it is not ISO 8601,
        // so both machines must refuse it.
        var document = Document("24/12/2026");

        var french = UnderCulture("fr-FR", () => ContentCatalog.Load(document));
        var american = UnderCulture("en-US", () => ContentCatalog.Load(document));

        Assert.Equal(french.IsSuccess, american.IsSuccess);
        Assert.True(french.IsFailure);
        Assert.Equal("content.invalid_document", french.Error?.Code);
    }

    [Fact]
    public void Load_AnIsoDate_IsReadTheSameWayOnEveryMachine()
    {
        // The invariant reading has to accept the format the project ships,
        // whatever calendar and language the machine is set to.
        var document = Document("2026-12-24");

        Assert.True(UnderCulture("fr-FR", () => ContentCatalog.Load(document)).IsSuccess);
        Assert.True(UnderCulture("en-US", () => ContentCatalog.Load(document)).IsSuccess);
        Assert.True(UnderCulture("ja-JP", () => ContentCatalog.Load(document)).IsSuccess);
    }

    [Fact]
    public void Load_APropertyWrittenTwice_IsRefused()
    {
        // Two readings, two answers: the editor already refuses this, so the
        // game must refuse it too instead of keeping the last value in silence.
        var document = """
            { "version": 1, "date": "2026-12-24",
              "contents": [], "version": 2 }
            """;

        var refused = ContentCatalog.Load(document);

        Assert.True(refused.IsFailure);
        Assert.Equal("content.parse_error", refused.Error?.Code);
    }

    [Fact]
    public void Load_AValueWrittenTwiceInAParameter_IsRefused()
    {
        var document = Document("2026-12-24",
            Era("\"wander_speed_per_second\": { \"value\": 8, \"value\": 999 }"));

        var refused = ContentCatalog.Load(document);

        Assert.True(refused.IsFailure);
        Assert.Equal("content.parse_error", refused.Error?.Code);
    }

    [Theory]
    [InlineData("12/24/2026")]
    [InlineData("2026/12/24")]
    [InlineData("12-24-2026")]
    [InlineData("2026-12-24 12:30:00")]
    [InlineData("2026-12-24Z")]
    public void Load_NonIsoDate_IsRefusedWithoutDependingOnCulture(string date)
    {
        var french = UnderCulture("fr-FR", () => ContentCatalog.Load(Document(date)));
        var american = UnderCulture("en-US", () => ContentCatalog.Load(Document(date)));

        Assert.True(french.IsFailure, $"Date acceptée en fr-FR : {date}");
        Assert.True(american.IsFailure, $"Date acceptée en en-US : {date}");
        Assert.Equal("content.invalid_document", french.Error?.Code);
        Assert.Equal("content.invalid_document", american.Error?.Code);
    }

    [Fact]
    public void Export_NonIsoDate_IsRefused()
    {
        var exported = ContentPack.Export(Document("12/24/2026"));

        Assert.True(exported.IsFailure);
        Assert.Equal("content.invalid_document", exported.Error?.Code);
    }

    [Theory]
    [InlineData("2026-12-24")]
    [InlineData("2026-12-24T00:00:00Z")]
    [InlineData("2026-12-24T12:30:00+02:00")]
    [InlineData("2026-12-24T12:30:00")]
    [InlineData("2026-12-24T12:30:00.123456789Z")]
    [InlineData("2026-12-24T12:30:00+0200")]
    public void Load_IsoDate_RemainsAccepted(string date)
    {
        var loaded = ContentCatalog.Load(Document(date));

        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
    }

    [Fact]
    public void Load_ANumberTooWideForDecimal_IsRefusedWithoutThrowing()
    {
        // JSON can write numbers a decimal cannot hold. Reading one must be a
        // refusal with a code, not an exception escaping the game's loader.
        var tooWide = Document("2026-12-24", Era(
            "\"wander_speed_per_second\": { \"value\": 1e400, \"min\": 1, \"max\": 100 }"));

        var refused = ContentCatalog.Load(tooWide);

        Assert.True(refused.IsFailure);
        Assert.Equal("content.invalid_parameter", refused.Error?.Code);
    }

    [Fact]
    public void Load_WrongValueKind_IsRefusedWithoutThrowing()
    {
        // A boolean where a number is expected used to be a GetString on a
        // number away from a crash: the kind is read before the value.
        var wrongKind = Document("2026-12-24",
            Era("\"wander_speed_per_second\": { \"value\": true }"));

        var refused = ContentCatalog.Load(wrongKind);

        Assert.True(refused.IsFailure);
        Assert.Equal("content.invalid_parameter", refused.Error?.Code);
    }
}
