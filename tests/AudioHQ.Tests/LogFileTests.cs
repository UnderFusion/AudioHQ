using System;
using System.IO;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class LogFileTests : IDisposable
{
    private readonly string _root;
    private readonly string _path;
    private readonly string _backupPath;

    public LogFileTests()
    {
        _root = Path.Combine(AppContext.BaseDirectory, "logfile-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _path = Path.Combine(_root, "audiohq.log");
        _backupPath = Path.Combine(_root, "audiohq.old.log");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A lingering handle is not worth failing a green test over.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: a handle may still be closing on Windows.
        }
    }

    [Fact]
    public void AppendWritesAndRotatesWhenTheNextLineExceedsTheLimit()
    {
        File.WriteAllText(_path, "old\n");
        var log = new LogFile(_path, 12);

        log.Append("12345\n");      // 4 + 6 = 10, still under the limit
        log.Append("67890\n");      // 10 + 6 = 16, rotates first

        Assert.Equal("67890\n", File.ReadAllText(_path));
        Assert.Equal("old\n12345\n", File.ReadAllText(_backupPath));
    }

    [Fact]
    public void ExistingFileLengthCountsTowardTheLimitWithoutAStatPerLine()
    {
        File.WriteAllText(_path, "12345");
        var log = new LogFile(_path, 10);

        log.Append("6789");         // 9 bytes: fits
        log.Append("X");            // exactly 10 bytes: still fits
        Assert.Equal("123456789X", File.ReadAllText(_path));
        Assert.False(File.Exists(_backupPath));

        log.Append("Y");            // 11 bytes: rotates
        Assert.Equal("Y", File.ReadAllText(_path));
        Assert.Equal("123456789X", File.ReadAllText(_backupPath));
    }

    [Fact]
    public void OversizedFileAtStartupRotatesOnFirstAppend()
    {
        File.WriteAllText(_path, new string('x', 200));
        var log = new LogFile(_path, 100);

        log.Append("fresh\n");

        Assert.Equal("fresh\n", File.ReadAllText(_path));
        Assert.Equal(new string('x', 200), File.ReadAllText(_backupPath));
    }

    [Fact]
    public void HugeLogFromAnOldVersionIsNotKeptAsTheBackup()
    {
        File.WriteAllText(_path, new string('x', 201));
        var log = new LogFile(_path, 100);

        log.Append("fresh\n");

        Assert.Equal("fresh\n", File.ReadAllText(_path));
        Assert.False(File.Exists(_backupPath));
    }

    [Fact]
    public void HugeBackupLeftByAnEarlierRotationIsRemovedAtStartup()
    {
        File.WriteAllText(_path, "current");
        File.WriteAllText(_backupPath, new string('x', 201));

        _ = new LogFile(_path, 100);

        Assert.Equal("current", File.ReadAllText(_path));
        Assert.False(File.Exists(_backupPath));
    }

    [Fact]
    public void RotationOverwritesTheSingleBackup()
    {
        File.WriteAllText(_backupPath, "stale");
        var log = new LogFile(_path, 10);

        log.Append("123456");
        log.Append("abcdef");       // 6 + 6 = 12, rotates

        Assert.Equal("abcdef", File.ReadAllText(_path));
        Assert.Equal("123456", File.ReadAllText(_backupPath));
    }

    [Fact]
    public void FailedRotationKeepsAppendingAndRetriesOnlyAfterAnEighthOfTheLimit()
    {
        const long maxBytes = 80;
        var log = new LogFile(_path, maxBytes);
        log.Append(new string('a', 80));
        Assert.False(File.Exists(_backupPath));

        // Read/write sharing lets Appends through but denies delete, so the move fails.
        using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            log.Append("bb");       // rotation fails at 80; retry is due at 90
            Assert.False(File.Exists(_backupPath));
            Assert.Equal(82, new FileInfo(_path).Length);
        }

        log.Append("cccc");         // 86: no retry yet
        Assert.False(File.Exists(_backupPath));
        Assert.Equal(86, new FileInfo(_path).Length);

        log.Append("dddd");         // 90: still below the retry check before writing
        Assert.False(File.Exists(_backupPath));
        Assert.Equal(90, new FileInfo(_path).Length);

        log.Append("e");            // 90 >= 90: rotates, fresh file starts with this line
        Assert.Equal("e", File.ReadAllText(_path));
        Assert.Equal(90, new FileInfo(_backupPath).Length);
    }

    [Fact]
    public void AppendClosesItsHandleBetweenLines()
    {
        var log = new LogFile(_path, 100);

        log.Append("one");
        using (new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            // Exclusive open succeeds only when Append did not keep a handle open.
        }
        log.Append("two");

        Assert.Equal("onetwo", File.ReadAllText(_path));
    }

    [Fact]
    public void TwoWritersShareTheLogFile()
    {
        var first = new LogFile(_path, 1000);
        var second = new LogFile(_path, 1000);

        first.Append("a");
        second.Append("b");

        Assert.Equal("ab", File.ReadAllText(_path));
    }

    [Fact]
    public void AppendNeverThrowsWhenThePathIsUnavailable()
    {
        string missing = Path.Combine(_root, "missing", "audiohq.log");
        var log = new LogFile(missing, 100);

        log.Append("line");

        Assert.False(File.Exists(missing));
    }
}
