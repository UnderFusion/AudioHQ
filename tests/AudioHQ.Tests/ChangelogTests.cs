using System.Net;
using AudioHQ.App;
using AudioHQ.App.Updates;
using AudioHQ.App.ViewModels;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class ChangelogTests
{
    private const string Sample = """
        # Changelog

        Introduction that is not part of any version.

        ## 0.6.1 - 2026-12-31

        - First change that
          wraps over two lines.
          - A **nested** detail in `code`.

        ### Fixed

        Plain paragraph with a [link](https://example.org/a).

        ## 0.6.0 - 2026-12-30

        - Older.

        ## 0.6.5 - 2026-07-09

        - From the earlier numbering.
        """;

    [Fact]
    public void ReadsVersionsAndJoinsWrappedLines()
    {
        // Git may check the file out with either line ending.
        foreach (string text in new[] { Sample.ReplaceLineEndings("\n"), Sample.ReplaceLineEndings("\r\n") })
        {
            var entries = Changelog.Parse(text);
            Assert.Equal([new Version(0, 6, 1), new Version(0, 6, 0)], entries.Select(e => e.Version));
            Assert.Equal("2026-12-31", entries[0].Date);
            Assert.Equal(
            [
                new(ChangelogLineKind.Bullet, "First change that wraps over two lines."),
                new(ChangelogLineKind.SubBullet, "A nested detail in code."),
                new(ChangelogLineKind.Heading, "Fixed"),
                new(ChangelogLineKind.Text, "Plain paragraph with a link."),
            ], entries[0].Lines);
        }
    }

    [Fact]
    public void TheBuiltInChangelogStartsWithTheRunningVersion()
    {
        var entries = Changelog.Bundled();
        Assert.Equal(AppVersion.Display, entries[0].Version.ToString());
        Assert.Equal(new Version(0, 5, 0), entries[^1].Version);
        Assert.All(entries, e => Assert.NotEmpty(e.Lines));
    }

    [Fact]
    public void OnlyNewerVersionsComeFromTheDownloadedChangelog()
    {
        static ChangelogEntry Entry(int build, string date) => new(new Version(1, 0, build), date, []);
        var combined = Changelog.Combine([Entry(3, "new"), Entry(2, "new"), Entry(1, "new")],
            [Entry(2, "old"), Entry(1, "old")], new Version(1, 0, 2));
        Assert.Equal(["new", "old", "old"], combined.Select(e => e.Date));
        Assert.Equal([true, false, false], combined.Select(e => e.IsNew));
        Assert.Equal([false, true, false], combined.Select(e => e.IsInstalled));
        Assert.Equal([true, false, false], combined.Select(e => e.StartsOpen));

        // Right after an update everything since the previous version is new.
        combined = Changelog.Combine([], [Entry(5, ""), Entry(4, ""), Entry(3, ""), Entry(2, ""), Entry(1, "")],
            new Version(1, 0, 5), new Version(1, 0, 1));
        Assert.Equal([true, true, true, true, false], combined.Select(e => e.IsNew));
        Assert.Equal([true, true, true, false, false], combined.Select(e => e.StartsOpen));
    }

    [Fact]
    public void OlderVersionsAreAddedOnRequest()
    {
        using var updates = new UpdateViewModel(new MixerSettings(), () => true);
        using var changelog = new ChangelogViewModel(updates);
        Assert.Equal(8, changelog.Entries.Count);
        Assert.True(changelog.Entries[0].StartsOpen);
        Assert.All(changelog.Entries.Skip(1), e => Assert.False(e.StartsOpen));
        Assert.All(changelog.Entries, e => Assert.NotEqual("", e.Summary));

        var first = changelog.Entries[0];
        while (changelog.HasOlder) changelog.ShowOlderCommand.Execute(null);
        Assert.Same(first, changelog.Entries[0]);
        Assert.Equal(Changelog.Bundled().Select(e => e.Version), changelog.Entries.Select(e => e.Version));
    }

    [Theory]
    [InlineData(null, false, false)] // first start ever, or a version that left no record
    [InlineData(null, true, true)]
    [InlineData("0.0.1", false, true)]
    [InlineData("99.0.0", false, false)]
    public void TheFirstStartOfANewerVersionIsNoticedOnce(string? last, bool restarted, bool expected)
    {
        int saves = 0;
        var settings = new MixerSettings { LastVersion = last };
        using var updates = new UpdateViewModel(settings, () => ++saves > 0);
        Assert.Equal(expected, updates.RecordVersion(restarted));
        Assert.Equal(last == "0.0.1" ? new Version(0, 0, 1) : null, updates.UpdatedFrom);
        Assert.Equal(AppVersion.Display, settings.LastVersion);
        Assert.False(updates.RecordVersion(restarted));
        Assert.Equal(1, saves);
    }

    [Fact]
    public async Task RepeatedChecksAreSpacedAndRespectADismissedBanner()
    {
        string version = "99.0.0";
        int requests = 0;
        bool online = true;
        using var http = new HttpClient(new Handler(_ =>
        {
            requests++;
            return online ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Release(version)) }
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }));
        var settings = new MixerSettings();
        using var updates = new UpdateViewModel(settings, () => true, new ReleaseClient(http));
        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await updates.CheckIfDueAsync(now);
        Assert.Equal(0, requests); // opt-in

        settings.CheckForUpdatesOnStartup = true;
        await updates.CheckIfDueAsync(now);
        await updates.CheckIfDueAsync(now.AddHours(5));
        Assert.Equal(1, requests);
        Assert.True(updates.ShowBanner);
        string shown = updates.Status;

        updates.DismissCommand.Execute(null);
        online = false;
        await updates.CheckIfDueAsync(now.AddHours(7));
        Assert.Equal(shown, updates.Status); // a failed repeat leaves the known update alone
        Assert.True(updates.HasUpdate);

        online = true;
        await updates.CheckIfDueAsync(now.AddHours(7.5)); // and is retried soon
        Assert.Equal(3, requests);
        Assert.False(updates.ShowBanner);

        version = "99.0.1";
        await updates.CheckIfDueAsync(now.AddHours(14));
        Assert.True(updates.ShowBanner);
        Assert.Contains("99.0.1", updates.Status);
    }

    private static string Release(string version)
    {
        string name = $"AudioHQ-{version}-win-x64-portable.zip";
        return $$"""
            {"tag_name":"v{{version}}","prerelease":false,"draft":false,"assets":[{"name":"{{name}}","size":100,
            "digest":"sha256:{{new string('b', 64)}}",
            "browser_download_url":"https://github.com/UnderFusion/AudioHQ/releases/download/v{{version}}/{{name}}"}]}
            """;
    }

    [Fact]
    public async Task AStartupCheckShowsTheBannerAndTheNewNotes()
    {
        var requests = new List<string>();
        using var http = new HttpClient(new Handler(request =>
        {
            requests.Add(request.RequestUri!.AbsoluteUri);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri.Host == "api.github.com"
                    ? """{"tag_name":"v99.0.0","prerelease":false,"draft":false,"assets":[]}"""
                    : "## 99.0.0 - 2099-01-01\n\n- Future.\n\n## 0.1.0 - 2000-01-01\n\n- Past.\n")
            };
        }));
        var client = new ReleaseClient(http);
        using var updates = new UpdateViewModel(new MixerSettings { CheckForUpdatesOnStartup = true }, () => true, client);
        using var changelog = new ChangelogViewModel(updates, client);
        await changelog.LoadAsync();
        Assert.Empty(requests); // nothing is fetched without an update
        Assert.False(updates.ShowBanner);

        await updates.CheckIfDueAsync(DateTime.UtcNow);
        await changelog.LoadAsync();
        Assert.True(updates.ShowBanner);
        Assert.Equal("Update to v99.0.0", updates.InstallLabel);
        Assert.Equal("https://raw.githubusercontent.com/UnderFusion/AudioHQ/v99.0.0/CHANGELOG.md", requests[1]);
        Assert.Equal(2, requests.Count);
        Assert.Equal("Future.", changelog.Entries[0].Lines[0].Text);
        Assert.True(changelog.Entries[0].IsNew);
        Assert.Equal(Changelog.Bundled()[0].Version, changelog.Entries[1].Version);
        Assert.Equal("", changelog.Notice);

        updates.DismissCommand.Execute(null);
        Assert.False(updates.ShowBanner);
        Assert.True(updates.HasUpdate);
    }

    [Fact]
    public async Task AFailedDownloadKeepsTheBuiltInHistory()
    {
        using var http = new HttpClient(new Handler(request => request.RequestUri!.Host == "api.github.com"
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"tag_name":"v99.0.0","prerelease":false,"draft":false,"assets":[]}""")
            }
            : new HttpResponseMessage(HttpStatusCode.NotFound)));
        var client = new ReleaseClient(http);
        using var updates = new UpdateViewModel(new MixerSettings { CheckForUpdatesOnStartup = true }, () => true, client);
        await updates.CheckIfDueAsync(DateTime.UtcNow);
        using var changelog = new ChangelogViewModel(updates, client);
        await changelog.LoadAsync();
        Assert.Contains("Could not load", changelog.Notice);
        Assert.Equal(Changelog.Bundled()[0].Version, changelog.Entries[0].Version);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
