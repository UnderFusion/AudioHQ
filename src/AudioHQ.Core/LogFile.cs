using System.Text;

namespace AudioHQ.Core;

/// <summary>
/// Append-only log file that keeps one rolling backup. The current size is cached so a
/// line costs no stat call; the handle is opened per write with read/write sharing so a
/// second process (relaunch, CLI) can append to the same file.
/// </summary>
internal sealed class LogFile
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly string _backupPath;
    private readonly long _maxBytes;
    private long _length;
    // After a failed rotation (file still locked) wait for this much more growth before
    // trying again, so a busy log does not attempt (and fail) a move on every line.
    private long _rotateRetryAt;

    public LogFile(string path, long maxBytes)
    {
        _path = path;
        _backupPath = Path.ChangeExtension(path, ".old.log");
        _maxBytes = maxBytes;
        _length = ExistingLength(path);
        DropOversizedBackup();
    }

    public void Append(string line)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(line);
        lock (_gate)
        {
            try
            {
                bool overLimit = _length + bytes.Length > _maxBytes;
                if (overLimit && _length >= _rotateRetryAt)
                {
                    if (TryRotate())
                    {
                        _length = 0;
                        _rotateRetryAt = 0;
                    }
                    else
                    {
                        _rotateRetryAt = _length + Math.Max(1, _maxBytes / 8);
                    }
                }

                // Opened per write: holding the handle open would block the other copy of
                // the app and would also block our own rotation.
                using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                stream.Write(bytes, 0, bytes.Length);
                _length += bytes.Length;
            }
            catch
            {
                // Logging must never take the caller down; the next line tries again.
            }
        }
    }

    private bool TryRotate()
    {
        try
        {
            File.Move(_path, _backupPath, overwrite: true);
            DropOversizedBackup();
            return true;
        }
        catch (FileNotFoundException)
        {
            // Nothing on disk yet, so starting fresh is already the rotated state.
            return true;
        }
        catch (IOException)
        {
            // Another process holds the file without delete sharing; retry later.
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Versions before 0.5.40 never limited the log, so the file being rotated can be
    /// hundreds of MB. Keeping it as the backup would defeat the limit.
    /// </summary>
    private void DropOversizedBackup()
    {
        if (ExistingLength(_backupPath) <= _maxBytes * 2) return;
        try
        {
            File.Delete(_backupPath);
        }
        catch (IOException)
        {
            // Open elsewhere; the next start or rotation tries again.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: never worth failing over.
        }
    }

    private static long ExistingLength(string filePath)
    {
        try
        {
            return File.Exists(filePath) ? new FileInfo(filePath).Length : 0;
        }
        catch
        {
            return 0;
        }
    }
}
