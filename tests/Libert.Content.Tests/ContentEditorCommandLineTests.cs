using Libert.Content.Cli;
using Xunit;

namespace Libert.Content.Tests;

public sealed class ContentEditorCommandLineTests
{
    [Fact]
    public void RepairFlag_IsRecognizedWhenActuallyProvided()
    {
        var parsed = CommandLine.TryParse(
            ["validate", "--repair", "target.json"], out var commandLine);

        Assert.True(parsed);
        Assert.Equal("target.json", commandLine.Path);
        Assert.True(commandLine.Repair);
        Assert.True(commandLine.Flag("--repair"));
    }

    [Fact]
    public void AddEntry_OptionsAfterPositionals_RemainSupported()
    {
        var parsed = CommandLine.TryParse(
            ["add-entry", "target.json", "test.item.wood", "item",
                "--era", "prehistoire.era.base", "--force"], out var commandLine);

        Assert.True(parsed);
        Assert.Equal("test.item.wood", commandLine.Positional(2));
        Assert.Equal("item", commandLine.Positional(3));
        Assert.Equal("prehistoire.era.base", commandLine.Option("--era"));
        Assert.True(commandLine.Flag("--force"));
    }

    [Fact]
    public void Import_OptionBeforeSource_IsParsedWithoutBecomingAPositional()
    {
        var parsed = CommandLine.TryParse(
            ["import", "target.json", "--replace", "source.json"], out var commandLine);

        Assert.True(parsed);
        Assert.Equal("target.json", commandLine.Path);
        Assert.Equal("source.json", commandLine.Positional(2));
        Assert.True(commandLine.Flag("--replace"));
    }

    [Fact]
    public void Export_OptionBetweenSourceAndDestination_IsParsed()
    {
        var parsed = CommandLine.TryParse(
            ["export", "source.json", "--force", "destination.json"], out var commandLine);

        Assert.True(parsed);
        Assert.Equal("source.json", commandLine.Path);
        Assert.Equal("destination.json", commandLine.Positional(2));
        Assert.True(commandLine.Flag("--force"));
    }

    [Fact]
    public void AddEntry_OptionWithValueBeforePositionals_IsParsed()
    {
        var parsed = CommandLine.TryParse(
            ["add-entry", "--era", "prehistoire.era.base", "target.json",
                "test.item.wood", "item"], out var commandLine);

        Assert.True(parsed);
        Assert.Equal("target.json", commandLine.Path);
        Assert.Equal("test.item.wood", commandLine.Positional(2));
        Assert.Equal("item", commandLine.Positional(3));
        Assert.Equal("prehistoire.era.base", commandLine.Option("--era"));
    }

    [Fact]
    public void ValueOptionWithMissingValue_IsRefused()
    {
        var parsed = CommandLine.TryParse(
            ["add-entry", "target.json", "test.item.wood", "item",
                "--era", "--force"], out var commandLine);

        Assert.False(parsed);
        Assert.Null(commandLine);
    }

    [Fact]
    public void ValueOptionAtEndWithoutValue_IsRefused()
    {
        var parsed = CommandLine.TryParse(
            ["add-entry", "target.json", "test.item.wood", "item", "--era"],
            out var commandLine);

        Assert.False(parsed);
        Assert.Null(commandLine);
    }

    [Fact]
    public void ValueOptionBeforeDelimiter_IsRefused()
    {
        var parsed = CommandLine.TryParse(
            ["add-entry", "target.json", "test.item.wood", "item", "--era", "--"],
            out var commandLine);

        Assert.False(parsed);
        Assert.Null(commandLine);
    }

    [Theory]
    [InlineData("--force")]
    [InlineData("--era")]
    [InlineData("--replace")]
    public void SetParameter_OptionLikeValue_RemainsPositional(string value)
    {
        var parsed = CommandLine.TryParse(
            ["set-param", "target.json", "test.item.wood", "label", value],
            out var commandLine);

        Assert.True(parsed);
        Assert.Equal("target.json", commandLine.Path);
        Assert.Equal("test.item.wood", commandLine.Positional(2));
        Assert.Equal("label", commandLine.Positional(3));
        Assert.Equal(value, commandLine.Positional(4));
        Assert.False(commandLine.Flag(value));
        Assert.False(commandLine.Repair);
    }

    [Theory]
    [InlineData("import")]
    [InlineData("export")]
    [InlineData("report")]
    public void PackCommands_UnknownOption_IsRefused(string command)
    {
        var args = command switch
        {
            "import" => new[] { "import", "target.json", "source.json", "--unknown" },
            "export" => new[] { "export", "source.json", "destination.json", "--unknown" },
            _ => new[] { "report", "target.json", "--unknown" }
        };

        var parsed = CommandLine.TryParse(args, out var commandLine);

        Assert.False(parsed);
        Assert.Null(commandLine);
    }

    [Fact]
    public void PackCommands_ExtraPositional_IsRefused()
    {
        Assert.False(CommandLine.TryParse(
            ["import", "target.json", "source.json", "extra.json"], out _));
        Assert.False(CommandLine.TryParse(
            ["export", "source.json", "destination.json", "extra.json"], out _));
        Assert.False(CommandLine.TryParse(
            ["report", "target.json", "extra.json"], out _));
    }

    [Fact]
    public void PackCommands_DelimiterAllowsOptionLikePath()
    {
        var parsed = CommandLine.TryParse(
            ["import", "target.json", "--", "--replace"], out var commandLine);

        Assert.True(parsed);
        Assert.Equal("--replace", commandLine.Positional(2));
        Assert.False(commandLine.Flag("--replace"));
    }

    [Fact]
    public void SetParameter_RepairLikeValueAfterDelimiter_DoesNotEnableRepair()
    {
        var parsed = CommandLine.TryParse(
            ["set-param", "target.json", "test.item.wood", "label", "--", "--repair"],
            out var commandLine);

        Assert.True(parsed);
        Assert.Equal("--repair", commandLine.Positional(4));
        Assert.False(commandLine.Flag("--repair"));
        Assert.False(commandLine.Repair);
    }
}
