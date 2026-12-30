namespace AudioHQ.Cli;

/// <summary>Usage text shown by --help and after an invalid command line.</summary>
public static class CliUsage
{
    private static readonly string[] Lines =
    {
        "AudioHQ CLI - console tester for the AudioHQ mirror engine.",
        "",
        "Usage:",
        "  AudioHQ.Cli [output-index]",
        "  AudioHQ.Cli --help",
        "",
        "Arguments:",
        "  output-index    Zero-based index of the output device to mirror to.",
        "                  When omitted, the CLI lists the outputs and prompts for one.",
        "",
        "Options:",
        "  -h, --help      Show this help and exit.",
        "",
        "The capture source is always the Windows default playback device.",
        "Set a default output in Windows Sound settings before running.",
        "",
        "Exit codes:",
        "  0  success (including --help)",
        "  1  runtime failure (no output devices, no default source, device error)",
        "  2  invalid command-line arguments",
    };

    public static void Write(TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        foreach (string line in Lines)
            writer.WriteLine(line);
    }
}
