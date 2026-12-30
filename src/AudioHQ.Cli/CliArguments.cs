using System.Globalization;

namespace AudioHQ.Cli;


/// <summary>
/// Command-line parsing for the console tester. Kept pure so the rules are unit-testable
/// without enumerating real audio devices.
/// </summary>
public static class CliArguments
{
    /// <summary>
    /// Parses <paramref name="args"/>. Returns false with a user-facing reason in
    /// <paramref name="error"/> when the arguments are invalid; never throws.
    /// </summary>
    public static bool TryParse(string[]? args, out CliOptions options, out string? error)
    {
        options = new CliOptions();
        error = null;

        if (args is null)
            return true;

        int? targetIndex = null;
        foreach (string? raw in args)
        {
            string arg = raw ?? string.Empty;

            // Help wins: ignore anything after it.
            if (IsHelp(arg))
            {
                options = new CliOptions { ShowHelp = true };
                return true;
            }

            if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
            {
                if (targetIndex is not null)
                {
                    error = $"unexpected extra argument '{arg}'";
                    return false;
                }
                targetIndex = index;
                continue;
            }

            // Negative numbers parse above, so a leading dash here is a real option.
            if (arg.Length > 0 && (arg[0] == '-' || arg[0] == '/'))
            {
                error = $"unknown option '{arg}'";
                return false;
            }

            error = $"output index must be a whole number, got '{arg}'";
            return false;
        }

        options = new CliOptions { TargetIndex = targetIndex };
        return true;
    }

    /// <summary>Parses the interactive prompt answer with the same rules as the command line.</summary>
    public static bool TryParseIndex(string? text, out int index) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out index);

    private static bool IsHelp(string arg) =>
        arg.Equals("-h", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("--help", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("-?", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("/?", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("/h", StringComparison.OrdinalIgnoreCase);
}
