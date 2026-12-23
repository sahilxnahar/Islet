// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Core;

/// <summary>Reads and sets Windows' own Do Not Disturb. A seam, so the checks never touch the real one.</summary>
internal interface IQuietSwitch
{
    /// <summary>The profile in force, or null if Windows would not say.</summary>
    string? Read();

    bool Write(string profile);
}

/// <summary>
/// Windows' Do Not Disturb, borrowed for as long as something in Islet needs quiet.
///
/// Not the <c>ToastEnabled</c> registry value, which is what game mode used to write.
/// Measured on build 26300 by sending a real notification: with that value at 0 the
/// banner appeared exactly as before. With this profile set it did not appear, and
/// the notification was waiting in the notification centre afterwards — so nothing
/// anybody was sent goes missing.
///
/// Three rules, all of them about not leaving somebody's machine silenced:
///
///   It is counted. Game mode and a focus block can overlap, and the first to finish
///   must not switch notifications back on for the other.
///
///   It only undoes what it did. If Do Not Disturb was already on, or somebody
///   changes it by hand halfway through, that is their choice and it stays.
///
///   It writes a note to disk before changing anything. If Islet is killed, the note
///   is still there at the next start and <see cref="RecoverIfInterrupted"/> acts on it.
/// </summary>
public sealed class DoNotDisturb
{
    internal const string Off = "Microsoft.QuietHoursProfile.Unrestricted";

    /// <summary>
    /// What Windows' own Do Not Disturb button selects. Whatever the person marked as
    /// a priority still gets through; "alarms only" would overrule them.
    /// </summary>
    internal const string Quiet = "Microsoft.QuietHoursProfile.PriorityOnly";

    public static DoNotDisturb Shared { get; } = new(
        new WindowsQuietSwitch(), Path.Combine(Log.Directory, "do-not-disturb-restore.txt"));

    private readonly Lock _gate = new();
    private readonly HashSet<string> _holders = new(StringComparer.Ordinal);
    private readonly IQuietSwitch _windows;
    private readonly string _note;

    /// <summary>Whether Islet is the one that switched it on.</summary>
    private bool _ours;

    internal DoNotDisturb(IQuietSwitch windows, string note)
    {
        _windows = windows;
        _note = note;
    }

    /// <summary>Whether this copy of Windows lets Islet do this at all.</summary>
    public bool IsAvailable => _windows.Read() is not null;

    /// <summary>
    /// Asks for quiet on behalf of <paramref name="who"/>. True if it is quiet now,
    /// whether or not Islet had to do anything to make it so.
    /// </summary>
    public bool Begin(string who)
    {
        lock (_gate)
        {
            if (_holders.Count > 0)
            {
                _holders.Add(who);
                return true;
            }

            // A note from an earlier run that could not be acted on at startup. Settle
            // it first, or our own leftover would be mistaken for the user's choice.
            Recover();

            if (_windows.Read() is not { } current)
            {
                Log.Write($"Do Not Disturb is not available here; {who} carries on without it");
                return false;
            }

            if (current != Off)
            {
                _holders.Add(who);
                Log.Write($"Do Not Disturb was already on; {who} leaves it alone");
                return true;
            }

            // The note goes first. Changing the setting without a record of having done
            // it is how a machine ends up silenced with no clue which app did it.
            if (!TryWriteNote()) return false;

            if (!_windows.Write(Quiet))
            {
                ClearNote();
                return false;
            }

            _ours = true;
            _holders.Add(who);
            Log.Write($"Do Not Disturb on, for {who}");
            return true;
        }
    }

    /// <summary>Gives up <paramref name="who"/>'s claim, and puts Windows back once nobody has one.</summary>
    public void End(string who)
    {
        lock (_gate)
        {
            if (!_holders.Remove(who) || _holders.Count > 0 || !_ours) return;

            _ours = false;
            Restore($"{who} finished");
        }
    }

    /// <summary>Called once at startup, for a run that ended without <see cref="End"/>.</summary>
    public void RecoverIfInterrupted()
    {
        lock (_gate) Recover();
    }

    private void Recover()
    {
        if (!_ours && File.Exists(_note)) Restore("Islet did not shut down cleanly last time");
    }

    private void Restore(string why)
    {
        switch (_windows.Read())
        {
            case null:
                // Keep the note: the next start, or the next Begin, tries again.
                Log.Write("Do Not Disturb could not be read, so it has not been put back yet");
                return;

            case Quiet when !_windows.Write(Off):
                return;

            case Quiet:
                Log.Write($"Do Not Disturb off again; {why}");
                break;

            default:
                Log.Write("Do Not Disturb was changed by hand meanwhile; left as it is");
                break;
        }

        ClearNote();
    }

    private bool TryWriteNote()
    {
        try
        {
            AtomicFile.WriteAllText(_note,
                "Islet switched Do Not Disturb on and has not switched it off yet.\n" +
                "The next time Islet starts it will put it back and delete this file.\n");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Do Not Disturb left alone: could not record it first ({ex.Message})");
            return false;
        }
    }

    private void ClearNote()
    {
        try { File.Delete(_note); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Could not clear the Do Not Disturb note: {ex.Message}");
        }
    }
}

/// <summary>
/// The shell's quiet hours object. Undocumented, and the only switch found that works:
/// the documented Focus Sessions API needs a permission Microsoft grants app by app.
/// Everything is caught, because an undocumented interface is one a Windows update
/// may take away, and a focus timer has to survive that.
/// </summary>
internal sealed class WindowsQuietSwitch : IQuietSwitch
{
    public string? Read()
    {
        string? profile = null;
        return Use(q => profile = q.GetUserSelectedProfile()) && !string.IsNullOrEmpty(profile)
            ? profile
            : null;
    }

    public bool Write(string profile) => Use(q => q.SetUserSelectedProfile(profile));

    private static bool Use(Action<IQuietHoursSettings> action)
    {
        object? instance = null;
        try
        {
            instance = new QuietHoursSettings();
            action((IQuietHoursSettings)instance);
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or
                                       UnauthorizedAccessException or NotImplementedException)
        {
            Log.Write($"Do Not Disturb: Windows refused ({ex.GetType().Name} 0x{ex.HResult:X8})");
            return false;
        }
        finally
        {
            if (instance is not null) _ = Marshal.ReleaseComObject(instance);
        }
    }

    [ComImport, Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IQuietHoursSettings
    {
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetUserSelectedProfile();

        void SetUserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] string profileId);
    }

    [ComImport, Guid("f53321fa-34f8-4b7f-b9a3-361877cb94cf")]
    private class QuietHoursSettings;
}
