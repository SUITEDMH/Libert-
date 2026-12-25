using Libert.Content;
using Libert.Core.Results;
using Xunit;

namespace Libert.Content.Tests;

/// <summary>
/// The words of the editor. These tests are the only way to check them without
/// a running game, so they cover the table itself and the fallbacks a document
/// with unknown names would hit.
/// </summary>
public sealed class ContentVocabularyTests
{
    [Theory]
    [InlineData("era", "Époque")]
    [InlineData("item", "Objet")]
    [InlineData("appearance", "Apparence")]
    [InlineData("simulation", "Simulation")]
    [InlineData("job", "Métier")]
    public void CategoryNames_AreTheOnesTheEditorShows(string category, string expected)
        => Assert.Equal(expected, ContentVocabulary.CategoryName(category));

    /// <summary>
    /// The catalogue knows eleven categories, not the five the document uses
    /// today: the creator lets someone pick any of them, so every one of them
    /// must have a French name ready.
    /// </summary>
    [Fact]
    public void EveryCategoryOfTheCatalogue_HasAFrenchName()
    {
        foreach (var category in Enum.GetValues<ContentCategory>())
        {
            var name = ContentVocabulary.CategoryName(
                category.ToString().ToLowerInvariant());
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.DoesNotContain('_', name);
        }
    }

    [Fact]
    public void UnknownCategory_IsMadeReadableInsteadOfShownRaw()
    {
        Assert.Equal("Weather front", ContentVocabulary.CategoryName("weather_front"));
        Assert.Equal("Sans catégorie", ContentVocabulary.CategoryName(null));
        Assert.Equal("Sans catégorie", ContentVocabulary.CategoryName("  "));
    }

    /// <summary>
    /// The sixteen entries the game ships: each one must reach the list with a
    /// name someone can read, none with a dot, an underscore or an empty string.
    /// </summary>
    [Fact]
    public void EveryEntryOfTheShippedDocument_HasAReadableName()
    {
        (string Id, string? Label)[] entries =
        [
            ("prehistoire.era.base", null),
            ("prehistoire.item.stone", "la pierre"),
            ("prehistoire.appearance.outfit", null),
            ("prehistoire.appearance.outfit_red", "rouge"),
            ("prehistoire.appearance.outfit_blue", "bleu"),
            ("prehistoire.appearance.outfit_green", "vert"),
            ("prehistoire.appearance.outfit_yellow", "jaune"),
            ("prehistoire.simulation.needs", null),
            ("prehistoire.simulation.wander", null),
            ("prehistoire.simulation.aging", null),
            ("prehistoire.item.fruit", "fruit"),
            ("prehistoire.item.meat", "viande"),
            ("prehistoire.job.gatherer", "cueilleur"),
            ("prehistoire.job.hunter", "chasseur"),
            ("prehistoire.simulation.weather", null),
            ("prehistoire.simulation.incidents", null)
        ];

        foreach (var (id, label) in entries)
        {
            var name = ContentVocabulary.EntryName(id, label);
            Assert.False(string.IsNullOrWhiteSpace(name), $"nom vide pour {id}");
            Assert.DoesNotContain('.', name);
            Assert.DoesNotContain('_', name);
        }
    }

    [Fact]
    public void EntryName_PrefersTheLabelSomeoneEditedInTheDocument()
        => Assert.Equal("Caillou", ContentVocabulary.EntryName("prehistoire.item.stone", "caillou"));

    [Fact]
    public void EntryName_UsesTheFrenchTableWhenThereIsNoLabel()
        => Assert.Equal("Météo", ContentVocabulary.EntryName("prehistoire.simulation.weather"));

    [Fact]
    public void EntryName_FallsBackToTheLastSegmentForANewEntry()
        => Assert.Equal("Fire", ContentVocabulary.EntryName("prehistoire.simulation.fire"));

    [Theory]
    [InlineData("label", "Nom affiché")]
    [InlineData("days_per_season", "Durée d'une saison")]
    [InlineData("wander_speed_per_second", "Vitesse de déplacement")]
    [InlineData("color_r", "Couleur, rouge")]
    public void ParameterNames_AreFrench(string key, string expected)
        => Assert.Equal(expected, ContentVocabulary.ParameterName(key));

    /// <summary>
    /// The document ships thirteen keys today. Any of them that falls back to the
    /// raw name would be a hole in the table, and the editor would show code.
    /// </summary>
    [Fact]
    public void EveryParameterKeyOfTheDocument_TravelsWithAFrenchName()
    {
        string[] keys =
        [
            "label", "color_r", "color_g", "color_b", "system_id", "order",
            "produces", "interaction_reach_cells", "wander_speed_per_second",
            "lifespan_years", "days_per_season", "storm_incident_chance",
            "simulation_radius_cells"
        ];

        foreach (var key in keys)
        {
            var name = ContentVocabulary.ParameterName(key);
            Assert.NotEqual(key, name);
            Assert.DoesNotContain('_', name);
        }
    }

    [Fact]
    public void UnknownParameter_FallsBackToAReadableName()
        => Assert.Equal("Storm intensity", ContentVocabulary.ParameterName("storm_intensity"));

    [Theory]
    [InlineData("days_per_season", "jours")]
    [InlineData("lifespan_years", "années")]
    [InlineData("color_r", "")]
    [InlineData("label", "")]
    public void Units_AreEmptyWhenThereIsNothingToSay(string key, string expected)
        => Assert.Equal(expected, ContentVocabulary.ParameterUnit(key));

    [Fact]
    public void Helps_SayWhatTheParameterDoes_AndStayEmptyWhenUnknown()
    {
        Assert.False(string.IsNullOrWhiteSpace(
            ContentVocabulary.ParameterHelp("days_per_season")));
        Assert.Equal(string.Empty, ContentVocabulary.ParameterHelp("storm_intensity"));
    }

    [Fact]
    public void ColourComponents_AreTheThreeOnesThePanelTurnsIntosliders()
    {
        Assert.True(ContentVocabulary.IsColourComponent("color_r"));
        Assert.True(ContentVocabulary.IsColourComponent("color_b"));
        Assert.False(ContentVocabulary.IsColourComponent("order"));
        Assert.False(ContentVocabulary.IsColourComponent("colour_r"));
    }

    [Theory]
    [InlineData("prehistoire.item.stone", "Stone")]
    [InlineData("wander_speed_per_second", "Wander speed per second")]
    [InlineData("prehistoire.era.base", "Base")]
    [InlineData("7", "7")]
    public void Humanize_KeepsTheLastSegmentAndOpensTheUnderscores(
        string raw, string expected)
        => Assert.Equal(expected, ContentVocabulary.Humanize(raw));

    [Fact]
    public void Humanize_SurvivesEmptyInput()
    {
        Assert.Equal(string.Empty, ContentVocabulary.Humanize(null));
        Assert.Equal(string.Empty, ContentVocabulary.Humanize("   "));
        Assert.Equal(string.Empty, ContentVocabulary.Humanize("prehistoire."));
    }

    /// <summary>
    /// Every refusal the catalog can produce has a sentence. A missing one would
    /// show "Le fichier a été refusé." for a precise problem, which is exactly the
    /// sort of vagueness this editor is meant to remove.
    /// </summary>
    [Fact]
    public void EveryRefusalOfTheCatalog_HasItsOwnSentence()
    {
        string[] codes =
        [
            "content.cycle", "content.duplicate_id", "content.entry_exists",
            "content.era_on_era", "content.invalid_document", "content.invalid_id",
            "content.invalid_parameter", "content.missing_parameter",
            "content.missing_reference", "content.not_found", "content.out_of_range",
            "content.parse_error", "content.repair_required", "content.save_failed",
            "content.unknown_category", "content.unknown_era",
            "content.version_too_high", "content.editor_closed"
        ];

        var sentences = new HashSet<string>(StringComparer.Ordinal);
        foreach (var code in codes)
        {
            var explanation = ContentVocabulary.Explain(
                new Error(code, "technical line.", ErrorSeverity.Error));
            Assert.NotEqual("Le fichier a été refusé.", explanation.Sentence);
            Assert.True(sentences.Add(explanation.Sentence),
                $"deux refus partagent la meme phrase : {code}");
        }
    }

    [Fact]
    public void Explain_KeepsTheTechnicalLineForWhoeverDebugs()
    {
        var explanation = ContentVocabulary.Explain(new Error(
            "content.out_of_range", "'days_per_season' must be 1..365.",
            ErrorSeverity.Error));

        Assert.Equal("La valeur sort des bornes autorisées.", explanation.Sentence);
        Assert.NotNull(explanation.Detail);
        Assert.Contains("content.out_of_range", explanation.Detail);
        Assert.Contains("1..365", explanation.Detail);
    }

    [Fact]
    public void ExplainRemoval_SaysTheEntryIsStillUsed()
    {
        var explanation = ContentVocabulary.ExplainRemoval(new Error(
            "content.missing_reference", "'prehistoire.item.stone' is missing.",
            ErrorSeverity.Error));

        Assert.Contains("encore utilisé", explanation.Sentence);
        Assert.Contains("content.missing_reference", explanation.Detail);
    }

    [Fact]
    public void ExplainRemoval_KeepsTheWordsOfTheOtherRefusals()
    {
        var explanation = ContentVocabulary.ExplainRemoval(
            new Error("content.not_found", "gone.", ErrorSeverity.Error));
        Assert.Equal("Cet élément n'est pas dans le fichier.", explanation.Sentence);
    }

    [Fact]
    public void Explain_StaysReadableWithoutAnError()
    {
        var explanation = ContentVocabulary.Explain(null);
        Assert.Equal("Le fichier a été refusé.", explanation.Sentence);
        Assert.Null(explanation.Detail);
    }

    [Fact]
    public void Explain_DoesNotSwallowAnUnknownCode()
    {
        var explanation = ContentVocabulary.Explain(
            new Error("content.something_new", "detail.", ErrorSeverity.Error));
        Assert.Equal("Le fichier a été refusé.", explanation.Sentence);
        Assert.Contains("content.something_new", explanation.Detail);
    }
}
