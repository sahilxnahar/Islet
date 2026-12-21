// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Upkeep;

/// <summary>Which messaging app a folder belongs to.</summary>
internal enum MessagingApp
{
    WhatsApp = 0,
    Telegram = 1,
    Signal = 2,
}

/// <summary>
/// How a folder's path came to be written down here.
///
/// This is not decoration. The difference between "I watched this app fill this
/// folder on a real machine" and "a blog said this is where it goes" is the
/// difference between a rule that frees space and a rule that eats somebody's
/// work, and the page says which one each line is.
/// </summary>
internal enum PathEvidence
{
    /// <summary>
    /// Seen on a real installation: the app was installed, the folder was there,
    /// and it held what it claims to hold.
    /// </summary>
    Observed = 0,

    /// <summary>
    /// Read out of the app's own configuration on a real installation — the app
    /// says this is where it writes, but nothing has been seen arriving.
    /// </summary>
    Configured = 1,

    /// <summary>
    /// Written from documentation and reports, never confirmed against a real
    /// installation here. Correct as far as anyone can tell, and the page says so
    /// rather than implying it was checked.
    /// </summary>
    Documented = 2,
}

/// <summary>
/// One folder a messaging app writes received files into, and what may be done
/// with it.
/// </summary>
internal sealed class MessagingFolder
{
    /// <summary>Stable key for settings and for the page's rows.</summary>
    internal required string Key { get; init; }

    internal required MessagingApp App { get; init; }

    /// <summary>What the person sees — "WhatsApp Desktop (from the Store)".</summary>
    internal required string Label { get; init; }

    /// <summary>The folder, already expanded for this machine. Never null, may not exist.</summary>
    internal required string Path { get; init; }

    internal required PathEvidence Evidence { get; init; }

    /// <summary>
    /// False for a folder that is the app's own store rather than a pile of saved
    /// copies. Those are shown — they are frequently the largest thing on the list,
    /// and a person asking where their disk went deserves to see them — but no rule
    /// may ever be attached to one, and the sweep refuses them a second time at the
    /// point of removal.
    ///
    /// The distinction is the whole safety argument of this feature. A file in
    /// <c>Downloads\Telegram Desktop</c> is a second copy of something still in the
    /// chat; deleting it loses nothing that cannot be fetched again. A file in
    /// Signal's <c>attachments.noindex</c> is the only copy, and the message that
    /// refers to it goes blank when it disappears.
    /// </summary>
    internal bool Sweepable { get; init; } = true;

    /// <summary>Why this folder is here, and what losing its contents costs.</summary>
    internal required string Why { get; init; }

    /// <summary>Said on the page when <see cref="Sweepable"/> is false.</summary>
    internal string? NotSweepableReason { get; init; }
}

/// <summary>
/// Where WhatsApp, Telegram and Signal put the files people send you.
///
/// A fixed list, the same way <see cref="CleanupCatalog"/> is a fixed list, and for
/// the same reason: the alternative is a search of the home directory for folders
/// that look like media dumps, and that is how a cleaner ends up deleting a
/// wedding album. Nothing outside the paths below can be reached, and every one of
/// them is a folder whose entire contents are files one named program put there.
///
/// Three things are deliberately absent:
///
///   * The Downloads folder itself. The Store build of WhatsApp saves straight into
///     <c>%USERPROFILE%\Downloads</c> with no subfolder of its own — its WebView2
///     profile says so in <c>savefile.default_directory</c>, which is where this
///     was read from. There is no way to tell a photo somebody sent from a tax
///     return downloaded five minutes earlier, so that build gets no rule at all
///     and the page explains why instead of offering something unsafe.
///   * Anything inside an app's own data store, as a rule target. Signal keeps
///     every attachment it has ever received in <c>attachments.noindex</c> and
///     WhatsApp's Store build keeps its media inside a WebView2 profile; both are
///     measured and shown, and both refuse to be swept.
///   * Any folder found by looking. The list is written down.
///
/// Evidence, on this machine, at the time of writing: the Store build of WhatsApp
/// was installed and its save folder read from its own settings; Telegram and
/// Signal were not installed, so their paths are from documentation and are marked
/// as such on the page.
/// </summary>
internal static class MessagingFolders
{
    /// <summary>
    /// Builds the list for this machine. Folders that do not exist are kept, not
    /// dropped: an app that is not installed is the normal case, and the page says
    /// "not on this machine" rather than silently showing a shorter list.
    /// </summary>
    internal static IReadOnlyList<MessagingFolder> Build()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var downloads = Downloads(profile);

        var list = new List<MessagingFolder>();

        // ---- Telegram ----

        // The one that actually fills up. Telegram auto-downloads photos and video
        // from every chat it is allowed to by default, and every one of them lands
        // here and stays. This folder is nothing but Telegram's copies: the app
        // writes it, nobody else does, and the file is still in the chat.
        Add(list, Combine(downloads, "Telegram Desktop"), new MessagingFolder
        {
            Key = "telegram-downloads",
            App = MessagingApp.Telegram,
            Label = "Telegram Desktop — downloads",
            Path = string.Empty,
            Evidence = PathEvidence.Documented,
            Why = "Where Telegram puts everything it downloads, including everything it " +
                  "downloads by itself. Each file is a second copy of something still in " +
                  "the chat, so removing one costs a re-download and nothing else.",
        });

        // The Store build cannot be told to use a different folder, so if it is
        // installed at all its files are in the same place as the installer's.
        Add(list, Combine(local, "Packages", "TelegramMessengerLLP.TelegramDesktop_t4vj0pshhgkwm",
                "LocalCache", "Roaming", "Telegram Desktop"), new MessagingFolder
        {
            Key = "telegram-store-cache",
            App = MessagingApp.Telegram,
            Label = "Telegram Desktop (from the Store) — app data",
            Path = string.Empty,
            Evidence = PathEvidence.Documented,
            Sweepable = false,
            NotSweepableReason =
                "This is Telegram's own data, not saved copies — the message database and " +
                "its media cache live here. Islet will measure it and will not touch it. " +
                "Telegram clears its own cache from Settings, Advanced, Storage usage.",
            Why = "The Store build's working data, shown because it is often the largest " +
                  "thing on this list and people looking for a missing hundred gigabytes " +
                  "deserve to find it.",
        });

        // ---- WhatsApp ----

        // The Electron build, which is the one that had a media folder of its own.
        // It mirrors the layout the phone uses, one subfolder per kind.
        Add(list, Combine(documents, "WhatsApp"), new MessagingFolder
        {
            Key = "whatsapp-documents",
            App = MessagingApp.WhatsApp,
            Label = "WhatsApp Desktop — saved media",
            Path = string.Empty,
            Evidence = PathEvidence.Documented,
            Why = "The media folder the older desktop build fills, laid out the way the " +
                  "phone lays it out: images, video, documents and voice notes in " +
                  "subfolders. Each file is a copy of something still in the chat.",
        });

        Add(list, Combine(downloads, "WhatsApp"), new MessagingFolder
        {
            Key = "whatsapp-downloads",
            App = MessagingApp.WhatsApp,
            Label = "WhatsApp — downloads folder",
            Path = string.Empty,
            Evidence = PathEvidence.Documented,
            Why = "A WhatsApp folder under Downloads, made by some builds and by the web " +
                  "app when a browser is set to sort downloads by site.",
        });

        Add(list, Combine(local, "Packages", "5319275A.WhatsAppDesktop_cv1g1gvanyjgm",
                "LocalCache", "EBWebView"), new MessagingFolder
        {
            Key = "whatsapp-store-cache",
            App = MessagingApp.WhatsApp,
            Label = "WhatsApp (from the Store) — app data",
            Path = string.Empty,
            Evidence = PathEvidence.Observed,
            Sweepable = false,
            NotSweepableReason =
                "This is WhatsApp's own browser profile, where it keeps the chat database " +
                "and the media it has cached. Deleting out of it does not free space for " +
                "long and can sign you out. Islet will measure it and will not touch it. " +
                "WhatsApp's own Settings, Storage and data clears it properly.",
            Why = "The Store build keeps everything inside itself rather than in a folder " +
                  "of saved copies, so this is where its space goes. Shown for that reason.",
        });

        // ---- Signal ----

        Add(list, Combine(roaming, "Signal", "attachments.noindex"), new MessagingFolder
        {
            Key = "signal-attachments",
            App = MessagingApp.Signal,
            Label = "Signal Desktop — attachment store",
            Path = string.Empty,
            Evidence = PathEvidence.Documented,
            Sweepable = false,
            NotSweepableReason =
                "These are not saved copies. Signal keeps the only copy of each received " +
                "attachment here, under a random name, and a message whose file goes " +
                "missing stays blank for ever — Signal cannot fetch it again. Islet will " +
                "measure it and will not touch it.",
            Why = "Signal has no downloads folder of its own; files are saved wherever you " +
                  "point the dialog. This is where its space actually goes, so it is shown " +
                  "and nothing more.",
        });

        return list;
    }

    /// <summary>The folders a rule may be attached to. Everything else is show-only.</summary>
    internal static IEnumerable<MessagingFolder> Sweepable(IEnumerable<MessagingFolder> folders) =>
        folders.Where(f => f.Sweepable);

    internal static string Name(MessagingApp app) => app switch
    {
        MessagingApp.WhatsApp => "WhatsApp",
        MessagingApp.Telegram => "Telegram",
        MessagingApp.Signal => "Signal",
        _ => "Unknown",
    };

    internal static string Describe(PathEvidence evidence) => evidence switch
    {
        PathEvidence.Observed => "seen on a real installation",
        PathEvidence.Configured => "read from the app's own settings",
        _ => "from documentation, not confirmed here",
    };

    /// <summary>
    /// Whether a path may appear on this list at all.
    ///
    /// This is deliberately <em>not</em> <see cref="Allowlist.IsSafeRoot"/>, and the
    /// difference is worth stating plainly rather than leaving for somebody to
    /// discover.
    ///
    /// <para>
    /// <see cref="Allowlist.IsSafeRoot"/> refuses Documents, Downloads, Pictures and
    /// the Desktop outright, at any depth, in either direction. That is exactly
    /// right for the cleanup page, because what the cleanup page does to a root is
    /// empty it, and no folder under Documents should ever be emptied by a tool.
    /// It is also fatal here, because the folders this feature exists for —
    /// <c>Downloads\Telegram Desktop</c>, <c>Documents\WhatsApp</c> — are precisely
    /// folders under Documents and Downloads. There is no version of this feature
    /// that respects that rule.
    /// </para>
    ///
    /// <para>
    /// So the rule is replaced rather than relaxed, and what replaces it is narrow
    /// in a different direction. This feature never empties a folder. It takes
    /// individual files, by name, from a fixed list of subfolders that one named
    /// application created and fills, under a rule the person set, after a preview
    /// that showed them every file, into the Recycle Bin. What this check adds on
    /// top of that:
    /// </para>
    ///
    /// <list type="bullet">
    ///   <item>The path must be inside this user's own profile. Not another
    ///   account's, not Program Files, not Windows.</item>
    ///   <item>It must never <em>be</em> one of the folders people keep things in,
    ///   nor an ancestor of one. <c>Documents\WhatsApp</c> passes; <c>Documents</c>
    ///   does not, and neither does <c>%USERPROFILE%</c>.</item>
    ///   <item>Four segments at the least, so a path built from an environment
    ///   variable that came back empty cannot land somewhere shallow.</item>
    ///   <item>Inside <c>Packages</c>, it must be at least two levels below the
    ///   package's own folder, so no rule can be aimed at the whole of a packaged
    ///   application's data, nor at the whole of its <c>LocalState</c> or
    ///   <c>LocalCache</c>. Both real entries sit deeper than that; the floor is
    ///   there for the entry somebody adds later.</item>
    /// </list>
    ///
    /// <para>
    /// And the list it admits from is fixed. Nothing here is discovered, inferred
    /// from a registry key, or read out of a file an application wrote. A path that
    /// passes this check still only reaches the page if it is one of the half-dozen
    /// written down in <see cref="Build"/>.
    /// </para>
    /// </summary>
    internal static bool IsAdmissible(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (Allowlist.HasDotDotSegment(path)) return false;
        if (!Path.IsPathFullyQualified(path)) return false;

        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed.Length == 0 || trimmed.EndsWith(':')) return false;

        // Four counting the drive: C:\Users\someone\Downloads is four, and that is
        // the shallowest thing on this list that is still refused below, so the
        // floor is only here to catch a path that was never meant to be built.
        if (Allowlist.DepthOf(trimmed) < 4) return false;

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(profile)) return false;
        if (!Allowlist.IsWithin(trimmed, profile)) return false;

        foreach (var folder in PlacesPeopleKeepThings(profile))
        {
            // Catches equality too: a folder is within itself. So this refuses both
            // "you named Documents" and "you named something Documents sits inside".
            if (Allowlist.IsWithin(folder, trimmed)) return false;
        }

        var packages = Path.Combine(profile, "AppData", "Local", "Packages");
        if (Allowlist.IsWithin(trimmed, packages)
            && Allowlist.DepthOf(trimmed) < Allowlist.DepthOf(packages) + 3)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// The folders a person's own things live in. None of them may be named, and
    /// none of them may have something named above it. Their contents are another
    /// matter — that is the whole list.
    /// </summary>
    private static IEnumerable<string> PlacesPeopleKeepThings(string profile)
    {
        yield return profile;

        foreach (var folder in new[]
        {
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.Desktop,
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic,
            Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.Favorites,
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.LocalApplicationData,
        })
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(path))
            {
                yield return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }

        // Downloads has no member of its own, and the rest are where somebody's work
        // or somebody's code lives.
        foreach (var name in new[]
        {
            "Downloads", "OneDrive", "Documents", "Desktop", "Pictures", "Videos", "Music",
            "Source", "source", "Projects", "projects", "repos", "git", "dev", "Dev",
        })
        {
            yield return Path.Combine(profile, name);
        }

        yield return Path.Combine(profile, "AppData");
        yield return Path.Combine(profile, "AppData", "LocalLow");
        yield return Path.Combine(profile, "AppData", "Local", "Packages");
    }

    /// <summary>
    /// Adds a folder with its path filled in, if the path clears
    /// <see cref="IsAdmissible"/>.
    ///
    /// A null or shallow path is dropped rather than carried as a broken row. The
    /// case that matters is <c>Path.Combine</c> on an environment variable that
    /// came back empty, which yields a relative path that resolves against the
    /// working directory — somewhere this feature has no business being.
    /// </summary>
    private static void Add(List<MessagingFolder> list, string? path, MessagingFolder template)
    {
        if (!IsAdmissible(path)) return;

        list.Add(new MessagingFolder
        {
            Key = template.Key,
            App = template.App,
            Label = template.Label,
            Path = path!,
            Evidence = template.Evidence,
            Sweepable = template.Sweepable,
            Why = template.Why,
            NotSweepableReason = template.NotSweepableReason,
        });
    }

    /// <summary>
    /// The Downloads folder. <see cref="Environment.SpecialFolder"/> has no entry
    /// for it — it is a known folder, not a shell folder — so this asks the shell
    /// and falls back to the conventional place under the profile.
    /// </summary>
    private static string? Downloads(string profile)
    {
        try
        {
            var known = Environment.GetEnvironmentVariable("USERPROFILE");
            if (!string.IsNullOrWhiteSpace(known))
            {
                var guess = Path.Combine(known, "Downloads");
                if (Directory.Exists(guess)) return guess;
            }
        }
        catch (ArgumentException) { }

        return Combine(profile, "Downloads");
    }

    private static string? Combine(string? first, params string[] rest)
    {
        if (string.IsNullOrWhiteSpace(first)) return null;

        var path = first;
        foreach (var part in rest)
        {
            if (string.IsNullOrWhiteSpace(part)) return null;
            path = Path.Combine(path, part);
        }

        return path;
    }
}
