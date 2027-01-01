using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using AudioHQ.Core;

namespace AudioHQ.App.Updates;

/// <summary>The verified new single-file app doubles as the installer while the old app exits.</summary>
internal static class PortableInstaller
{
    private const string Apply = "--apply-update";
    private const string Cleanup = "--finish-update";

    /// <summary>
    /// The downloaded app replaces AudioHQ.exe and needs nothing from the copy it replaces, so a
    /// build from source can update too. Its next build simply puts its own exe back.
    /// </summary>
    internal static bool Supported =>
        string.Equals(Path.GetFileName(Environment.ProcessPath), "AudioHQ.exe", StringComparison.OrdinalIgnoreCase);

    internal static bool IsSourceBuild => !IsPortable;

    private static bool IsPortable
    {
        get
        {
#if PORTABLE_BUILD
            return true;
#else
            return false;
#endif
        }
    }

    private static string EventName(Guid key) => $"Local\\AudioHQ-Update-{key:N}";
    private static string HelperName(Guid key) => $"AudioHQ.Update-{key:N}.exe";

    private static Process Start(string path, string mode, Guid key) =>
        Process.Start(new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            WorkingDirectory = AppContext.BaseDirectory,
            ArgumentList = { mode, Environment.ProcessId.ToString(CultureInfo.InvariantCulture), key.ToString("N") }
        }) ?? throw new InvalidOperationException("Failed to start AudioHQ.");

    internal static async Task HandoffAsync(StagedUpdate staged, CancellationToken token)
    {
        string name = Path.GetFileNameWithoutExtension(staged.Path);
        Guid key = Guid.ParseExact(name["AudioHQ.Update-".Length..], "N");
        if (!Supported || staged.Path != Path.Combine(AppContext.BaseDirectory, HelperName(key)))
            throw new InvalidOperationException("The update must be beside AudioHQ.exe.");

        using var ready = new EventWaitHandle(false, EventResetMode.AutoReset, EventName(key), out bool created);
        if (!created) throw new InvalidOperationException("An update is already in progress.");
        using var commit = new EventWaitHandle(false, EventResetMode.AutoReset, EventName(key) + "-commit", out created);
        if (!created) throw new InvalidOperationException("The update signal already exists.");
        await using var locked = File.Open(staged.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var digest = await SHA256.HashDataAsync(locked, token);
        if (!digest.AsSpan().SequenceEqual(staged.Hash))
            throw new InvalidDataException("The staged executable changed.");
        token.ThrowIfCancellationRequested();
        using var helper = Start(staged.Path, Apply, key);
        // An antivirus may scan the new program before it lets it run.
        if (!await Task.Run(() => ready.WaitOne(TimeSpan.FromSeconds(60)), CancellationToken.None))
            throw new TimeoutException("The update helper did not start.");
        token.ThrowIfCancellationRequested();
        commit.Set();
        Log.Write("Update helper ready, closing the mixer");
    }

    internal static bool IsRestart(string[] args) => Supported && args is [Cleanup, _, _];

    internal static void ConfirmStartup(string[] args)
    {
        if (!IsRestart(args) || !Guid.TryParseExact(args[2], "N", out var key)) return;
        if (!EventWaitHandle.TryOpenExisting(EventName(key) + "-started", out var started)) return;
        using (started) started.Set();
    }

    internal static bool HandleStartup(string[] args)
    {
        if (args.Length == 0 || args[0] is not (Apply or Cleanup)) return false;
        if (args.Length != 3 || !int.TryParse(args[1], CultureInfo.InvariantCulture, out int pid) ||
            !Guid.TryParseExact(args[2], "N", out var key)) return true;

        string folder = AppContext.BaseDirectory;
        string helper = Path.Combine(folder, HelperName(key));
        if (args[0] == Cleanup)
        {
            if (Supported) _ = Task.Run(() => CleanUpHelper(helper, pid));
            return false;
        }

        string target = Path.Combine(folder, "AudioHQ.exe");
        bool closed = false;
        try
        {
            if (!IsPortable || !string.Equals(Environment.ProcessPath, helper, StringComparison.OrdinalIgnoreCase)) return true;
            using var parent = Process.GetProcessById(pid);
            if (!string.Equals(parent.MainModule?.FileName, target, StringComparison.OrdinalIgnoreCase)) return true;
            using var ready = EventWaitHandle.OpenExisting(EventName(key));
            using var commit = EventWaitHandle.OpenExisting(EventName(key) + "-commit");
            ready.Set();
            if (!commit.WaitOne(TimeSpan.FromSeconds(25))) return true;
            if (!parent.WaitForExit(30000)) throw new TimeoutException("AudioHQ is still running.");
            closed = true;
            Install(helper, target, () => LaunchAndCheck(target, key));
        }
        catch (Exception ex)
        {
            Log.Write($"Update installation failed: {ex.Message}");
            MessageWindow.ShowError("Update failed", (closed && RestartPrevious(helper, target, key)
                ? "AudioHQ is running its previous version again."
                : "Check AudioHQ.exe and its backup before restarting.") + $"\n{ex.Message}");
        }
        return true;
    }

    /// <summary>A failed update must not leave the user without sound until they restart the app.</summary>
    private static bool RestartPrevious(string helper, string target, Guid key)
    {
        try
        {
            static string? Product(string path) => FileVersionInfo.GetVersionInfo(path).ProductVersion;
            if (Product(target) == Product(helper)) return false; // the failed version is still in place
            using var previous = Start(target, Cleanup, key);
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"Could not restart the previous version: {ex.Message}");
            return false;
        }
    }

    /// <summary>Removes installers an interrupted update left behind. One still running is locked.</summary>
    internal static void CleanUpLeftovers(string folder)
    {
        try
        {
            foreach (string path in Directory.EnumerateFiles(folder, "AudioHQ.Update-*.exe"))
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path)["AudioHQ.Update-".Length..], "N", out _))
                    UpdateArchive.TryDelete(path);
        }
        catch (Exception ex) { Log.Write($"Update cleanup skipped: {ex.Message}"); }
    }

    private static bool LaunchAndCheck(string target, Guid key)
    {
        using var started = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(key) + "-started");
        using var updated = Start(target, Cleanup, key);
        // Wake on either startup confirmation or exit, including a clean exit before
        // the UI was initialized. Never replace a live process on a slow machine.
        using var exited = new ManualResetEvent(false);
        updated.Exited += (_, _) =>
        {
            try { exited.Set(); }
            catch (ObjectDisposedException) { /* Already acknowledged startup. */ }
        };
        updated.EnableRaisingEvents = true;
        int outcome = WaitHandle.WaitAny([started, exited], TimeSpan.FromSeconds(45));
        if (outcome == 0) return true;
        if (updated.HasExited) return false;
        Log.Write("Update startup confirmation timed out. Preserving the running process and backup.");
        return true;
    }

    private static void CleanUpHelper(string helper, int pid)
    {
        try
        {
            using var installer = Process.GetProcessById(pid);
            if (!string.Equals(installer.MainModule?.FileName, helper, StringComparison.OrdinalIgnoreCase) ||
                !installer.WaitForExit(60000)) return;
        }
        catch (ArgumentException) { /* Already exited. */ }
        catch (Exception ex) { Log.Write($"Update cleanup skipped: {ex.Message}"); return; }
        UpdateArchive.TryDelete(helper);
    }

    internal static void Install(string helper, string target, Func<bool> launch)
    {
        string replacement = helper + ".tmp";
        string backup = target + ".bak";
        File.Copy(helper, replacement);
        try
        {
            Replace(replacement, target, backup);
            try
            {
                if (!launch()) throw new InvalidOperationException("The updated application stopped unexpectedly.");
            }
            catch
            {
                Replace(backup, target, null);
                Log.Write("Restored the previous AudioHQ executable");
                throw;
            }
        }
        finally { UpdateArchive.TryDelete(replacement); }
    }

    /// <summary>Windows or an antivirus can hold an exe for a moment after its process has ended.</summary>
    private static void Replace(string source, string target, string? backup)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Replace(source, target, backup);
                return;
            }
            catch (Exception ex) when (attempt < 20 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(250);
            }
        }
    }
}
