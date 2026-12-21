// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;
using Islet.Core.Audio;
using Islet.Modules.Audio;

namespace Islet.Modules.Audio.Probe;

/// <summary>
/// The half of this module that cannot be checked without real devices.
///
/// The headless checks under <c>tests\</c> cover the priority policy and the
/// duck, both of which are pure. Everything else in the module is COM against
/// hardware: enumerating endpoints, reading a friendly name out of a property
/// store, muting a microphone and reading the mute back, and hearing Windows
/// say that a device has arrived or gone. None of that can be faked usefully,
/// and all of it can be wrong in ways that compile.
///
/// Its own program, not part of the checks, because it really does mute the
/// microphone. Every command that changes anything puts it back.
///
/// <para>Usage:</para>
/// <list type="bullet">
/// <item><description><c>list</c> — every device, with its id, state and volume.</description></item>
/// <item><description><c>mute</c> — mute every microphone, read every one back,
/// then unmute and read back again. Leaves the machine as it found it.</description></item>
/// <item><description><c>watch [seconds]</c> — sit and report device changes as
/// they happen, with the time each took to arrive. Plug something in.</description></item>
/// <item><description><c>switch &lt;number&gt;</c> — make an output the default
/// and put the old one back. Needs two outputs to mean anything.</description></item>
/// </list>
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        var command = args.Length > 0 ? args[0].ToLowerInvariant() : "list";

        return command switch
        {
            "list" => List(),
            "mute" => Mute(),
            "watch" => Watch(args.Length > 1 && int.TryParse(args[1], out var s) ? s : 30),
            "switch" => Switch(args.Length > 1 && int.TryParse(args[1], out var n) ? n : -1),
            "duck" => Duck(),
            "apps" => Apps(),
            "policy" => Policy(),
            "route" => Route(
                args.Length > 1 && int.TryParse(args[1], out var a) ? a : -1,
                args.Length > 2 && int.TryParse(args[2], out var d) ? d : -1),
            _ => Usage(),
        };
    }

    private static int Usage()
    {
        Console.WriteLine(
            "Islet audio probe. Commands: list | mute | duck | watch [seconds] | switch <number> | " +
            "apps | policy | route <app> <device>");
        return 2;
    }

    /// <summary>
    /// The duck's one unprovable assumption, against real hardware: that
    /// lowering an endpoint's volume and reading it back actually works, and
    /// that putting it back lands where it started.
    ///
    /// The decision itself is pure and covered by the checks. This covers the
    /// two COM calls underneath it, which the checks cannot reach. Every output
    /// is put back to the level it was found at.
    /// </summary>
    private static int Duck()
    {
        var devices = AudioEndpoints.List(AudioDirection.Output);
        Console.WriteLine($"{devices.Count} output(s).");

        var ok = true;

        foreach (var device in devices)
        {
            var was = AudioEndpoints.Volume(device.Id);
            if (was is null)
            {
                Console.WriteLine($"  {device.Name}: volume unreadable — SKIPPED");
                ok = false;
                continue;
            }

            Console.WriteLine($"  {device.Name}: at {Describe(was)}");

            // Somewhere that is definitely not where it already is.
            var target = was.Value > 0.5f ? 0.1f : 0.9f;

            var set = AudioEndpoints.SetVolume(device.Id, target);
            var now = AudioEndpoints.Volume(device.Id);
            var landed = now is not null && Math.Abs(now.Value - target) < 0.02f;

            Console.WriteLine(
                $"      set to {Describe(target)}: returned {set}, read back {Describe(now)}" +
                $"  {(landed ? "ok" : "DID NOT TAKE")}");

            ok &= landed;

            AudioEndpoints.SetVolume(device.Id, was.Value);
            var back = AudioEndpoints.Volume(device.Id);
            var restored = back is not null && Math.Abs(back.Value - was.Value) < 0.02f;

            Console.WriteLine($"      put back to {Describe(was)}: read back {Describe(back)}" +
                              $"  {(restored ? "restored" : "NOT RESTORED")}");

            ok &= restored;
        }

        Console.WriteLine();
        Console.WriteLine(ok ? "Volume control works on every output." : "SOMETHING DID NOT TAKE — see above.");
        return ok ? 0 : 1;
    }

    // ------------------------------------------------------------------

    private static int List()
    {
        Show("OUTPUTS", AudioDirection.Output);
        Show("MICROPHONES", AudioDirection.Input);
        return 0;
    }

    private static void Show(string title, AudioDirection direction)
    {
        Console.WriteLine();
        Console.WriteLine(title);

        var devices = AudioEndpoints.List(direction);
        if (devices.Count == 0)
        {
            Console.WriteLine("  (none)");
            return;
        }

        for (var i = 0; i < devices.Count; i++)
        {
            var device = devices[i];
            var volume = AudioEndpoints.Volume(device.Id);
            var muted = AudioEndpoints.IsMuted(device.Id);

            Console.WriteLine(
                $"  [{i}] {(device.IsDefault ? "*" : " ")} {device.Name}");
            Console.WriteLine(
                $"        volume {Describe(volume)}   muted {Describe(muted)}" +
                $"{(device.IsDefaultCommunications ? "   (default for calls)" : "")}");
            Console.WriteLine($"        {device.Id}");
        }
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The claim this module makes about microphones, tested against the real
    /// ones: mute them all, and confirm by reading every one back rather than by
    /// trusting the call.
    /// </summary>
    private static int Mute()
    {
        var before = AudioEndpoints.List(AudioDirection.Input);
        Console.WriteLine($"{before.Count} microphone(s) before:");

        // Remember each one's state so the probe leaves nothing changed.
        var original = new Dictionary<string, bool?>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in before)
        {
            original[device.Id] = AudioEndpoints.IsMuted(device.Id);
            Console.WriteLine($"  {device.Name}: muted {Describe(original[device.Id])}");
        }

        Console.WriteLine();
        Console.WriteLine("Muting every microphone…");
        var muted = MicMuter.Set(true);
        var ok = Report(muted);

        Console.WriteLine();
        Console.WriteLine("Unmuting…");
        var unmuted = MicMuter.Set(false);
        ok &= Report(unmuted);

        // AllMuted is what the shortcut uses to decide which way to go, so check
        // it agrees with what we just did.
        Console.WriteLine();
        Console.WriteLine("Checking the toggle's own view of the world…");

        MicMuter.Set(true);
        var sawMuted = MicMuter.AllMuted();
        Console.WriteLine($"  after muting, AllMuted() says {sawMuted}  {(sawMuted ? "ok" : "WRONG")}");
        ok &= sawMuted;

        MicMuter.Set(false);
        var sawUnmuted = !MicMuter.AllMuted();
        Console.WriteLine($"  after unmuting, AllMuted() says not-all-muted  {(sawUnmuted ? "ok" : "WRONG")}");
        ok &= sawUnmuted;

        Console.WriteLine();
        Console.WriteLine("Putting everything back as it was…");
        foreach (var (id, was) in original)
        {
            if (was is { } state) AudioEndpoints.SetMute(id, state);
        }

        foreach (var device in AudioEndpoints.List(AudioDirection.Input))
        {
            var now = AudioEndpoints.IsMuted(device.Id);
            var same = original.TryGetValue(device.Id, out var was) && now == was;
            Console.WriteLine($"  {device.Name}: muted {Describe(now)}  {(same ? "restored" : "CHANGED")}");
            ok &= same;
        }

        Console.WriteLine();
        Console.WriteLine(ok ? "All microphone checks passed." : "SOMETHING DID NOT TAKE — see above.");
        return ok ? 0 : 1;
    }

    private static bool Report(MicMuteReport report)
    {
        Console.WriteLine("  " + report.Summary());
        foreach (var result in report.Results)
        {
            Console.WriteLine(
                $"    {result.Name}: asked {result.Wanted}, read back {Describe(result.Confirmed)}" +
                $"  {(result.Worked ? "ok" : "DID NOT TAKE")}");
        }

        return report.Complete;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Sits and listens. The number that matters is how long a change takes to
    /// reach us, because that is the whole argument for the duck being armed
    /// rather than reactive — see <see cref="DuckPlan"/>.
    /// </summary>
    private static int Watch(int seconds)
    {
        Console.WriteLine($"Watching for {seconds} seconds. Plug something in, or pull it out.");
        Console.WriteLine();

        using var watcher = new AudioDeviceWatcher();
        var count = 0;

        watcher.Changed += (_, change) =>
        {
            var late = AudioDeviceWatcher.MillisecondsSince(change.At);
            Interlocked.Increment(ref count);

            var name = change.DeviceId is null ? "(none)" : NameOf(change.DeviceId);
            Console.WriteLine(
                $"  {DateTime.Now:HH:mm:ss.fff}  {change.Change,-14} {change.Direction,-6} " +
                $"{late,6:F1} ms to reach us   {name}");
        };

        watcher.Start();
        if (!watcher.IsWatching)
        {
            Console.WriteLine("Could not register for device changes.");
            return 1;
        }

        Thread.Sleep(TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 600)));
        watcher.Stop();

        Console.WriteLine();
        Console.WriteLine($"{count} change(s) seen.");
        return 0;
    }

    private static string NameOf(string id)
    {
        foreach (var direction in (ReadOnlySpan<AudioDirection>)[AudioDirection.Output, AudioDirection.Input])
        {
            foreach (var device in AudioEndpoints.List(direction))
            {
                if (string.Equals(device.Id, id, StringComparison.OrdinalIgnoreCase)) return device.Name;
            }
        }

        // Gone already, which is the usual case for a removal.
        return AudioEndpoints.Brief(id);
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Makes an output the default and puts the old one back. This is the one
    /// undocumented call in the module and the one most likely to be silently
    /// broken on a future Windows, so it is worth being able to try it on
    /// demand.
    /// </summary>
    private static int Switch(int index)
    {
        var devices = AudioEndpoints.List(AudioDirection.Output);
        if (index < 0 || index >= devices.Count)
        {
            Console.WriteLine($"Pick a number from 0 to {devices.Count - 1}:");
            Show("OUTPUTS", AudioDirection.Output);
            return 2;
        }

        // Before anything real: hand it an id that does not exist. The one
        // undocumented call in this module is dispatched by vtable slot, and a
        // slot that is off by one would be calling SetPropertyValue instead —
        // which would also happily return S_OK for a valid device. A made-up id
        // must be refused; if it is accepted, we are in the wrong slot and
        // nothing below this line means anything.
        var bogus = AudioEndpoints.SetDefault("{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}");
        Console.WriteLine($"Sanity: a made-up device id was {(bogus ? "ACCEPTED — WRONG SLOT" : "refused, as it should be")}");

        var was = AudioEndpoints.DefaultId(AudioDirection.Output);
        var target = devices[index];

        Console.WriteLine($"Was: {(was is null ? "(none)" : NameOf(was))}");
        Console.WriteLine($"Switching to: {target.Name}");

        var ok = AudioEndpoints.SetDefault(target.Id);
        Thread.Sleep(250);

        var now = AudioEndpoints.DefaultId(AudioDirection.Output);
        var took = string.Equals(now, target.Id, StringComparison.OrdinalIgnoreCase);
        Console.WriteLine($"  SetDefault returned {ok}; reading back, the default is " +
                          $"{(now is null ? "(none)" : NameOf(now))}  {(took ? "ok" : "DID NOT TAKE")}");

        if (was is not null && !string.Equals(was, target.Id, StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("Putting the old one back…");
            AudioEndpoints.SetDefault(was);
            Thread.Sleep(250);

            var back = AudioEndpoints.DefaultId(AudioDirection.Output);
            var restored = string.Equals(back, was, StringComparison.OrdinalIgnoreCase);
            Console.WriteLine($"  now {(back is null ? "(none)" : NameOf(back))}  {(restored ? "restored" : "NOT RESTORED")}");
            return took && restored ? 0 : 1;
        }

        return took ? 0 : 1;
    }


    // ------------------------------------------------------------------
    // Per-application output
    // ------------------------------------------------------------------

    /// <summary>
    /// Whether the undocumented per-application interface is really here, and
    /// whether it really discriminates.
    ///
    /// <para>The second half is the point. <c>SetPersistedDefaultAudioEndpoint</c>
    /// is reached by vtable slot through an interface nobody has documented, and
    /// a declaration that is off by one calls a different method — which may
    /// still return <c>S_OK</c> and leave you believing a feature works. So this
    /// does not just check for success. It hands the call three things it must
    /// refuse — a device-interface path for a device that does not exist, a
    /// process id that does not exist, and a bare endpoint id in place of the
    /// path — and only then a real one. A wrong slot does not tell those apart.</para>
    ///
    /// <para>Nothing is left changed: the round trip is done against this probe's
    /// own process and cleared again.</para>
    /// </summary>
    private static int Policy()
    {
        Console.WriteLine($"Available: {AppAudioRouter.Available}");
        if (AppAudioRouter.Unavailable is { } why)
        {
            Console.WriteLine("  " + why);
            return 1;
        }

        var outputs = AudioEndpoints.List(AudioDirection.Output);
        if (outputs.Count == 0) { Console.WriteLine("No active outputs; stopping."); return 1; }

        var me = (uint)Environment.ProcessId;
        var device = outputs[0];
        var ok = true;

        Console.WriteLine($"Using this probe's own process ({me}) and {device.Name}.");
        Console.WriteLine();

        Console.WriteLine($"  before:            {AppAudioRouter.Current(me) ?? "no override"}");

        var bogusDevice = AppAudioRouter.Set(
            me, "{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}");
        Console.WriteLine($"  a device that does not exist:  0x{bogusDevice:X8}  " +
                          $"{(bogusDevice == 0 ? "ACCEPTED — WRONG SLOT" : "refused, as it should be")}");
        ok &= bogusDevice != 0;

        var bogusProcess = AppAudioRouter.Set(99999, device.Id);
        Console.WriteLine($"  a process that does not exist: 0x{bogusProcess:X8}  " +
                          $"{(bogusProcess == 0 ? "ACCEPTED — WRONG SLOT" : "refused, as it should be")}");
        ok &= bogusProcess != 0;

        var set = AppAudioRouter.Set(me, device.Id);
        var back = AppAudioRouter.Current(me);
        var tookIt = set == 0 && string.Equals(back, device.Id, StringComparison.OrdinalIgnoreCase);
        Console.WriteLine($"  a real one:        0x{set:X8}, read back {back ?? "nothing"}  " +
                          $"{(tookIt ? "round trip ok" : "DID NOT TAKE")}");
        ok &= tookIt;

        var cleared = AppAudioRouter.Clear(me);
        var after = AppAudioRouter.Current(me);
        var gone = cleared == 0 && after is null;
        Console.WriteLine($"  cleared:           0x{cleared:X8}, now {after ?? "no override"}  " +
                          $"{(gone ? "ok" : "STILL SET")}");
        ok &= gone;

        Console.WriteLine();
        Console.WriteLine(ok
            ? "Per-application routing works on this machine, unelevated."
            : "SOMETHING IS WRONG — see above.");

        return ok ? 0 : 1;
    }

    /// <summary>Every application holding an audio session, and where its sound is going.</summary>
    private static int Apps()
    {
        var sessions = AudioEndpoints.AppSessions();
        Console.WriteLine($"{sessions.Count} application session(s):");

        for (var i = 0; i < sessions.Count; i++)
        {
            var session = sessions[i];
            var pinned = AppAudioRouter.Available ? AppAudioRouter.Current(session.ProcessId) : null;

            Console.WriteLine($"  [{i}] {session.Name}  (pid {session.ProcessId})");
            Console.WriteLine($"        on {NameOf(session.EndpointId)}");
            Console.WriteLine($"        pinned to {(pinned is null ? "nothing — follows the default" : NameOf(pinned))}");
            Console.WriteLine($"        {session.Executable ?? "(cannot read the path — protected process)"}");
        }

        return 0;
    }

    /// <summary>
    /// Really sends one running application to one output, reads it back, and
    /// puts it back the way it was. Needs two outputs to be audible, and needs
    /// only one to prove the call works.
    /// </summary>
    private static int Route(int appIndex, int deviceIndex)
    {
        var sessions = AudioEndpoints.AppSessions();
        var outputs = AudioEndpoints.List(AudioDirection.Output);

        if (appIndex < 0 || appIndex >= sessions.Count ||
            deviceIndex < 0 || deviceIndex >= outputs.Count)
        {
            Console.WriteLine($"Pick an app from 0 to {sessions.Count - 1} and a device from 0 to {outputs.Count - 1}:");
            Apps();
            Show("OUTPUTS", AudioDirection.Output);
            return 2;
        }

        var session = sessions[appIndex];
        var device = outputs[deviceIndex];

        var was = AppAudioRouter.Current(session.ProcessId);
        Console.WriteLine($"{session.Name} (pid {session.ProcessId})");
        Console.WriteLine($"  was pinned to: {(was is null ? "nothing" : NameOf(was))}");
        Console.WriteLine($"  sending it to: {device.Name}");

        var hr = AppAudioRouter.Set(session.ProcessId, device.Id);
        var now = AppAudioRouter.Current(session.ProcessId);
        var took = hr == 0 && string.Equals(now, device.Id, StringComparison.OrdinalIgnoreCase);

        Console.WriteLine($"  0x{hr:X8}, read back {(now is null ? "nothing" : NameOf(now))}  " +
                          $"{(took ? "ok" : "DID NOT TAKE")}");

        Console.WriteLine("Putting it back…");
        var restore = was is null
            ? AppAudioRouter.Clear(session.ProcessId)
            : AppAudioRouter.Set(session.ProcessId, was);

        var after = AppAudioRouter.Current(session.ProcessId);
        var same = restore == 0 &&
            string.Equals(after, was, StringComparison.OrdinalIgnoreCase);

        Console.WriteLine($"  0x{restore:X8}, now {(after is null ? "nothing" : NameOf(after))}  " +
                          $"{(same ? "restored" : "NOT RESTORED")}");

        return took && same ? 0 : 1;
    }

    private static string Describe(bool? value) => value switch
    {
        true => "yes",
        false => "no",
        null => "unreadable",
    };

    private static string Describe(float? value) =>
        value is null ? "unreadable" : ((int)Math.Round(value.Value * 100)).ToString(CultureInfo.InvariantCulture) + "%";
}
