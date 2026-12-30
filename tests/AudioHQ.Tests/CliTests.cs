using System.Runtime.InteropServices;
using AudioHQ.Cli;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public class CliArgumentsTests
{
    [Fact]
    public void TryParse_WithNoArguments_RequestsInteractiveMode()
    {
        Assert.True(CliArguments.TryParse(Array.Empty<string>(), out CliOptions options, out string? error));
        Assert.Null(error);
        Assert.False(options.ShowHelp);
        Assert.Null(options.TargetIndex);
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("-?")]
    [InlineData("/?")]
    [InlineData("/h")]
    [InlineData("--HELP")]
    public void TryParse_RecognisesEveryHelpSpelling(string arg)
    {
        Assert.True(CliArguments.TryParse(new[] { arg }, out CliOptions options, out string? error));
        Assert.Null(error);
        Assert.True(options.ShowHelp);
    }

    [Fact]
    public void TryParse_HelpWinsOverLaterArguments()
    {
        Assert.True(CliArguments.TryParse(new[] { "--help", "not-a-number" }, out CliOptions options, out _));
        Assert.True(options.ShowHelp);
        Assert.Null(options.TargetIndex);
    }

    [Fact]
    public void TryParse_AcceptsSingleOutputIndex()
    {
        Assert.True(CliArguments.TryParse(new[] { "2" }, out CliOptions options, out string? error));
        Assert.Null(error);
        Assert.Equal(2, options.TargetIndex);
    }

    [Fact]
    public void TryParse_LeavesNegativeIndexForTheRangeCheck()
    {
        Assert.True(CliArguments.TryParse(new[] { "-1" }, out CliOptions options, out _));
        Assert.Equal(-1, options.TargetIndex);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("")]
    public void TryParse_RejectsNonNumericIndex(string arg)
    {
        Assert.False(CliArguments.TryParse(new[] { arg }, out _, out string? error));
        Assert.NotNull(error);
        Assert.Contains("whole number", error);
    }

    [Fact]
    public void TryParse_RejectsUnknownOption()
    {
        Assert.False(CliArguments.TryParse(new[] { "--bogus" }, out _, out string? error));
        Assert.NotNull(error);
        Assert.Contains("unknown option", error);
        Assert.Contains("--bogus", error);
    }

    [Fact]
    public void TryParse_RejectsExtraArguments()
    {
        Assert.False(CliArguments.TryParse(new[] { "0", "1" }, out _, out string? error));
        Assert.NotNull(error);
        Assert.Contains("extra argument", error);
    }

    [Fact]
    public void TryParseIndex_UsesTheSameRulesAsTheCommandLine()
    {
        Assert.True(CliArguments.TryParseIndex(" 3 ", out int index));
        Assert.Equal(3, index);
        Assert.False(CliArguments.TryParseIndex("nope", out _));
        Assert.False(CliArguments.TryParseIndex(null, out _));
    }
}
