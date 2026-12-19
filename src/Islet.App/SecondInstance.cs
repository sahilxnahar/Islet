// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace Islet.App;

/// <summary>
/// Lets a second copy of Islet tell the running one what the person asked for,
/// then leave.
///
/// Islet lives in the tray, so it is almost always already running. That makes the
/// second copy the normal case rather than the odd one: every Start menu entry,
/// every shortcut, and every hotkey bound in another launcher starts one.
///
/// There used to be a single EventWaitHandle here meaning "show the window", and
/// it was set no matter what the second copy had been asked to do. So
/// `Islet.exe --mixer`, which exists precisely so a launcher can open the volume
/// mixer, opened the main window instead — wrong, and only wrong in the one
/// situation the switch was written for, which is why it read as working.
///
/// What crosses the pipe is one word from a fixed set, never a command line. The
/// running copy decides what each word means; a caller cannot name a file, pass a
/// token or reach anything that was not already a button in the app.
/// </summary>
internal static class SecondInstance
{
    /// <summary>What a relayed launch is allowed to ask for.</summary>
    internal enum Request
    {
        ShowWindow,
        QuickPanel,
        Mixer,
    }

    /// <summary>
    /// Per user, so two people signed in at once do not share one pipe. Derived
    /// with SHA-256 rather than string.GetHashCode, which .NET randomises per
    /// process — the two copies would hash the same name differently and never
    /// find each other.
    /// </summary>
    private static string PipeName
    {
        get
        {
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName));
            var suffix = string.Concat(digest[..4].Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
            return "Islet.Launch." + suffix;
        }
    }

    /// <summary>Reads the switches a copy was started with as one request.</summary>
    internal static Request Read(string[] args)
    {
        bool Has(string flag) =>
            args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

        if (Has("--quick")) return Request.QuickPanel;
        if (Has("--mixer")) return Request.Mixer;
        return Request.ShowWindow;
    }

    /// <summary>
    /// Hands the request to the copy already running. False if there is nothing
    /// listening — an older build, or one on its way out — and the caller should
    /// say so rather than exit silently.
    /// </summary>
    internal static bool TrySend(Request request)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);

            // Short: the running copy answers at once or is not really there. A
            // long wait here is a second icon's worth of nothing on the taskbar.
            client.Connect(timeout: 1500);

            using var writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true };
            writer.WriteLine(request.ToString());
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Listens for the requests, calling <paramref name="onRequest"/> for each.
    ///
    /// A background thread blocking on a connection, which costs nothing until one
    /// arrives and dies with the process, so there is no shutdown path to get
    /// wrong. One instance at a time is enough: these arrive when a person clicks
    /// something, not in a stream.
    /// </summary>
    internal static void Listen(Action<Request> onRequest)
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = CreatePipe();
                    server.WaitForConnection();

                    using var reader = new StreamReader(server, new UTF8Encoding(false));
                    var line = reader.ReadLine();

                    if (Enum.TryParse<Request>(line, ignoreCase: false, out var request))
                    {
                        onRequest(request);
                    }
                }
                catch (IOException)
                {
                    // A caller that gave up mid-write. Wait for the next one.
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
            }
        })
        {
            IsBackground = true,
            Name = "Islet launch listener",
        };

        thread.Start();
    }

    /// <summary>
    /// Granted to this user's SID alone — not Everyone, not Authenticated Users.
    /// Another account signed in to the same machine cannot open it, and so cannot
    /// make windows appear on this desktop.
    /// </summary>
    private static NamedPipeServerStream CreatePipe()
    {
        using var identity = WindowsIdentity.GetCurrent();

        if (identity.User is not { } user)
        {
            return new NamedPipeServerStream(
                PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte);
        }

        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            user,
            PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
            AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.None, 0, 0, security);
    }
}
