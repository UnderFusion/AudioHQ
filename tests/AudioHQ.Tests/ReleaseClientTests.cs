using System.Net;
using AudioHQ.App.Updates;

namespace AudioHQ.Tests;

public sealed class ReleaseClientTests
{
    [Fact]
    public async Task CheckUsesOfficialFeedAndLeavesAReleaseWithoutAssetsForManualInstallation()
    {
        using var http = new HttpClient(new FakeHandler(request =>
        {
            Assert.Equal("https://api.github.com/repos/UnderFusion/AudioHQ/releases/latest", request.RequestUri?.AbsoluteUri);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Headers.Authorization);
            Assert.Null(request.Content);
            Assert.Contains("AudioHQ/", request.Headers.UserAgent.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"tag_name":"v0.6.1","prerelease":false,"draft":false,"assets":[]}""")
            };
        }));
        var release = await new ReleaseClient(http).LatestAsync(default);
        Assert.Equal(new Version(0, 6, 1), release.Version);
        Assert.Null(release.Digest);
    }

    [Fact]
    public async Task RejectsRedirectOutsideReleaseHosts()
    {
        int calls = 0;
        using var http = new HttpClient(new FakeHandler(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.Found)
            {
                Headers = { Location = new Uri("https://example.org/replacement.zip") }
            };
        }));
        var release = new PortableRelease(new Version(0, 6, 0), 10, new string('a', 64));
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            new ReleaseClient(http).StageAsync(release, AppContext.BaseDirectory, default));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task NetworkErrorsCannotMasqueradeAsUpToDate(HttpStatusCode code)
    {
        using var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(code)));
        await Assert.ThrowsAsync<HttpRequestException>(() => new ReleaseClient(http).LatestAsync(default));
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
