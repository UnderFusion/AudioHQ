using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AudioHQ.App.Updates;

public enum ChangelogLineKind { Text, Heading, Bullet, SubBullet }

public sealed record ChangelogLine(ChangelogLineKind Kind, string Text);

/// <summary>What one version changed, as shown in the What's new window.</summary>
public sealed record ChangelogEntry(Version Version, string Date, IReadOnlyList<ChangelogLine> Lines)
{
    public string Title => $"v{Version}";

    /// <summary>The first change, shown while the version is folded.</summary>
    public string Summary => Lines.FirstOrDefault(l => l.Kind != ChangelogLineKind.Heading)?.Text ?? "";

    /// <summary>Newer than the version the user knows: not installed yet, or just installed.</summary>
    public bool IsNew { get; init; }

    public bool IsInstalled { get; init; }

    /// <summary>Unfolded when the list opens. Older versions show one line until clicked.</summary>
    public bool StartsOpen { get; init; }
}

/// <summary>Reads CHANGELOG.md: the copy built into the app, or the one of a newer release.</summary>
internal static partial class Changelog
{
    private const int MaxOpen = 3;
    private const string ResourceName = "CHANGELOG.md";

    internal static IReadOnlyList<ChangelogEntry> Bundled()
    {
        using var stream = typeof(Changelog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The changelog is not embedded.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>
    /// The installed history with the versions above it taken from a newer changelog. Marks what
    /// is running and what is new since <paramref name="known"/>, the version before the last
    /// update (the running one if it was not just updated).
    /// </summary>
    internal static IReadOnlyList<ChangelogEntry> Combine(IEnumerable<ChangelogEntry> newer,
        IEnumerable<ChangelogEntry> bundled, Version installed, Version? known = null) =>
        newer.Where(e => e.Version > installed).Concat(bundled)
            .DistinctBy(e => e.Version)
            .Select((e, index) =>
            {
                bool isNew = e.Version > (known ?? installed);
                return e with
                {
                    IsNew = isNew,
                    IsInstalled = e.Version == installed,
                    StartsOpen = index == 0 || (isNew && index < MaxOpen)
                };
            })
            .ToList();

    /// <summary>Newest first, exactly as the file lists them.</summary>
    internal static IReadOnlyList<ChangelogEntry> Parse(string markdown)
    {
        var entries = new List<ChangelogEntry>();
        List<ChangelogLine>? lines = null;
        bool continues = false; // the next plain line belongs to the paragraph or bullet above it

        foreach (string raw in markdown.Split('\n'))
        {
            string line = raw.TrimEnd();
            if (VersionHeading().Match(line) is { Success: true } version)
            {
                // Numbering restarted at 0.5.0 in July 2026. The series before it, which used some
                // of the same numbers, stays in the file only.
                var number = Version.Parse(version.Groups[1].ValueSpan);
                if (entries.Count > 0 && number >= entries[^1].Version) break;
                lines = [];
                entries.Add(new ChangelogEntry(number, version.Groups[2].Value, lines));
                continues = false;
                continue;
            }
            if (lines is null) continue; // the introduction above the first version
            if (line.Length == 0)
            {
                continues = false;
                continue;
            }

            string text = line.TrimStart();
            if (text.StartsWith('#'))
            {
                lines.Add(new ChangelogLine(ChangelogLineKind.Heading, Plain(text.TrimStart('#'))));
                continues = false;
            }
            else if (text.StartsWith("- ", StringComparison.Ordinal))
            {
                bool nested = line.Length - text.Length >= 2;
                lines.Add(new ChangelogLine(nested ? ChangelogLineKind.SubBullet : ChangelogLineKind.Bullet, Plain(text[2..])));
                continues = true;
            }
            else if (continues)
            {
                lines[^1] = lines[^1] with { Text = $"{lines[^1].Text} {Plain(text)}" };
            }
            else
            {
                lines.Add(new ChangelogLine(ChangelogLineKind.Text, Plain(text)));
                continues = true;
            }
        }
        return entries;
    }

    private static string Plain(string markdown) =>
        Link().Replace(markdown, "$1").Replace("**", "", StringComparison.Ordinal)
            .Replace("`", "", StringComparison.Ordinal).Trim();

    [GeneratedRegex(@"^## v?(\d{1,6}\.\d{1,6}\.\d{1,6})(?: - (.+))?$")]
    private static partial Regex VersionHeading();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")]
    private static partial Regex Link();
}
