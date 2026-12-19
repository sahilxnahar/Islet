// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Upkeep;

/// <summary>
/// Service helpers an uninstaller left registered.
///
/// These are found and shown and never removed. Every service is machine-wide,
/// every removal of one needs administrator rights, and Islet's promise is that it
/// never asks for them — so the row says what was found, what it points at, and
/// the exact command to remove it, and the person runs that themselves in a
/// console they opened.
///
/// Reading is enough: <c>HKLM\SYSTEM\CurrentControlSet\Services</c> is readable by
/// any account, and the <c>ImagePath</c> in it is the executable the service runs.
/// A service whose executable sat inside the folder the program was installed in
/// is a leftover of that program; nothing else here is matched by name, because a
/// service name is not a thing to guess at.
/// </summary>
internal static class ServiceLeftovers
{
    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services";

    internal static List<Leftover> Find(InstalledApp app, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(app);

        var found = new List<Leftover>();

        // Path evidence only. Without a recorded install folder there is nothing
        // here that would be better than a guess, so nothing is offered.
        if (app.InstallLocation is not { Length: > 0 } location) return found;

        var install = Allowlist.Resolve(location);
        if (install is null) return found;

        RegistryKey? services = null;
        try
        {
            services = Registry.LocalMachine.OpenSubKey(ServicesKey);
        }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.IO.IOException) { }

        if (services is null) return found;

        try
        {
            foreach (var name in services.GetSubKeyNames())
            {
                cancel.ThrowIfCancellationRequested();

                using var service = OpenOrNull(services, name);
                if (service is null) continue;

                var image = service.GetValue("ImagePath") as string;
                if (string.IsNullOrWhiteSpace(image)) continue;

                // A service image path often begins with \??\ or a bare path with
                // no quotes. ExecutableOf handles the quoting; the prefix is cut
                // here because it is not part of the path on disk.
                var cleaned = image.StartsWith(@"\??\", StringComparison.Ordinal) ? image[4..] : image;

                if (!RegistryLeftovers.CommandPointsInto(cleaned, install)) continue;

                var display = service.GetValue("DisplayName") as string;

                found.Add(new Leftover
                {
                    Kind = LeftoverKind.Service,
                    Target = name,
                    Evidence = LeftoverEvidence.RecordedPath,
                    Why = $"A Windows service, \u201c{display ?? name}\u201d, that runs {cleaned} \u2014 inside the folder the program was installed in.",
                    Contents = "one service",
                    NeedsElevation = true,
                    ManualCommand = $"sc.exe delete \"{name}\"",
                });
            }
        }
        catch (System.Security.SecurityException ex) { Log.Write($"upkeep: could not read the services list: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { Log.Write($"upkeep: could not read the services list: {ex.Message}"); }
        finally
        {
            services.Dispose();
        }

        return found;
    }

    private static RegistryKey? OpenOrNull(RegistryKey parent, string name)
    {
        try { return parent.OpenSubKey(name); }
        catch (System.Security.SecurityException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (System.IO.IOException) { return null; }
    }
}
