using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AudioHQ.Core;

namespace AudioHQ.App.Updates;

internal sealed class ReleaseClient(HttpClient client)
{
    // A slow connection may take as long as it needs, as long as the download keeps moving.
    private static readonly TimeSpan StallLimit = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan UnpackLimit = TimeSpan.FromMinutes(5);

    internal static ReleaseClient Default { get; } = new(new HttpClient(
        new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = Timeout.InfiniteTimeSpan });

    private async Task<HttpResponseMessage> GetAsync(Uri uri, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd($"AudioHQ/{AppVersion.Display}");
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
    }

    internal async Task<PortableRelease> LatestAsync(CancellationToken token) =>
        PortableRelease.Parse(await ReadAsync(
            new Uri($"https://api.github.com/repos/{PortableRelease.Repository}/releases/latest"), token).ConfigureAwait(false));

    internal async Task<string> ChangelogAsync(Version version, CancellationToken token) =>
        Encoding.UTF8.GetString(await ReadAsync(PortableRelease.Changelog(version), token).ConfigureAwait(false));

    private async Task<byte[]> ReadAsync(Uri uri, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        using var response = await GetAsync(uri, deadline.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(1024 * 1024, deadline.Token).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false);
    }

    internal static bool IsAssetLocation(Uri? uri) =>
        uri is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0 } &&
        uri.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com";

    internal async Task<StagedUpdate> StageAsync(PortableRelease release, string directory, CancellationToken token,
        IProgress<int>? percent = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(StallLimit);
        using var initial = await GetAsync(release.Download, deadline.Token).ConfigureAwait(false);
        using var redirect = initial.StatusCode is HttpStatusCode.Found or HttpStatusCode.TemporaryRedirect &&
            IsAssetLocation(initial.Headers.Location)
            ? await GetAsync(initial.Headers.Location!, deadline.Token).ConfigureAwait(false) : null;
        var response = redirect ?? initial;
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != release.Size)
            throw new InvalidDataException("Unexpected download size.");
        await using var source = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        return await UpdateArchive.StageAsync(release, source, directory, deadline.Token,
            new StallGuard(deadline, percent)).ConfigureAwait(false);
    }

    /// <summary>Every downloaded percent restarts the time limit.</summary>
    private sealed class StallGuard(CancellationTokenSource deadline, IProgress<int>? next) : IProgress<int>
    {
        public void Report(int value)
        {
            deadline.CancelAfter(value < 100 ? StallLimit : UnpackLimit);
            next?.Report(value);
        }
    }
}
