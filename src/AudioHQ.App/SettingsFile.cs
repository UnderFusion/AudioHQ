using System;
using System.IO;
using System.Text.Json;
using AudioHQ.Core;

namespace AudioHQ.App;

/// <summary>
/// Reads and writes the settings file at an explicit path: atomic temp-file swap on save,
/// a last-known-good .bak sibling, validation on load and recovery from that backup when the
/// live file is damaged (unreadable, empty, invalid JSON or JSON null).
///
/// The path is passed in rather than read from <see cref="SettingsLocation"/> so the rules can
/// be tested against disposable fixtures without touching the user's real settings.
/// </summary>
public static class SettingsFile
{
    /// <summary>Suffix of the recovery copy kept next to settings.json.</summary>
    public const string BackupSuffix = ".bak";

    private static string TempPath(string path) => $"{path}.{Guid.NewGuid():N}.tmp";

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    /// <summary>Backup path paired with a settings file (settings.json -> settings.json.bak).</summary>
    public static string BackupPathFor(string path) => path + BackupSuffix;

    /// <summary>
    /// Loads, validates and normalizes the settings at <paramref name="path"/>. Returns null
    /// when neither the file nor its backup holds readable settings (first run). A damaged
    /// live file is replaced with the backup copy so the next save cannot overwrite the good
    /// backup with the damaged contents. Never throws.
    /// </summary>
    public static MixerSettings? Load(string path)
    {
        var liveExists = File.Exists(path);
        if (TryRead(path, out var settings, out var error))
            return settings;

        var backupPath = BackupPathFor(path);
        var backupExists = File.Exists(backupPath);
        if (TryRead(backupPath, out var recovered, out var backupError))
        {
            RestoreBackup(path, backupPath);
            Log.Write($"MixerSettings: '{path}' was unusable ({error}); recovered from backup '{backupPath}'");
            return recovered;
        }

        // Stay quiet on a genuine first run (neither file exists).
        if (liveExists || backupExists)
            Log.Write($"MixerSettings: no usable settings at '{path}' ({error}) or backup '{backupPath}' ({backupError})");

        return null;
    }

    /// <summary>
    /// Atomically writes <paramref name="settings"/> to <paramref name="path"/>: serialize to a
    /// temp file in the same folder, flush to disk, then swap it in. When a file already exists
    /// it is kept as the .bak sibling before being replaced. Safe to call repeatedly; never throws.
    /// </summary>
    public static bool Save(MixerSettings settings, string path)
    {
        var temp = TempPath(path);
        try
        {
            // %APPDATA%\AudioHQ does not exist on a first run, and the temp file lands inside it.
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, settings, WriteOptions);
                // Force the bytes to disk before the swap, or a crash right after Replace can
                // leave an entry pointing at unwritten data.
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
                // destinationBackupFileName: the previous settings.json survives as the .bak
                // copy, which Load falls back to if the fresh file ever turns out unreadable.
                File.Replace(temp, path, BackupPathFor(path), ignoreMetadataErrors: true);
            else
                File.Move(temp, path);

            Log.Write($"MixerSettings: saved {settings.Channels?.Count ?? 0} channels");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"MixerSettings.Save FAILED: {ex}");
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (Exception cleanupEx)
            {
                Log.Write($"MixerSettings: temp cleanup failed: {cleanupEx.Message}");
            }
            return false;
        }
    }

    /// <summary>
    /// Reads and validates one file. Returns false (with a short reason) when it is missing,
    /// empty, damaged or JSON null. Successful results are already normalized.
    /// </summary>
    private static bool TryRead(string path, out MixerSettings? settings, out string error)
    {
        settings = null;
        if (!File.Exists(path))
        {
            error = "missing";
            return false;
        }

        try
        {
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "empty file";
                return false;
            }

            var parsed = JsonSerializer.Deserialize<MixerSettings>(json);
            if (parsed is null)
            {
                error = "JSON null";
                return false;
            }

            MixerSettingsSanitizer.Normalize(parsed);
            settings = parsed;
            error = "";
            return true;
        }
        catch (Exception ex)
        {
            // Invalid/truncated JSON, wrong shape, IO errors: all mean "this copy is unusable".
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Puts a validated backup back in place as the live file (best effort).</summary>
    private static void RestoreBackup(string path, string backupPath)
    {
        var temp = TempPath(path);
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.Copy(backupPath, temp, overwrite: true);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"MixerSettings: could not put backup back at '{path}': {ex.Message}");
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (Exception cleanupEx)
            {
                Log.Write($"MixerSettings: restore temp cleanup failed: {cleanupEx.Message}");
            }
        }
    }
}
