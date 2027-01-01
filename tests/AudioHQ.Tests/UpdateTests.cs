using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AudioHQ.App;
using AudioHQ.App.Updates;
using AudioHQ.App.ViewModels;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly string _directory = Directory.CreateDirectory(Path.Combine(
        AppContext.BaseDirectory, "update-tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static byte[] Feed(string tag = "v0.5.99", bool draft = false, bool preview = false,
        string? digest = null, long size = 100, string? url = null) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            tag_name = tag, draft, prerelease = preview,
            assets = new[] { new
            {
                name = "AudioHQ-0.5.99-win-x64-portable.zip", size,
                digest = digest ?? "sha256:" + new string('b', 64),
                browser_download_url = url ?? "https://github.com/UnderFusion/AudioHQ/releases/download/v0.5.99/AudioHQ-0.5.99-win-x64-portable.zip"
            } }
        });

    [Fact]
    public void OnlyStableNumericVersionsAreEligible()
    {
        var release = PortableRelease.Parse(Feed());
        Assert.NotNull(release.Digest);
        Assert.True(release.Version > new Version(0, 5, 9));
        Assert.True(release.Version < new Version(0, 6, 0));
        Assert.Throws<InvalidDataException>(() => PortableRelease.Parse(Feed(draft: true)));
        Assert.Throws<InvalidDataException>(() => PortableRelease.Parse(Feed(preview: true)));
        Assert.Throws<InvalidDataException>(() => PortableRelease.Parse(Feed("v0.5.99-rc1")));
        Assert.Throws<InvalidDataException>(() => PortableRelease.Parse(Feed("v1.2.3.4")));
        Assert.Throws<InvalidDataException>(() => PortableRelease.Parse(Feed("v01.2.3")));
        Assert.False(PortableInstaller.Supported);
        Assert.False(new MixerSettings().CheckForUpdatesOnStartup);
    }

    [Fact]
    public void MissingOrUntrustedAssetsAllowCheckOnly()
    {
        Assert.Null(PortableRelease.Parse(Feed("v0.6.0")).Digest);
        Assert.Null(PortableRelease.Parse(Feed(digest: "sha256:foo")).Digest);
        Assert.Null(PortableRelease.Parse(Feed(digest: "sha256:" + new string('z', 64))).Digest);
        Assert.Null(PortableRelease.Parse(Feed(size: 0)).Digest);
        Assert.Null(PortableRelease.Parse(Feed(size: long.MaxValue)).Digest);
        Assert.Null(PortableRelease.Parse(Feed(url: "https://example.org/AudioHQ.exe")).Digest);
    }

    [Theory]
    [InlineData("https://release-assets.githubusercontent.com/download?abc", true)]
    [InlineData("https://objects.githubusercontent.com/download", true)]
    [InlineData("https://objects.githubusercontent.com.example.org/download", false)]
    [InlineData("http://release-assets.githubusercontent.com/download", false)]
    [InlineData("https://example.org@objects.githubusercontent.com/download", false)]
    [InlineData("https://objects.githubusercontent.com:888/download", false)]
    public void OnlyExpectedHttpsAssetHostsAreAllowed(string url, bool accepted) =>
        Assert.Equal(accepted, ReleaseClient.IsAssetLocation(new Uri(url)));

    private static byte[] Package(string name, bool extra = false)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (extra) archive.CreateEntry("wrong.exe");
            using var target = archive.CreateEntry(name).Open();
            using var source = File.OpenRead(typeof(MixerSettings).Assembly.Location);
            source.CopyTo(target);
        }
        return buffer.ToArray();
    }

    [Theory]
    [InlineData("../AudioHQ.exe", false)]
    [InlineData("folder/AudioHQ.exe", true)]
    [InlineData("folder/AudioHQ.exe.config", false)]
    public void UnexpectedArchiveEntriesAreRejected(string name, bool extra)
    {
        using var buffer = new MemoryStream(Package(name, extra));
        using var zip = new ZipArchive(buffer);
        Assert.Throws<InvalidDataException>(() => UpdateArchive.GetExecutable(zip, "folder"));
    }

    [Fact]
    public async Task VerifiedPackageStagesOnlyTheExpectedFile()
    {
        var version = Version.Parse(AppVersion.Display);
        byte[] zip = Package($"AudioHQ-{version}-win-x64/AudioHQ.exe");
        var release = new PortableRelease(version, zip.Length, Convert.ToHexString(SHA256.HashData(zip)));
        using var data = new MemoryStream(zip);
        var seen = new LastPercent();
        var staged = await UpdateArchive.StageAsync(release, data, _directory, CancellationToken.None, seen);
        Assert.Equal(100, seen.Last);
        Assert.Equal(staged.Path, Assert.Single(Directory.GetFiles(_directory)));
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(typeof(MixerSettings).Assembly.Location)), staged.Hash);
        Assert.Equal(File.ReadAllBytes(typeof(MixerSettings).Assembly.Location), File.ReadAllBytes(staged.Path));
    }

    private sealed class LastPercent : IProgress<int>
    {
        public int Last { get; private set; } = -1;

        public void Report(int value)
        {
            Assert.True(value > Last);
            Last = value;
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task TruncatedOversizedOrCorruptPayloadLeavesNoFiles(int delta)
    {
        using var bytes = new MemoryStream(Encoding.UTF8.GetBytes("invalid payload"));
        var release = PortableRelease.Parse(Feed(size: bytes.Length + delta));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            UpdateArchive.StageAsync(release, bytes, _directory, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task MismatchedExecutableVersionFailsAfterValidChecksum()
    {
        byte[] zip = Package("AudioHQ-8.8.8-win-x64/AudioHQ.exe");
        var release = new PortableRelease(new Version(8, 8, 8), zip.Length, Convert.ToHexString(SHA256.HashData(zip)));
        using var data = new MemoryStream(zip);
        await Assert.ThrowsAsync<InvalidDataException>(() => UpdateArchive.StageAsync(release, data, _directory, default));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplacesExecutableAndRestoresPreviousOnLaunchFailure(bool success)
    {
        string helper = Path.Combine(_directory, "helper");
        string target = Path.Combine(_directory, "AudioHQ.exe");
        File.WriteAllText(helper, "new");
        File.WriteAllText(target, "old");
        if (success)
        {
            PortableInstaller.Install(helper, target, () => true);
            Assert.Equal("old", File.ReadAllText(target + ".bak"));
        }
        else
            Assert.Throws<InvalidOperationException>(() => PortableInstaller.Install(helper, target, () => false));
        Assert.Equal(success ? "new" : "old", File.ReadAllText(target));
        Assert.False(File.Exists(helper + ".tmp"));
    }

    [Fact]
    public async Task WaitsForAnExecutableThatIsStillLocked()
    {
        string helper = Path.Combine(_directory, "helper");
        string target = Path.Combine(_directory, "AudioHQ.exe");
        File.WriteAllText(helper, "new");
        File.WriteAllText(target, "old");
        var scanner = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);
        var install = Task.Run(() => PortableInstaller.Install(helper, target, () => true));
        await Task.Delay(400);
        Assert.False(install.IsCompleted);
        await scanner.DisposeAsync();
        await install;
        Assert.Equal("new", File.ReadAllText(target));
        Assert.Equal("old", File.ReadAllText(target + ".bak"));
    }

    [Fact]
    public void OnlyAbandonedInstallersAreCleanedUp()
    {
        string abandoned = Path.Combine(_directory, $"AudioHQ.Update-{Guid.NewGuid():N}.exe");
        string[] kept = ["AudioHQ.exe", "AudioHQ.exe.bak", "AudioHQ.Update-notes.exe", Path.GetFileName(abandoned) + ".tmp"];
        foreach (string name in kept.Append(Path.GetFileName(abandoned))) File.WriteAllText(Path.Combine(_directory, name), "");
        PortableInstaller.CleanUpLeftovers(_directory);
        Assert.Equal(kept.Order(StringComparer.Ordinal),
            Directory.GetFiles(_directory).Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void WatchdogScansLessOftenOnlyWhenNotificationsWork()
    {
        Assert.Equal(4, Enumerable.Range(1, 20).Count(i => DeviceMonitor.NeedsScan(true, i)));
        Assert.All(Enumerable.Range(1, 20), i => Assert.True(DeviceMonitor.NeedsScan(false, i)));
    }
}
