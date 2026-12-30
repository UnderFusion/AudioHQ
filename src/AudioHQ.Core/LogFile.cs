using System.Text;

namespace AudioHQ.Core;

/// <summary>
/// Append-only log file that keeps one rolling backup. The current size is cached so a
/// line costs no stat call; the handle is opened per write with read/write sharing so a
/// second process (relaunch, CLI) can append to the same file.
/// </summary>
internal sealed class LogFile(string path, long maxBytes)
{
    private readonly object _gate = new();
    private readonly string _backupPath = Path.ChangeExtension(path, ".old.log");
    private long _length = ExistingLength(path);
    // After a failed rotation (file still locked) wait for this much more growth before
    // trying again, so a busy log does not attempt (and fail) a move on every line.
    private long _rotateRetryAt;

    public void Append(string line)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(line);
        lock (_gate)
        {
            try
            {
                bool overLimit = _length + bytes.Length > maxBytes;
                if (overLimit && _length >= _rotateRetryAt)
                {
                    if (TryRotate())
                    {
                        _length = 0;
                        _rotateRetryAt = 0;
                    }
                    else
                    {
                        _rotateRetryAt = _length + Math.Max(1, maxBytes / 8);
                    }
                }

                // Opened per write: holding the handle open would block the other copy of
                // the app and would also block our own rotation.
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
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
            File.Move(path, _backupPath, overwrite: true);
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
