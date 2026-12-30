using System;
using System.IO;
using System.Text.Json;
using AudioHQ.App;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public abstract class SettingsSandbox : IDisposable
{
    private readonly string _root;
    protected string FilePath { get; }

    protected SettingsSandbox()
    {
        _root = Path.Combine(
            FindProjectRoot(), ".claude-gui-temp", "scratch", "settings", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        FilePath = Path.Combine(_root, SettingsLocation.FileName);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover scratch folder is not worth failing a green test over.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: a handle may still be closing on Windows.
        }
    }

    private static string FindProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AudioHQ.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        return AppContext.BaseDirectory;
    }

    protected string BackupPath => SettingsFile.BackupPathFor(FilePath);

    protected void WriteLive(string json) => File.WriteAllText(FilePath, json);

    protected void WriteBackup(string json) => File.WriteAllText(BackupPath, json);
}
