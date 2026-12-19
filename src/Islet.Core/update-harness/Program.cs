// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Automation;

namespace Islet.Core.UpdateHarness;

/// <summary>
/// Runs a whole update, on a real copy of Islet, and says what happened.
///
/// <para>
/// There is no published release of Islet, so the download-verify-swap-restart path
/// has nothing to run against and nothing to prove it works. This builds the missing
/// release on this machine — <c>packaging\test-release.ps1</c> publishes 0.1.0 into a
/// folder and 0.2.0 into a zip beside a checksum — serves it over loopback, starts the
/// 0.1.0 copy pointed at that release, presses the buttons, and checks that what comes
/// back up is 0.2.0.
/// </para>
/// <para>
/// Two runs, because the interesting half is the one that fails. <c>--rollback</c>
/// does the same thing with a deliberately broken Islet.exe in the zip, and expects
/// the swap helper to notice that the new version never started, put the old folder
/// back under its own name and run it again.
/// </para>
/// <para>
/// <b>How it drives the window, and why.</b> Every action is a UI Automation Invoke on
/// an element found by name. Nothing here moves the mouse, sends a keystroke or clicks
/// a coordinate. Several sessions are working on this desktop at once and Windows
/// throws modal dialogs unprompted; a harness that typed into whatever happened to be
/// in front would eventually type into something that mattered. An Invoke goes to the
/// element it was given or fails, which is the behaviour to want.
/// </para>
/// <para>
/// The Islet it drives runs with its own %APPDATA%, so the real settings, replacement
/// list, clipboard history and log are not touched, and with every module switched
/// off, so nothing appears on screen but the window it is pressing buttons in.
/// </para>
/// </summary>
internal static class Program
{
    private static readonly List<string> Failures = [];
    private static int _checks;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        var rollback = args.Any(a => a.Equals("--rollback", StringComparison.OrdinalIgnoreCase));
        var installed = args.Any(a => a.Equals("--installer", StringComparison.OrdinalIgnoreCase));
        var root = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal))
                   ?? Path.Combine(Path.GetTempPath(), "islet-update-test");

        Say($"Islet update harness — {(installed ? "INSTALLED COPY" : rollback ? "ROLLBACK" : "PORTABLE COPY")}");
        Say($"  root     {root}");

        var appdata = Path.Combine(root, "appdata");
        var feed = Path.Combine(root, "feed");

        // The installed run has Setup put 0.1.0 somewhere of its own, so that the
        // registry entry Islet reads is a real one written by a real install.
        var install = installed ? Path.Combine(root, "installed") : Path.Combine(root, "install");

        if (installed && !Install(feed, install, "0.1.0")) return 2;

        if (!File.Exists(Path.Combine(install, "Islet.exe")) || !Directory.Exists(feed))
        {
            Say("");
            Say("Nothing to drive. Build the test release first:");
            Say(rollback
                ? @"  pwsh -File packaging\test-release.ps1 -Break"
                : @"  pwsh -File packaging\test-release.ps1");
            return 2;
        }

        // Anything left over from the last run would be read as this run's evidence.
        var helperLog = Path.Combine(appdata, "Islet", "update", "update.log");
        var isletLog = Path.Combine(appdata, "Islet", "log.txt");
        TryDelete(isletLog);
        TryDelete(helperLog);
        foreach (var stale in Directory.EnumerateDirectories(root, "Islet.*")) TryDeleteFolder(stale);
        TryDeleteFolder(Path.Combine(root, "install.failed"));

        using var server = new FeedServer(feed, 8099);
        server.Start();
        Say($"  feed     {server.BaseUrl}/latest.json");

        // Islet.dll rather than Islet.exe: the .exe is the apphost, a native launcher
        // whose version resource is not always restamped when the managed assembly's
        // is. The managed assembly is what Updater.Current reads, so it is what
        // "which version is installed" has to mean here too.
        var before = VersionOf(Path.Combine(install, "Islet.dll"));
        Say($"  running  Islet {before}");
        Say("");

        try
        {
            Drive(install, appdata, server.BaseUrl, rollback, installed);
        }
        catch (Exception ex)
        {
            Fail($"the harness itself fell over: {ex}");
        }
        finally
        {
            StopIslet(install);

            // An installed copy is left installed otherwise, with a registry entry
            // and a Start Menu folder, on a machine nobody asked to install Islet on.
            if (installed) Uninstall(install);
        }

        Say("");
        Say($"  helper log: {helperLog}");
        if (File.Exists(helperLog))
        {
            foreach (var line in ReadAll(helperLog).Split('\n')) Say("    " + line);
        }

        if (Failures.Count > 0 && File.Exists(isletLog))
        {
            Say("");
            Say($"  Islet's own log: {isletLog}");
            foreach (var line in ReadAll(isletLog).Split('\n').TakeLast(25)) Say("    " + line);
        }

        Say("");
        foreach (var failure in Failures) Say("  FAIL  " + failure);
        Say(Failures.Count == 0
            ? $"All {_checks} checks passed."
            : $"{_checks - Failures.Count} passed, {Failures.Count} FAILED.");

        return Failures.Count == 0 ? 0 : 1;
    }

    private static void Drive(string install, string appdata, string baseUrl, bool rollback, bool installed)
    {
        var exe = Path.Combine(install, "Islet.exe");
        var isletLog = Path.Combine(appdata, "Islet", "log.txt");

        var islet = Start(exe, appdata, baseUrl);
        Say($"  started  pid {islet.Id}");

        var window = WaitForWindow(islet, TimeSpan.FromSeconds(40));
        if (window is null) { Fail("Islet's window never appeared."); return; }

        // The update card lives on the page the nav calls "Settings".
        if (!Press(window, "Settings", TimeSpan.FromSeconds(10)))
        {
            Fail($"could not reach the Settings page. Window '{window.Current.Name}' offers: {ButtonNames(window)}");
            return;
        }

        if (!Press(window, "Check for updates now", TimeSpan.FromSeconds(10)))
        {
            Fail("the update card has no 'Check for updates now' button.");
            return;
        }

        // The release offers 0.2.0, so the button becomes the offer.
        var download = WaitForButton(window, n => n.StartsWith("Download and install", StringComparison.Ordinal),
            TimeSpan.FromSeconds(20));
        if (download is null)
        {
            Fail("the check did not turn into an offer to download. " + CardText(window));
            return;
        }

        Pass("the local release is found and offered");
        Say($"  offer    {download.Current.Name}");
        Invoke(download);

        // Whether the button keeps saying something while it works is not provable
        // here and is not claimed to be: 10 MB over loopback is finished before the
        // first poll. What that behaviour needs is a slow connection, and the figure
        // it prints is checked by the ProgressChecks section of run-update-checks.ps1.
        var sawProgress = false;
        var restart = WaitForButton(window,
            n => n.Equals("Restart to finish", StringComparison.Ordinal),
            TimeSpan.FromSeconds(120),
            seen =>
            {
                if (seen.Equals("Stop", StringComparison.Ordinal)) sawProgress = true;
            });

        Say(sawProgress
            ? "  note     the download was slow enough to watch; the button said 'Stop'"
            : "  note     the download finished before it could be watched (loopback)");

        if (restart is null)
        {
            Fail("the download never got as far as 'Restart to finish'. " + CardText(window));
            return;
        }

        Pass("the download is checked against its checksum and unpacked");

        var parent = Path.GetDirectoryName(install)!;

        if (installed)
        {
            // An installed copy gets the installer, not the zip, and Setup does its
            // own unpacking: there is nothing staged beside the folder.
            Check("an installed copy takes the installer",
                File.Exists(Path.Combine(appdata, "Islet", "update", "Islet-Setup-0.2.0.exe")));
            Check("an installed copy does not stage a folder",
                !Directory.EnumerateDirectories(parent, "Islet.update-*").Any());
        }
        else
        {
            // The staging folder has to be beside the install folder, or the swap
            // would be a copy across volumes with no working Islet on the machine.
            Check("the new version is staged beside the old one",
                Directory.EnumerateDirectories(parent, "Islet.update-*").Any());
        }

        Say("  pressing Restart to finish");
        Invoke(restart);

        if (!WaitForExit(islet, TimeSpan.FromSeconds(60))) { Fail("Islet did not close."); return; }
        Pass("Islet closed so it could be replaced");

        if (installed)
        {
            // Setup unpacks about 2000 files and then runs the [Run] entry that
            // /RELAUNCH gates. Nothing here is renamed, so the only signal is the
            // version in the folder changing.
            var upgraded = WaitFor(
                () => VersionOf(Path.Combine(install, "Islet.dll")) == "0.2.0",
                TimeSpan.FromMinutes(3));

            Check("Setup replaced the installed copy", upgraded,
                $"found {VersionOf(Path.Combine(install, "Islet.dll"))}");

            // /RELAUNCH is a switch Islet.iss reads itself, gating a [Run] entry.
            // Whether it actually fires is a fact about Inno Setup that only running
            // it can establish.
            Check("Setup restarted Islet (/RELAUNCH)",
                WaitFor(() => RunningFrom(install) is not null, TimeSpan.FromSeconds(90)));

            Check("the install stayed where it was",
                Directory.Exists(install) && File.Exists(Path.Combine(install, "Islet.exe")));

            Check("Islet still knows it is an installed copy",
                WaitFor(() => File.Exists(isletLog) &&
                              ReadAll(isletLog).Contains("Update path: Installer", StringComparison.Ordinal),
                    TimeSpan.FromSeconds(60)));
            return;
        }

        // Wait for the outcome, not for the absence of a folder that has not been
        // created yet. The first version of this watched for Islet.previous-* to
        // disappear, which is true for the three-quarters of a second before the
        // helper makes it — so it read the old version and reported a failure that had
        // not happened. Waiting for the thing that is actually wanted is both correct
        // and what the check is about.
        //
        // Three minutes: the helper allows 90 seconds for the new copy to report in,
        // and a cold start of a debug build on a busy machine is not quick.
        var expected = rollback ? "0.1.0" : "0.2.0";
        var failedFolder = install + ".failed";

        var settled = WaitFor(
            () => (VersionOf(Path.Combine(install, "Islet.dll")) == expected &&
                   !Directory.EnumerateDirectories(parent, "Islet.previous-*").Any() &&
                   !Directory.EnumerateDirectories(parent, "Islet.update-*").Any())
                  || (rollback && Directory.Exists(failedFolder)),
            TimeSpan.FromMinutes(3));

        // The helper's last act either way is to tidy up, so give it that moment.
        WaitFor(() => !Directory.EnumerateDirectories(parent, "Islet.previous-*").Any()
                      && !Directory.EnumerateDirectories(parent, "Islet.update-*").Any(),
            TimeSpan.FromSeconds(60));

        Check("the swap helper finished", settled);

        var after = VersionOf(Path.Combine(install, "Islet.dll"));
        Say($"  now      Islet {after} at {install}");

        if (rollback)
        {
            Check("the old version is back under its own name", after == "0.1.0", $"found {after}");
            Check("the version that would not start was kept", Directory.Exists(failedFolder));
            Check("Islet is running again",
                WaitFor(() => RunningFrom(install) is not null, TimeSpan.FromSeconds(40)));

            // The user is told, rather than left to notice that the version number
            // never changed. PendingUpdateVersion was written before the restart and
            // read by the copy that came back up.
            Check("Islet says the update did not finish",
                WaitFor(() => File.Exists(isletLog) &&
                              ReadAll(isletLog).Contains("did not complete", StringComparison.Ordinal),
                    TimeSpan.FromSeconds(30)));
        }
        else
        {
            Check("the new version is in place", after == "0.2.0", $"found {after}");
            Check("Islet is running the new version",
                WaitFor(() => RunningFrom(install) is not null, TimeSpan.FromSeconds(40)));
            Check("the old version has been cleaned up",
                !Directory.EnumerateDirectories(parent, "Islet.previous-*").Any());
            Check("nothing was left in staging",
                !Directory.EnumerateDirectories(parent, "Islet.update-*").Any());
            Check("nothing was marked as failed", !Directory.Exists(failedFolder));

            // The window it reopens is the confirmation the user gets.
            Check("the new version opened its window",
                WaitFor(() => Find(RunningFrom(install)) is not null, TimeSpan.FromSeconds(40)));
        }
    }

    // ------------------------------------------------------------------
    // The installed copy.
    //
    // This genuinely installs Islet on the machine running the harness, because
    // there is no other way to find out what Setup does to a running Islet: the
    // registry entry UpdateSite reads has to be one a real install wrote, and
    // CloseApplications and /RELAUNCH are facts about Inno Setup rather than about
    // this repository.
    //
    // It is per-user and needs no administrator, it goes into the test folder rather
    // than %LOCALAPPDATA%\Programs, and Uninstall below takes it away again in the
    // finally block. One thing it does NOT take care of: Islet.iss removes
    // {userstartup}\Islet.lnk unconditionally on uninstall, so if the person running
    // this has Islet set to start at login, their shortcut goes with it. Back it up
    // before running this. That hazard is recorded in packaging\README.md and is a
    // property of the installer, not of the harness.

    private static bool Install(string feed, string into, string version)
    {
        var setup = Path.Combine(feed, $"Islet-Setup-{version}.exe");
        if (!File.Exists(setup))
        {
            Say("");
            Say("No installer to install. Build one first:");
            Say(@"  pwsh -File packaging\test-release.ps1 -Installer");
            return false;
        }

        Say($"  install  {setup} -> {into}");

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = setup,
            Arguments = $"/SILENT /SUPPRESSMSGBOXES /NORESTART /DIR=\"{into}\"",
            UseShellExecute = false,
        });

        process?.WaitForExit(120_000);

        if (File.Exists(Path.Combine(into, "Islet.exe"))) return true;

        Say($"  Setup finished with exit code {process?.ExitCode} but there is no Islet.exe in {into}.");
        return false;
    }

    private static void Uninstall(string from)
    {
        var uninstaller = Directory.Exists(from)
            ? Directory.EnumerateFiles(from, "unins*.exe").FirstOrDefault()
            : null;

        if (uninstaller is null)
        {
            Say($"  no uninstaller in {from}; nothing to remove.");
            return;
        }

        Say($"  uninstalling {from}");

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = uninstaller,
                Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART",
                UseShellExecute = false,
            });

            // Inno's uninstaller copies itself to %TEMP% and returns immediately, so
            // waiting on this process is not waiting on the uninstall. Watch the
            // folder instead.
            process?.WaitForExit(30_000);
            WaitFor(() => !File.Exists(Path.Combine(from, "Islet.exe")), TimeSpan.FromSeconds(90));

            Say(Directory.Exists(from) && File.Exists(Path.Combine(from, "Islet.exe"))
                ? "  the uninstall did not finish; remove it by hand."
                : "  uninstalled.");
        }
        catch (Exception ex)
        {
            Say($"  could not uninstall: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------
    // Starting and stopping the copy under test.

    private static Process Start(string exe, string appdata, string baseUrl)
    {
        var info = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };

        // The test seam. Updater refuses anything that is not a local file or
        // loopback, which this is.
        info.Environment["ISLET_UPDATE_FEED"] = baseUrl + "/latest.json";

        // Its own %APPDATA%\Islet, so settings.json, the replacement list, the
        // clipboard history and the log all land in the throwaway folder. Setting
        // APPDATA is not enough and was tried first: GetFolderPath asks Windows for
        // the known folder and ignores the variable, so the first run of this harness
        // started every one of the user's modules. Log.Directory honours this one, and
        // only while ISLET_UPDATE_FEED is set.
        info.Environment["ISLET_TEST_DATA"] = Path.Combine(appdata, "Islet");

        return Process.Start(info) ?? throw new InvalidOperationException("Islet did not start.");
    }

    /// <summary>
    /// Stops whatever Islet is running out of the test folder, and nothing else.
    ///
    /// Matching on the executable's path matters: the user's own Islet may be running
    /// from somewhere else entirely, and a harness that stopped every process called
    /// Islet would close it without asking.
    /// </summary>
    private static void StopIslet(string install)
    {
        if (RunningFrom(install) is not { } process) return;

        try
        {
            Say($"  stopping the test Islet (pid {process.Id})");
            process.Kill();
            process.WaitForExit(10_000);
        }
        catch (Exception ex)
        {
            Say($"  could not stop it: {ex.Message}");
        }
    }

    private static Process? RunningFrom(string folder)
    {
        foreach (var process in Process.GetProcessesByName("Islet"))
        {
            try
            {
                var path = process.MainModule?.FileName;
                if (path is not null &&
                    Path.GetDirectoryName(path)!.Equals(folder, StringComparison.OrdinalIgnoreCase))
                {
                    return process;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // A process that exited between the enumeration and the read.
            }
        }

        return null;
    }

    private static string VersionOf(string exe) =>
        File.Exists(exe)
            ? FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "?"
            : "<missing>";

    // ------------------------------------------------------------------
    // The window, found and pressed by name. Never by coordinate.

    private static AutomationElement? WaitForWindow(Process islet, TimeSpan timeout)
    {
        AutomationElement? window = null;
        WaitFor(() => (window = Find(islet)) is not null, timeout);
        return window;
    }

    /// <summary>
    /// The app window, which is the one with controls in it.
    ///
    /// Islet owns more top-level windows than the one a person sees: WinForms gives
    /// NotifyIcon a hidden message window, the hot-key service has a message-only
    /// window of its own, and both are named "Islet". Picking the first window with a
    /// title finds one of those about as often as not, which is why the test is
    /// "has it got any buttons" instead.
    /// </summary>
    private static AutomationElement? Find(Process? islet)
    {
        if (islet is null) return null;

        try
        {
            var windows = AutomationElement.RootElement.FindAll(
                TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, islet.Id));

            foreach (AutomationElement window in windows)
            {
                if (Buttons(window).Any()) return window;
            }
        }
        catch (ElementNotAvailableException)
        {
            // The process went away mid-search.
        }

        return null;
    }

    private static bool Press(AutomationElement window, string name, TimeSpan timeout)
    {
        var element = WaitForButton(window, n => n.Equals(name, StringComparison.Ordinal), timeout);
        if (element is null) return false;

        Invoke(element);
        return true;
    }

    private static AutomationElement? WaitForButton(
        AutomationElement window, Func<string, bool> matches, TimeSpan timeout, Action<string>? seen = null)
    {
        AutomationElement? found = null;

        WaitFor(() =>
        {
            foreach (var element in Buttons(window))
            {
                var name = element.Current.Name ?? "";
                seen?.Invoke(name);

                if (!matches(name)) continue;
                if (!element.Current.IsEnabled) continue;

                found = element;
                return true;
            }

            return false;
        }, timeout);

        return found;
    }

    private static IEnumerable<AutomationElement> Buttons(AutomationElement window)
    {
        AutomationElementCollection all;
        try
        {
            all = window.FindAll(TreeScope.Descendants,
                new OrCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton)));
        }
        catch (ElementNotAvailableException)
        {
            yield break;
        }

        foreach (AutomationElement element in all) yield return element;
    }

    /// <summary>
    /// Invoke, or Toggle/SelectionItem for the nav's radio buttons, which is how a
    /// page is opened. Never a click at a point: see the class remarks.
    /// </summary>
    private static void Invoke(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
        {
            ((InvokePattern)invoke).Invoke();
            return;
        }

        if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select))
        {
            ((SelectionItemPattern)select).Select();
            return;
        }

        if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle))
        {
            ((TogglePattern)toggle).Toggle();
        }
    }

    /// <summary>Every button the window has, for a failure message worth reading.</summary>
    private static string ButtonNames(AutomationElement window)
    {
        try
        {
            var names = Buttons(window)
                .Select(b => $"[{b.Current.ControlType.ProgrammaticName.Replace("ControlType.", "", StringComparison.Ordinal)}] " +
                             $"'{b.Current.Name}'")
                .ToList();

            return names.Count == 0 ? "(no buttons at all)" : string.Join(", ", names);
        }
        catch (ElementNotAvailableException)
        {
            return "(the window had gone before it could be read)";
        }
    }

    /// <summary>Everything the card is saying, for a failure message worth reading.</summary>
    private static string CardText(AutomationElement window)
    {
        try
        {
            var texts = window.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));

            var lines = new List<string>();
            foreach (AutomationElement text in texts)
            {
                var name = text.Current.Name;
                if (!string.IsNullOrWhiteSpace(name)) lines.Add(name);
            }

            return "The card says: " + string.Join(" | ", lines.TakeLast(6));
        }
        catch (ElementNotAvailableException)
        {
            return "(the window had gone before it could be read)";
        }
    }

    // ------------------------------------------------------------------

    private static bool WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (condition()) return true;
            }
            catch (ElementNotAvailableException)
            {
                // The window closed under the search. Keep waiting; the caller's
                // timeout is the real limit.
            }

            Thread.Sleep(250);
        }

        return false;
    }

    private static bool WaitForExit(Process process, TimeSpan timeout) =>
        process.WaitForExit((int)timeout.TotalMilliseconds);

    private static void Check(string name, bool ok, string? detail = null)
    {
        _checks++;
        if (ok) { Say($"  ok       {name}"); return; }

        Failures.Add(name + (detail is null ? "" : "  -> " + detail));
        Say($"  FAIL     {name}{(detail is null ? "" : "  -> " + detail)}");
    }

    private static void Pass(string name) => Check(name, true);

    private static void Fail(string why)
    {
        _checks++;
        Failures.Add(why);
        Say("  FAIL     " + why);
    }

    private static void Say(string line) => Console.WriteLine(line);

    /// <summary>The log while Islet still has it open, which File.ReadAllText will not do.</summary>
    private static string ReadAll(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return "";
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }

    private static void TryDeleteFolder(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Serves the folder <c>test-release.ps1</c> built, over loopback.
///
/// HttpListener rather than a dependency: it is in the framework and it binds to
/// 127.0.0.1 without an administrator-registered URL reservation. The point of
/// serving it at all, rather than pointing the app at the files, is that it exercises
/// the same HttpClient path a real release takes — a Content-Length, a streamed body,
/// a separate request for the .sha256.
/// </summary>
internal sealed class FeedServer(string folder, int port) : IDisposable
{
    private readonly HttpListener _listener = new();
    private CancellationTokenSource? _stopping;

    public string BaseUrl { get; } = $"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}";

    public void Start()
    {
        _listener.Prefixes.Add(BaseUrl + "/");
        _listener.Start();
        _stopping = new CancellationTokenSource();
        _ = Task.Run(() => ServeAsync(_stopping.Token));
    }

    private async Task ServeAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && _listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            var name = Path.GetFileName(context.Request.Url?.LocalPath ?? "");
            var path = Path.Combine(folder, name);

            try
            {
                if (!string.IsNullOrEmpty(name) && File.Exists(path))
                {
                    var bytes = name.Equals("latest.json", StringComparison.OrdinalIgnoreCase)
                        ? Encoding.UTF8.GetBytes(await PointAtMeAsync(path, cancellationToken).ConfigureAwait(false))
                        : await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                    context.Response.ContentType = name.EndsWith(".json", StringComparison.Ordinal)
                        ? "application/json"
                        : "application/octet-stream";
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    context.Response.StatusCode = 404;
                }
            }
            catch (Exception ex) when (ex is IOException or HttpListenerException)
            {
                // The client went away mid-response. Nothing to do about it here.
            }
            finally
            {
                context.Response.Close();
            }
        }
    }

    /// <summary>
    /// Serves the release with its asset URLs pointed at this server.
    ///
    /// <para>
    /// <c>test-release.ps1</c>, run without <c>-Serve</c>, writes the assets as
    /// <c>file://</c> URLs, which the app accepts and which is the right default for
    /// somebody poking at it by hand. Left alone, this harness would then be testing
    /// an HTTP release fetch followed by a file copy, and the branch that actually
    /// matters — a streamed body with a Content-Length, a second request for the
    /// .sha256 — would never run. The <c>file://</c> branch has its own checks in
    /// run-update-checks.ps1.
    /// </para>
    /// </summary>
    private async Task<string> PointAtMeAsync(string path, CancellationToken cancellationToken)
    {
        var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);

        return System.Text.RegularExpressions.Regex.Replace(
            json,
            "\"browser_download_url\"\\s*:\\s*\"[^\"]*/([^\"/]+)\"",
            m => $"\"browser_download_url\": \"{BaseUrl}/{m.Groups[1].Value}\"");
    }

    public void Dispose()
    {
        _stopping?.Cancel();
        _stopping?.Dispose();
        if (_listener.IsListening) _listener.Stop();
        _listener.Close();
    }
}
