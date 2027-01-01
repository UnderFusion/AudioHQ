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

        await updates.CheckOnStartupAsync();
        await changelog.LoadAsync();
        Assert.True(updates.ShowBanner);
        Assert.Equal("Update to v99.0.0", updates.InstallLabel);
        Assert.Equal("https://raw.githubusercontent.com/UnderFusion/AudioHQ/v99.0.0/CHANGELOG.md", requests[1]);
        Assert.Equal(2, requests.Count);
        Assert.Equal("Future.", changelog.Entries[0].Lines[0].Text);
        Assert.True(changelog.Entries[0].IsNew);
        Assert.Equal(Changelog.Bundled().Count + 1, changelog.Entries.Count);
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
        await updates.CheckOnStartupAsync();
        using var changelog = new ChangelogViewModel(updates, client);
        await changelog.LoadAsync();
        Assert.Contains("Could not load", changelog.Notice);
        Assert.Equal(Changelog.Bundled().Count, changelog.Entries.Count);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
