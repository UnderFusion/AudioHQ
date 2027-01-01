using System;
using System.Buffers;
using System.IO;
using System.Text.Json;

namespace AudioHQ.App.Updates;

/// <summary>Stable release metadata. Never use a server-supplied filename or URL as a local path.</summary>
internal sealed record PortableRelease(Version Version, long Size, string? Digest)
{
    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");
    internal const string Repository = "UnderFusion/AudioHQ";
    internal const long MaxBytes = 200L * 1024 * 1024;
    internal string Folder => $"AudioHQ-{Version}-win-x64";
    internal string Archive => $"{Folder}-portable.zip";
    internal Uri Download => new($"https://github.com/{Repository}/releases/download/v{Version}/{Archive}");

    /// <summary>The changelog exactly as it was when that version was released.</summary>
    internal static Uri Changelog(Version version) =>
        new($"https://raw.githubusercontent.com/{Repository}/v{version}/CHANGELOG.md");

    internal static PortableRelease Parse(ReadOnlyMemory<byte> json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string? tag = root.GetProperty("tag_name").GetString();
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean() ||
            tag is not ['v', ..] || !Version.TryParse(tag.AsSpan(1), out var version) ||
            version.Build < 0 || version.Revision >= 0 || tag != $"v{version}")
            throw new InvalidDataException("Expected a stable AudioHQ release.");

        var release = new PortableRelease(version, 0, null);
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != release.Archive) continue;
            if (asset.GetProperty("browser_download_url").GetString() != release.Download.AbsoluteUri ||
                !asset.TryGetProperty("digest", out var value) || value.GetString() is not { Length: 71 } digest ||
                !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                digest.AsSpan(7).ContainsAnyExcept(HexDigits)) break;

            long size = asset.GetProperty("size").GetInt64();
            if (size is > 0 and <= MaxBytes)
                return release with { Size = size, Digest = digest[7..] };
        }

        // A release can be published before the portable asset finishes uploading.
        return release;
    }
}
