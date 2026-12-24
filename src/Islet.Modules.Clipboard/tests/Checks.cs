// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Microsoft.Win32;
using Islet.Core;
using Islet.Modules.Clipboard;

namespace Islet.Modules.Clipboard.Tests;

/// <summary>
/// Headless checks for the clipboard module's privacy features — overwhelmingly for
/// <see cref="UrlCleaner"/>, because that is where the bugs will be.
///
/// <para>A URL cleaner fails in a way almost nothing else does: silently, on one
/// link in fifty, in somebody else's inbox. Nobody reports it as a bug in a
/// clipboard manager; they report it as "that link you sent me doesn't work". So
/// this file is deliberately table-shaped and deliberately long, and the three
/// loops at the top walk the module's <i>real</i> tables through
/// <c>…ForChecks()</c> rather than a copy of them — a name added to the module is
/// covered the moment it is added, and cannot be forgotten here.</para>
///
/// <para>Nothing in here touches the real clipboard, opens a window or registers a
/// hot key. One section does attach to <see cref="Microsoft.Win32.SystemEvents"/>
/// and detach again — that is the thing it is checking — but in this process only,
/// and nothing in it is ever armed, so no clear can fire. Another writes a history,
/// into a folder of its own under TEMP. It is safe to run while
/// Islet is live. Run it with run-checks.ps1.</para>
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is [OwnClipboard.Outside]) return OwnClipboard.Run(Check);
        if (args is [OwnClipboard.Inside]) return OwnClipboard.RunInside(Check, () => _failed == 0 ? 0 : 1);

        Console.WriteLine("Islet — clipboard module checks");
        Console.WriteLine();

        Section("Every name on the removal list");
        EveryGlobalName();

        Section("Every host-scoped name, on its own host and nowhere else");
        EveryHostScopedName();

        Section("The exceptions: names that must survive");
        EveryException();

        Section("The cases that break links");
        LoadBearing();

        Section("Redirects are never touched");
        RedirectsUntouched();

        Section("Shapes: no query, fragments, empty results, malformed, not a URL");
        Shapes();

        Section("Nothing else about the URL may change");
        Fidelity();

        Section("Guard rails on the lists themselves");
        ListSanity();

        Section("The history entry carries the original");
        EntryMarking();

        Section("Settings round-trip");
        OptionsRoundTrip();

        Section("What is on disk cannot be read there");
        StoredHistory();

        Section("Searching it from the command palette");
        SearchChecks.Run(Check);

        Section("Paste in order");
        OrderChecks.Run(Check);

        Section("Copies, on a clipboard that nobody else has");
        OwnClipboard.Start(Check);

        Section("The session and power hooks are let go of");
        HooksAreReleased();

        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------
    // The tables, walked.

    /// <summary>
    /// Every name on the global list, dropped into an ordinary URL between two
    /// parameters that must survive. Between, not at an end: a cleaner that got the
    /// separator logic wrong would pass an end-of-query case and mangle this one.
    /// </summary>
    private static void EveryGlobalName()
    {
        var names = UrlCleaner.GlobalNamesForChecks();
        Check($"the list has entries ({names.Length})", names.Length > 20);

        foreach (var name in names)
        {
            Same($"global: {name}",
                $"https://example.com/page?a=1&{name}=something&b=2",
                "https://example.com/page?a=1&b=2");
        }

        // The one prefix rule, including names nobody has invented yet.
        Same("utm_ prefix: utm_source", "https://example.com/p?utm_source=x&a=1", "https://example.com/p?a=1");
        Same("utm_ prefix: utm_id", "https://example.com/p?utm_id=x&a=1", "https://example.com/p?a=1");
        Same("utm_ prefix: utm_marketing_tactic",
            "https://example.com/p?utm_marketing_tactic=x&a=1", "https://example.com/p?a=1");
        Same("utm_ prefix: a name invented tomorrow",
            "https://example.com/p?utm_whatever_comes_next=x&a=1", "https://example.com/p?a=1");

        // Names are compared without regard to case. Trackers are lower case in
        // practice, but a link that has been through a rewriting proxy may not be.
        Same("case: UTM_SOURCE", "https://example.com/p?UTM_SOURCE=x&a=1", "https://example.com/p?a=1");
        Same("case: FBCLID", "https://example.com/p?FBCLID=x&a=1", "https://example.com/p?a=1");

        // "utm" on its own is not "utm_" and is not on the list.
        Unchanged("utm on its own is not the prefix", "https://example.com/p?utm=x&a=1");
    }

    /// <summary>
    /// Each host-scoped name twice: removed on the host that minted it, and left
    /// alone on a host that did not. The second half is the whole reason the table
    /// is scoped, so it is worth as many assertions as the first.
    /// </summary>
    private static void EveryHostScopedName()
    {
        var scoped = UrlCleaner.HostScopedForChecks();
        Check($"the table has entries ({scoped.Length})", scoped.Length > 10);

        foreach (var (host, name) in scoped)
        {
            Same($"scoped: {name} on {host}",
                $"https://{host}/p?keep=1&{name}=x",
                $"https://{host}/p?keep=1");

            // example.com minted none of these.
            Unchanged($"scoped: {name} NOT on example.com",
                $"https://example.com/p?keep=1&{name}=x");
        }

        // A registrable domain in the table answers for its subdomains …
        Same("subdomain: www.youtube.com",
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ&si=abc123",
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ");
        Same("subdomain: music.youtube.com",
            "https://music.youtube.com/watch?v=abc&si=xyz",
            "https://music.youtube.com/watch?v=abc");

        // … and only for its subdomains. Suffix matching without the dot is how a
        // list like this starts eating other people's sites.
        Unchanged("lookalike: notyoutube.com", "https://notyoutube.com/watch?v=a&si=b");
        Unchanged("lookalike: youtube.com.evil.test", "https://youtube.com.evil.test/watch?v=a&si=b");
    }

    private static void EveryException()
    {
        var kept = UrlCleaner.KeptForChecks();
        Check($"the exception table has entries ({kept.Length})", kept.Length > 5);

        foreach (var (host, name) in kept)
        {
            // Sitting right next to something that IS removed, so the test proves
            // the cleaner ran and chose to leave this one.
            Same($"kept: {name} on {host}",
                $"https://{host}/p?{name}=1&utm_source=x",
                $"https://{host}/p?{name}=1");
        }
    }

    /// <summary>
    /// The named cases from the brief: parameters that look like tracking and are
    /// not. These are the links a careless cleaner breaks.
    /// </summary>
    private static void LoadBearing()
    {
        // si is a share token on YouTube and a required token on Spotify. Same
        // name, opposite answers — this pair is the reason the table is host-scoped
        // instead of flat.
        Same("si on youtu.be goes",
            "https://youtu.be/dQw4w9WgXcQ?si=Hq2kL9", "https://youtu.be/dQw4w9WgXcQ");
        Unchanged("si on open.spotify.com stays",
            "https://open.spotify.com/track/4cOdK2wGLETKBW3PvgPWqT?si=8f3a2b1c");
        Unchanged("si on a Spotify playlist stays",
            "https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M?si=abc&nd=1");

        // t is a share token on X and a start time on YouTube.
        Same("t on x.com goes",
            "https://x.com/someone/status/1234567890?s=20&t=Ab3Kd9", "https://x.com/someone/status/1234567890");
        Unchanged("t on youtu.be stays — it is the timestamp",
            "https://youtu.be/dQw4w9WgXcQ?t=43");
        Same("si goes and t stays on the same youtu.be link",
            "https://youtu.be/dQw4w9WgXcQ?si=Hq2kL9&t=43", "https://youtu.be/dQw4w9WgXcQ?t=43");

        // The rest of the brief's named set, in one realistic link each.
        Same("fbclid", "https://example.com/article?fbclid=IwAR0abc", "https://example.com/article");
        Same("gclid", "https://shop.example.com/x?gclid=Cj0KCQ&size=m", "https://shop.example.com/x?size=m");
        Same("igshid", "https://example.com/p/abc/?igshid=MzRlODBi", "https://example.com/p/abc/");
        Same("mc_eid with mc_cid",
            "https://news.example.com/story?mc_cid=9f&mc_eid=3b1&page=2",
            "https://news.example.com/story?page=2");
        Same("the full utm set plus a real parameter",
            "https://example.com/buy?utm_source=newsletter&sku=A42&utm_medium=email&utm_campaign=spring&utm_content=cta",
            "https://example.com/buy?sku=A42");

        // Real state that merely looks machine-generated. None of these is on any
        // list and none of them may ever be guessed at.
        Unchanged("a session-looking parameter nobody listed",
            "https://example.com/app?session=9f3b2c1d8e7a&view=grid");
        Unchanged("an id parameter", "https://example.com/item?id=8831&ref=sidebar");
        Unchanged("an OAuth callback", "https://example.com/callback?code=abc123&state=xyz789");
        Unchanged("a search query", "https://example.com/search?q=utm_source&page=2");
        Unchanged("nothing on the list at all", "https://example.com/p?a=1&b=2&c=3");
    }

    private static void RedirectsUntouched()
    {
        foreach (var host in UrlCleaner.RedirectorsForChecks())
        {
            Unchanged($"redirector: {host}", $"https://{host}/abc123?utm_source=x&fbclid=y");
        }

        Unchanged("subdomain of a redirector",
            "https://eu01.safelinks.protection.outlook.com/?url=x&utm_source=y");

        // A path segment that means "jump".
        Unchanged("/url path", "https://www.google.com/url?q=example.com&utm_source=x");
        Unchanged("/redirect path", "https://example.com/redirect?to=somewhere&utm_source=x");
        Unchanged("/away path", "https://example.com/away?dest=somewhere&utm_source=x");

        // The strongest signal, and the one that catches hosts nobody listed: a
        // parameter whose value is itself a URL.
        Unchanged("a plain URL in a value",
            "https://unknown.test/go2?next=https://elsewhere.test/page&utm_source=x");
        Unchanged("an escaped URL in a value",
            "https://unknown.test/l.php?u=https%3A%2F%2Felsewhere.test%2Fpage&fbclid=1");
        Unchanged("a scheme-relative URL in a value",
            "https://unknown.test/x?to=%2F%2Felsewhere.test%2Fp&utm_source=x");

        // But an ordinary path that merely contains the letters is not a redirect.
        Same("/url is a segment, not a substring",
            "https://example.com/curling?utm_source=x&a=1", "https://example.com/curling?a=1");
    }

    private static void Shapes()
    {
        // No query at all.
        Unchanged("no query", "https://example.com/page");
        Unchanged("no query, with a trailing slash", "https://example.com/");
        Unchanged("bare host", "https://example.com");
        Unchanged("an empty query", "https://example.com/page?");

        // Fragments. Never touched, and a "?" inside one is not a query.
        Same("fragment survives", "https://example.com/p?utm_source=a#section", "https://example.com/p#section");
        Same("fragment survives beside a kept parameter",
            "https://example.com/p?a=1&utm_source=b#frag", "https://example.com/p?a=1#frag");
        Unchanged("a ? inside the fragment is not a query",
            "https://example.com/p#anchor?utm_source=a");
        Unchanged("a client-side route in the fragment",
            "https://example.com/app#/route?utm_source=a&utm_medium=b");

        // Stripping everything takes the "?" with it. A dangling "?" makes a
        // perfectly good link look damaged.
        Same("stripping empties the query",
            "https://example.com/page?utm_source=a&utm_medium=b", "https://example.com/page");
        Same("stripping empties the query, with a fragment",
            "https://example.com/page?utm_source=a#f", "https://example.com/page#f");
        Same("stripping empties the query, bare host",
            "https://example.com?fbclid=1", "https://example.com");

        // Malformed.
        Unchanged("scheme only", "https://");
        Unchanged("no scheme", "example.com/p?utm_source=a");
        Unchanged("scheme-relative", "//example.com/p?utm_source=a");
        Unchanged("empty host", "https://?utm_source=a");
        Unchanged("an unclosed bracket host", "https://[::1/p?utm_source=a");
        Unchanged("a stray colon", "http:///?utm_source=a");

        // Not a URL at all.
        Unchanged("plain prose", "the quick brown fox");
        Unchanged("a bare query string", "utm_source=newsletter&utm_medium=email");
        Unchanged("a Windows path", @"C:\Users\someone\file.txt?utm_source=a");
        Unchanged("a UNC path", @"\\server\share\file?utm_source=a");
        Unchanged("another scheme: mailto", "mailto:someone@example.com?utm_source=a");
        Unchanged("another scheme: ftp", "ftp://example.com/f?utm_source=a");
        Unchanged("another scheme: file", "file:///C:/x?utm_source=a");
        Unchanged("another scheme: javascript", "javascript:void(0)?utm_source=a");
        Unchanged("empty", string.Empty);
        Unchanged("whitespace only", "   ");
        UnchangedNull("null");

        // A link inside prose is prose. Deciding where the URL ends is a guess, and
        // every guess at it is wrong for somebody's punctuation.
        Unchanged("a URL in a sentence",
            "look at https://example.com/p?utm_source=a for details");
        Unchanged("two URLs",
            "https://example.com/?utm_source=a https://other.test/?utm_source=b");
        Unchanged("a URL on its own line inside a block",
            "first line\nhttps://example.com/?utm_source=a");

        // Surrounding whitespace is not prose, though: it is what a double-click
        // selection picks up.
        Same("leading and trailing whitespace is trimmed",
            "  https://example.com/p?utm_source=a  ", "https://example.com/p");

        // Enormous input is a document, not a link.
        Unchanged("absurdly long", "https://example.com/p?utm_source=" + new string('a', 5000));

        // Credentials in a URL: not something to start rewriting.
        Unchanged("userinfo", "https://user:secret@example.com/p?utm_source=a");

        // Parameters with no "=" on either side of the decision.
        Same("a valueless tracking parameter goes",
            "https://example.com/p?utm_source&a=1", "https://example.com/p?a=1");
        Same("a valueless real parameter stays",
            "https://example.com/p?flag&utm_source=1", "https://example.com/p?flag");

        // Idempotent: cleaning what has already been cleaned finds nothing.
        var once = Clean("https://example.com/p?a=1&utm_source=x");
        Check("cleaning twice is a no-op", once.Changed && !Clean(once.Result!).Changed);
    }

    /// <summary>
    /// The cleaner removes parameters. It must not, as a side effect, normalise
    /// anything — which is exactly what going through <see cref="Uri"/> and back
    /// would do.
    /// </summary>
    private static void Fidelity()
    {
        Same("the order of what is left is kept",
            "https://example.com/p?z=1&utm_source=x&a=2&m=3", "https://example.com/p?z=1&a=2&m=3");

        Same("percent-encoding in values is untouched",
            "https://example.com/p?b=%20%2B%26&utm_source=x&a=caf%C3%A9",
            "https://example.com/p?b=%20%2B%26&a=caf%C3%A9");

        Same("the case of the host is kept",
            "https://EXAMPLE.com/Path?utm_source=x&A=1", "https://EXAMPLE.com/Path?A=1");

        Same("a port is kept",
            "https://example.com:8443/p?utm_source=x&a=1", "https://example.com:8443/p?a=1");

        Same("an encoded slash in the path is not decoded",
            "https://example.com/a%2Fb/c?utm_source=x", "https://example.com/a%2Fb/c");

        Same("a plus sign in a value is not turned into a space",
            "https://example.com/p?q=a+b&utm_source=x", "https://example.com/p?q=a+b");

        Same("an empty query segment is left exactly where it was",
            "https://example.com/p?a=1&&utm_source=2", "https://example.com/p?a=1&");

        Same("http works the same as https",
            "http://example.com/p?utm_source=x&a=1", "http://example.com/p?a=1");

        Same("a repeated tracking parameter goes every time",
            "https://example.com/p?utm_source=a&b=1&utm_source=c", "https://example.com/p?b=1");

        // The reported names, which is what the toast and the tooltip show.
        var result = Clean("https://example.com/p?utm_source=a&keep=1&fbclid=b&gclid=c");
        Check("the removed names are reported", result.Changed &&
            string.Equals(string.Join(",", result.Removed), "utm_source,fbclid,gclid", StringComparison.Ordinal));
        Check("nothing is reported when nothing changed",
            Clean("https://example.com/p?a=1").Removed.Count == 0);
    }

    /// <summary>
    /// Guards against the edit this file is most likely to receive one day: someone
    /// promoting a short, generic name to the global list because it happened to be
    /// tracking on the site they were looking at.
    /// </summary>
    private static void ListSanity()
    {
        var global = UrlCleaner.GlobalNamesForChecks();

        string[] mustNeverBeGlobal =
        [
            "id", "ref", "ref_", "q", "s", "t", "v", "p", "page", "url", "u", "to",
            "next", "code", "state", "token", "key", "si", "list", "index", "lang",
            "search", "query", "redirect_uri", "return", "callback", "session",
            "utm", "start", "end", "time", "tag", "psc", "th", "sku", "item",
        ];

        foreach (var name in mustNeverBeGlobal)
        {
            Check($"not globally removed: {name}",
                !global.Contains(name, StringComparer.OrdinalIgnoreCase));
        }

        foreach (var name in global)
        {
            // Two characters is not a namespace. Everything on the global list is a
            // vendor-minted name, and vendors do not mint two-letter ones.
            Check($"long enough to be a namespace: {name}", name.Length >= 3);
        }

        // The exception table must actually protect the thing it exists for.
        var kept = UrlCleaner.KeptForChecks();
        Check("spotify/si is in the exception table",
            kept.Any(e => e.Host.Contains("spotify", StringComparison.OrdinalIgnoreCase) &&
                          string.Equals(e.Name, "si", StringComparison.Ordinal)));
        Check("youtu.be/t is in the exception table",
            kept.Any(e => string.Equals(e.Host, "youtu.be", StringComparison.Ordinal) &&
                          string.Equals(e.Name, "t", StringComparison.Ordinal)));
    }

    // ------------------------------------------------------------------

    private static void EntryMarking()
    {
        var plain = new ClipboardEntry { Kind = ClipboardEntryKind.Text, Text = "hello" };
        Check("an ordinary entry is not marked", !plain.WasCleaned);
        Check("an ordinary entry has no tooltip", plain.CleanedTooltip.Length == 0);
        Check("an ordinary entry's detail says nothing about tracking",
            !plain.Detail.Contains("tracking", StringComparison.Ordinal));

        var cleaned = new ClipboardEntry
        {
            Kind = ClipboardEntryKind.Text,
            Text = "https://example.com/p",
            OriginalText = "https://example.com/p?utm_source=a&fbclid=b",
            RemovedParameters = ["utm_source", "fbclid"],
        };

        Check("a cleaned entry is marked", cleaned.WasCleaned);
        Check("a cleaned entry says so in its detail line",
            cleaned.Detail.Contains("tracking removed", StringComparison.Ordinal));
        Check("the tooltip names the parameters",
            cleaned.CleanedTooltip.Contains("utm_source", StringComparison.Ordinal) &&
            cleaned.CleanedTooltip.Contains("fbclid", StringComparison.Ordinal));
        Check("the tooltip says how to get the original back",
            cleaned.CleanedTooltip.Contains("Ctrl+Enter", StringComparison.Ordinal));

        // The undo has to be findable by searching for the part that was taken
        // away, or a history that holds the original does not help anybody.
        Check("searching finds it by the removed parameter",
            cleaned.Matches("fbclid"));
        Check("searching still finds it by the cleaned text",
            cleaned.Matches("example.com"));
    }

    private static void OptionsRoundTrip()
    {
        var defaults = new ClipboardOptions();

        // The brief's headline requirement, asserted rather than assumed.
        Check("cleaning is off by default", !defaults.CleanLinks);
        Check("the timer is off by default", defaults.AutoClearAfterSeconds == 0);
        Check("clear-on-lock is off by default", !defaults.AutoClearOnLock);
        Check("clear-on-sleep is off by default", !defaults.AutoClearOnSleep);
        Check("so nothing is hooked by default", !defaults.AnyAutoClear);

        // Announcing defaults to on, but is only reachable once cleaning is on.
        Check("announcing defaults to on", defaults.AnnounceCleanedLinks);

        Check("any one trigger is enough to hook",
            new ClipboardOptions { AutoClearOnLock = true }.AnyAutoClear);
        Check("a timer alone is enough to hook",
            new ClipboardOptions { AutoClearAfterSeconds = 90 }.AnyAutoClear);
        Check("a zero timer is not",
            !new ClipboardOptions { AutoClearAfterSeconds = 0 }.AnyAutoClear);
    }

    /// <summary>
    /// The history is encrypted on disk, one written by an older Islet is taken over
    /// and the readable copy removed, and one that cannot be opened is kept.
    /// </summary>
    private static void StoredHistory()
    {
        const string Secret = "correct horse battery staple";

        // Everything below deletes files, so this is asked first, and it stops there.
        var real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Islet");
        var elsewhere = !Log.Directory.StartsWith(real, StringComparison.OrdinalIgnoreCase);
        Check("the checks are not using the real history", elsewhere);
        if (!elsewhere) return;

        Directory.CreateDirectory(ClipboardStore.ImageDirectory);

        // Round trip.
        var first = new ClipboardStore(new ClipboardOptions());
        first.Add(new ClipboardEntry { Kind = ClipboardEntryKind.Text, Text = Secret });
        first.Save();

        var raw = File.ReadAllBytes(ClipboardStore.FilePath);
        Check("a saved history is marked as encrypted", AtRest.IsProtected(raw));
        Check("the copied text is not in the file",
            !Encoding.UTF8.GetString(raw).Contains("horse", StringComparison.Ordinal) &&
            !Encoding.Unicode.GetString(raw).Contains("horse", StringComparison.Ordinal));

        var again = new ClipboardStore(new ClipboardOptions());
        again.Load();
        Check("it comes back the same", again.Entries.Count == 1 && again.Entries[0].Text == Secret);

        // A history from 0.2.0 or earlier: readable, with a byte-order mark and an image.
        File.Delete(ClipboardStore.FilePath);
        byte[] picture = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4];
        var png = Path.Combine(ClipboardStore.ImageDirectory, "old.png");
        File.WriteAllBytes(png, picture);
        File.WriteAllText(ClipboardStore.PlainFilePath,
            $$"""{"version":1,"entries":[{"id":"a","kind":0,"text":"{{Secret}}","isPinned":true},{"id":"b","kind":1,"imageFile":"old.png"}]}""",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var moved = new ClipboardStore(new ClipboardOptions());
        moved.Load();
        Check("an older history is read", moved.Entries.Count == 2 && moved.Entries[0].Text == Secret);
        Check("and its pin survives", moved.Entries.Count > 0 && moved.Entries[0].IsPinned);
        Check("the readable file is gone", !File.Exists(ClipboardStore.PlainFilePath));
        Check("the encrypted one is there", File.Exists(ClipboardStore.FilePath));
        Check("the readable picture is gone", !File.Exists(png));

        var image = moved.Entries.FirstOrDefault(e => e.Kind == ClipboardEntryKind.Image)?.FullImagePath;
        Check("the picture was encrypted",
            image is not null && File.Exists(image) && AtRest.IsProtected(File.ReadAllBytes(image)));
        Check("and is the same picture",
            image is not null && File.Exists(image) && AtRest.Open(File.ReadAllBytes(image)).SequenceEqual(picture));

        // Damaged: the mark is right and nothing after it is.
        byte[] damaged = [.. File.ReadAllBytes(ClipboardStore.FilePath)[..40], 0, 0, 0];
        File.WriteAllBytes(ClipboardStore.FilePath, damaged);
        var broken = new ClipboardStore(new ClipboardOptions());
        broken.Load();
        broken.Add(new ClipboardEntry { Kind = ClipboardEntryKind.Text, Text = "after" });
        broken.Save();

        var aside = ClipboardStore.FilePath + ".unreadable";
        Check("a history that will not open is set aside, not overwritten",
            File.Exists(aside) && File.ReadAllBytes(aside).SequenceEqual(damaged));
    }

    /// <summary>
    /// <see cref="ClipboardAutoClear"/> attaches to <see cref="SystemEvents"/>, which
    /// is static, so a subscription it forgets to drop outlives the module: the
    /// window is closed, the module reports itself stopped, and the clipboard still
    /// gets emptied on every lock until the process exits. There is nothing in that
    /// failure to point a debugger at, so it gets a check.
    ///
    /// <para>This is the one section that touches <see cref="SystemEvents"/> at all.
    /// It attaches and detaches in its own process, within a few microseconds, and
    /// asserts that it ends attached to nothing. It never clears a clipboard: no
    /// trigger is ever allowed to fire, because nothing arms it.</para>
    /// </summary>
    private static void HooksAreReleased()
    {
        var on = new ClipboardOptions { AutoClearOnLock = true, AutoClearOnSleep = true };
        var off = new ClipboardOptions();

        using (var autoClear = new ClipboardAutoClear(
            off, Dispatcher.CurrentDispatcher, () => false, () => { }))
        {
            Check("nothing is hooked before Refresh", !autoClear.HookedForChecks);

            autoClear.Refresh(off);
            Check("still nothing hooked with every trigger off", !autoClear.HookedForChecks);

            autoClear.Refresh(on);
            Check("hooked once a trigger is on", autoClear.HookedForChecks);

            autoClear.Refresh(on);
            Check("hooking twice is not two subscriptions", autoClear.HookedForChecks);

            // The path that matters most in daily use: the user unticks the last box
            // in settings. Save calls Refresh, and Refresh must let go.
            autoClear.Refresh(off);
            Check("turning the last trigger off unhooks", !autoClear.HookedForChecks);

            // And back on, so Dispose below has something to release.
            autoClear.Refresh(on);
            Check("hooked again", autoClear.HookedForChecks);
        }

        // Dispose is what ClipboardModule.Stop calls. Proven separately because it
        // is the path a stopped module depends on, and the one nobody watches.
        var disposed = new ClipboardAutoClear(on, Dispatcher.CurrentDispatcher, () => false, () => { });
        disposed.Refresh(on);
        Check("hooked, ready to dispose", disposed.HookedForChecks);

        disposed.Dispose();
        Check("Dispose detaches both handlers", !disposed.HookedForChecks);

        disposed.Dispose();
        Check("disposing twice is harmless", !disposed.HookedForChecks);
    }

    // ------------------------------------------------------------------

    private static (bool Changed, string? Result, List<string> Removed) Clean(string? input)
    {
        var changed = UrlCleaner.TryClean(input, out var cleaned, out var removed);
        return (changed, cleaned, removed);
    }

    /// <summary>Asserts that the cleaner rewrote <paramref name="input"/> to exactly <paramref name="expected"/>.</summary>
    private static void Same(string label, string input, string expected)
    {
        var (changed, result, _) = Clean(input);

        if (!changed)
        {
            Fail(label, "left unchanged", expected);
            return;
        }

        if (!string.Equals(result, expected, StringComparison.Ordinal))
        {
            Fail(label, result ?? "(null)", expected);
            return;
        }

        Pass(label);
    }

    /// <summary>Asserts that the cleaner left <paramref name="input"/> alone.</summary>
    private static void Unchanged(string label, string input)
    {
        var (changed, result, removed) = Clean(input);

        if (changed)
        {
            Fail(label, result ?? "(null)", "unchanged");
            return;
        }

        if (removed.Count != 0)
        {
            Fail(label, $"reported {removed.Count} removals", "no removals reported");
            return;
        }

        Pass(label);
    }

    private static void UnchangedNull(string label)
    {
        var (changed, _, _) = Clean(null);
        if (changed) Fail(label, "changed", "unchanged");
        else Pass(label);
    }

    private static void Check(string label, bool condition)
    {
        if (condition) Pass(label);
        else Fail(label, "false", "true");
    }

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"  {title}");
        Console.WriteLine($"  {new string('-', title.Length)}");
    }

    private static void Pass(string label)
    {
        _passed++;

        // Passing cases are counted, not printed: there are several hundred of them
        // and a wall of green hides the one line that matters.
        if (Environment.GetEnvironmentVariable("ISLET_CHECKS_VERBOSE") is not null)
            Console.WriteLine($"    ok    {label}");
    }

    private static void Fail(string label, string got, string want)
    {
        _failed++;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    FAIL  {label}"));
        Console.WriteLine($"            got:  {got}");
        Console.WriteLine($"            want: {want}");
    }
}
