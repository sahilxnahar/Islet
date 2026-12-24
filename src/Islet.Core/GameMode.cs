// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.Core;

/// <summary>What to put back if game mode is interrupted.</summary>
/// <param name="ToastsEnabled">
/// Only ever read, never written. Versions up to 0.2.0 silenced notifications by
/// clearing a registry value, and a file one of them left behind still has to be
/// honoured. See <see cref="DoNotDisturb"/> for what is used now, and why.
/// </param>
public sealed record RestorePoint(string? PowerScheme, bool? ToastsEnabled = null);

[JsonSerializable(typeof(RestorePoint))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class GameModeJson : JsonSerializerContext;

/// <summary>
/// Puts the machine into a state suited to a game, and — the part that matters —
/// puts it back afterwards.
///
/// Everything here is reversible and nothing needs administrator. What it will not
/// do is "free up RAM": calling EmptyWorkingSet on every process forces pages out
/// that fault straight back in, which makes a machine slower while showing a
/// satisfying drop in a graph. Several popular "game boosters" do exactly that.
/// </summary>
public static partial class GameMode
{
    private static Guid? _previousPowerScheme;
    private static readonly List<string> ClosedApps = [];

    /// <summary>The name this holds Do Not Disturb under.</summary>
    private const string QuietFor = "game mode";

    /// <summary>
    /// Where the pre-game-mode state is parked while game mode is on.
    ///
    /// Keeping it only in memory was not good enough: if Islet is killed, crashes or
    /// the machine loses power while game mode is on, Leave() never runs and the
    /// user is left on a power plan they did not choose with their notifications
    /// silenced, and no clue which app did it. On disk, the next start can put it
    /// right. The file existing at startup *means* the last session ended badly.
    /// </summary>
    private static string RestoreFile => Path.Combine(Log.Directory, "game-mode-restore.json");

    public static bool IsActive { get; private set; }

    /// <summary>What the last Enter() actually managed to do, for the UI to show.</summary>
    public static IReadOnlyList<string> LastActions { get; private set; } = [];

    /// <summary>
    /// High performance. Not "Ultimate Performance", which is hidden on most consumer
    /// installs and has to be created with powercfg before it can be selected.
    /// </summary>
    private static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    public static IReadOnlyList<string> Enter(GameModeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var done = new List<string>();
        if (IsActive) return LastActions;

        if (options.HighPerformancePower && TrySetPowerScheme(HighPerformance))
            done.Add("Power plan set to High performance");

        if (options.SilenceNotifications && DoNotDisturb.Shared.Begin(QuietFor))
            done.Add("Do Not Disturb on");

        ClosedApps.Clear();
        foreach (var name in options.AppsToClose)
        {
            var closed = TryCloseApp(name);
            if (closed > 0)
            {
                ClosedApps.Add(name);
                done.Add($"Closed {name}");
            }
        }

        IsActive = done.Count > 0;
        LastActions = done;

        if (IsActive)
        {
            SaveRestorePoint();
        }
        else
        {
            // Windows refused the plan and there was nothing else to do. The note written
            // on the way would undo, at some later start, a plan chosen since.
            _previousPowerScheme = null;
            ClearRestorePoint();
        }

        Log.Write(IsActive
            ? $"Game mode on: {string.Join("; ", done)}"
            : "Game mode: nothing to do with the current options");

        return done;
    }

    public static void Leave()
    {
        if (!IsActive) return;

        if (_previousPowerScheme is { } scheme)
        {
            TrySetPowerScheme(scheme);
            _previousPowerScheme = null;
        }

        DoNotDisturb.Shared.End(QuietFor);

        // Apps are deliberately not reopened. Launching something a person closed,
        // possibly mid-document, is not a favour.
        IsActive = false;
        LastActions = [];
        ClearRestorePoint();
        Log.Write("Game mode off, settings restored");
    }

    /// <summary>
    /// Called once at startup. If the last session ended without Leave() running,
    /// this undoes what it left behind.
    /// </summary>
    public static void RecoverIfInterrupted()
    {
        try
        {
            if (!File.Exists(RestoreFile)) return;

            var saved = JsonSerializer.Deserialize(
                File.ReadAllText(RestoreFile), GameModeJson.Default.RestorePoint);

            if (saved is not null)
            {
                if (Guid.TryParse(saved.PowerScheme, out var scheme))
                {
                    var g = scheme;
                    _ = PowerSetActiveScheme(IntPtr.Zero, ref g);
                }

                if (saved.ToastsEnabled is { } toasts) RestoreToasts(toasts);

                Log.Write("Game mode did not shut down cleanly last time; restored");
            }

            ClearRestorePoint();
        }
        catch (Exception ex)
        {
            Log.Write($"Game mode recovery failed: {ex.Message}");
        }
    }

    private static void SaveRestorePoint()
    {
        try
        {
            var point = new RestorePoint(PowerScheme: _previousPowerScheme?.ToString());

            // Atomic, because this file exists only to be read after a crash: a
            // truncated one would strand the machine on a changed power plan with
            // no record of what changed it.
            AtomicFile.WriteAllText(RestoreFile,
                JsonSerializer.Serialize(point, GameModeJson.Default.RestorePoint));
        }
        catch (Exception ex)
        {
            Log.Write($"Could not record the game mode restore point: {ex.Message}");
        }
    }

    private static void ClearRestorePoint()
    {
        try
        {
            if (File.Exists(RestoreFile)) File.Delete(RestoreFile);
        }
        catch (IOException) { /* it will be overwritten next time */ }
        catch (UnauthorizedAccessException) { }
    }

    private static bool TrySetPowerScheme(Guid scheme)
    {
        try
        {
            if (_previousPowerScheme is null &&
                PowerGetActiveScheme(IntPtr.Zero, out var active) == 0 &&
                active != IntPtr.Zero)
            {
                _previousPowerScheme = Marshal.PtrToStructure<Guid>(active);
                _ = LocalFree(active);

                // Before the change, not after it: Islet killed in between would leave the
                // computer on a plan nobody chose and no record of the one it had.
                SaveRestorePoint();
            }

            var result = PowerSetActiveScheme(IntPtr.Zero, ref scheme);
            if (result != 0) Log.Write($"Power plan change refused, code {result}");
            return result == 0;
        }
        catch (Exception ex)
        {
            Log.Write($"Power plan change failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>For a restore point written by 0.2.0 or earlier. Nothing turns this off any more.</summary>
    private static void RestoreToasts(bool enabled)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\PushNotifications");
            key?.SetValue("ToastEnabled", enabled ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
        }
        catch (Exception ex)
        {
            Log.Write($"Notification toggle failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Asks an app to close the way clicking its X does, so it can prompt about
    /// unsaved work. Never Kill(): losing someone's document to a "boost" is
    /// unforgivable, and a game is not worth it.
    /// </summary>
    private static int TryCloseApp(string processName)
    {
        var closed = 0;
        try
        {
            foreach (var process in Process.GetProcessesByName(processName))
            {
                using (process)
                {
                    if (process.MainWindowHandle == IntPtr.Zero) continue;
                    if (process.CloseMainWindow()) closed++;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Could not close {processName}: {ex.Message}");
        }

        return closed;
    }

    /// <summary>Running apps with a window, for the settings list to offer.</summary>
    public static IReadOnlyList<string> RunningApps()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle == IntPtr.Zero) continue;
                    if (string.IsNullOrWhiteSpace(process.MainWindowTitle)) continue;
                    if (process.ProcessName.Equals("Islet", StringComparison.OrdinalIgnoreCase)) continue;
                    names.Add(process.ProcessName);
                }
                catch (InvalidOperationException) { /* exited between the list and the read */ }
                catch (System.ComponentModel.Win32Exception) { /* not ours to look at */ }
            }
        }

        return [.. names];
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LocalFree(IntPtr mem);
}

/// <summary>What game mode should do. Nothing is assumed; it all comes from settings.</summary>
public sealed class GameModeOptions
{
    public bool HighPerformancePower { get; set; } = true;

    public bool SilenceNotifications { get; set; } = true;

    /// <summary>
    /// Process names to close, chosen by the user. Empty by default — an app that
    /// closes your work without being asked is a bug, however it is labelled.
    /// </summary>
    public IReadOnlyList<string> AppsToClose { get; set; } = [];
}
