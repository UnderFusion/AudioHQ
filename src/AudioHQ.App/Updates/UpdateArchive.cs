using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using AudioHQ.Core;

namespace AudioHQ.App.Updates;

internal sealed record StagedUpdate(string Path, byte[] Hash);

internal static class UpdateArchive
{
    internal static async Task<StagedUpdate> StageAsync(PortableRelease release, Stream source,
        string directory, CancellationToken token, IProgress<int>? percent = null)
    {
        if (release.Digest is null || release.Size is <= 0 or > PortableRelease.MaxBytes)
            throw new InvalidDataException("No verifiable portable package.");

        string stem = Path.Combine(directory, $"AudioHQ.Update-{Guid.NewGuid():N}");
        await using var zip = new FileStream(stem + ".zip", FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        await CopyExactAsync(source, zip, release.Size, token, percent: percent).ConfigureAwait(false);
        zip.Position = 0;
        var digest = await SHA256.HashDataAsync(zip, token).ConfigureAwait(false);
        if (!release.Digest.Equals(Convert.ToHexString(digest), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Release checksum mismatch.");

        zip.Position = 0;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        var entry = GetExecutable(archive, release.Folder);
        string path = stem + ".exe";
        bool created = false;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous))
            {
                created = true;
                await using var input = entry.Open();
                await CopyExactAsync(input, output, entry.Length, token, hash).ConfigureAwait(false);
                output.Flush(flushToDisk: true);
            }
            if (FileVersionInfo.GetVersionInfo(path).ProductVersion?.Split('+')[0] != release.Version.ToString())
                throw new InvalidDataException("The executable does not match the announced version.");
            return new StagedUpdate(path, hash.GetHashAndReset());
        }
        catch
        {
            if (created) TryDelete(path);
            throw;
        }
    }

    internal static ZipArchiveEntry GetExecutable(ZipArchive zip, string folder)
    {
        if (zip.Entries.Count != 1 || zip.Entries[0] is not { Length: > 0 and <= PortableRelease.MaxBytes } exe ||
            exe.FullName.Replace('\\', '/') != $"{folder}/AudioHQ.exe")
            throw new InvalidDataException("Unexpected portable archive layout.");
        return exe;
    }

    private static async Task CopyExactAsync(Stream input, Stream output, long expected, CancellationToken token,
        IncrementalHash? hash = null, IProgress<int>? percent = null)
    {
        byte[] buffer = new byte[65536];
        long total = expected;
        int reported = -1;
        int count;
        while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            expected -= count;
            if (expected < 0) throw new InvalidDataException("Update exceeds declared size.");
            hash?.AppendData(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            int done = (int)((total - expected) * 100 / total);
            if (done != reported) percent?.Report(reported = done);
        }
        if (expected != 0) throw new InvalidDataException("Incomplete update.");
    }

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) { Log.Write($"Update cleanup failed: {ex.Message}"); }
    }
}
