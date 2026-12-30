using System.Runtime.InteropServices;
using AudioHQ.Cli;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public class CliUsageTests
{
    [Fact]
    public void Usage_DocumentsHelpAndExitCodes()
    {
        using var writer = new StringWriter();
        CliUsage.Write(writer);
        string text = writer.ToString();
        Assert.Contains("--help", text);
        Assert.Contains("Exit codes", text);
        Assert.Contains("2  invalid command-line arguments", text);
    }

    [Fact]
    public void ExitCodes_AreDistinct()
    {
        Assert.Equal(0, CliExitCodes.Success);
        Assert.Equal(1, CliExitCodes.Failure);
        Assert.Equal(2, CliExitCodes.Usage);
    }
}
