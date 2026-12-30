namespace AudioHQ.Cli;

/// <summary>Parsed command line for the console tester.</summary>
public sealed class CliOptions
{
    /// <summary>True when the user asked for help (-h, --help); nothing else runs.</summary>
    public bool ShowHelp { get; init; }

    /// <summary>Zero-based output index given on the command line, or null to prompt for one.</summary>
    public int? TargetIndex { get; init; }
}
