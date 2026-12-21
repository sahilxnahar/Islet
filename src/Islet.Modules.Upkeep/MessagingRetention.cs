// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Upkeep;

/// <summary>
/// What a file is, as far as its name can say. Video is its own kind because video
/// is nearly all of the weight: a year of forwarded clips is tens of gigabytes and
/// a year of photographs is a few hundred megabytes, so a rule that can say
/// "video only" is the rule most people actually want.
/// </summary>
internal enum MediaKind
{
    Other = 0,
    Image = 1,
    Video = 2,
    Audio = 3,
    Document = 4,
}

/// <summary>Why a file a rule matched was not removed after all.</summary>
internal enum SkipReason
{
    None = 0,

    /// <summary>It is a link. Nothing here follows one, and nothing here deletes one.</summary>
    Reparse = 1,

    /// <summary>Resolving it led outside the folder being swept.</summary>
    Escapes = 2,

    /// <summary>Marked read-only. Somebody set that bit on purpose.</summary>
    ReadOnly = 3,

    /// <summary>Hidden or system. Not a thing a chat app saves.</summary>
    Hidden = 4,

    /// <summary>Its name is not the shape this app gives the files it saves.</summary>
    NotReceived = 5,

    /// <summary>The shell would not take it — in use, or gone, or refused.</summary>
    Refused = 6,

    /// <summary>Still there after the shell said it had gone.</summary>
    StillThere = 7,
}

/// <summary>One file found in a messaging folder.</summary>
/// <param name="Path">Its full path as found, before any link resolution.</param>
/// <param name="Bytes">Its size.</param>
/// <param name="Stamp">
/// The newer of its write and creation times. The newer of the two on purpose: a
/// file copied in keeps an old write time, and taking the older of the two would
/// make something that arrived this morning look like it had been there a year.
/// Erring towards "younger" errs towards keeping it.
/// </param>
/// <param name="Kind">What its extension says it is.</param>
/// <param name="Attributes">As found, so the rule can refuse what it should refuse.</param>
internal readonly record struct MessagingFile(
    string Path,
    long Bytes,
    DateTime Stamp,
    MediaKind Kind,
    FileAttributes Attributes)
{
    /// <summary>
    /// How many whole days old, against <paramref name="now"/>. Negative for a file
    /// dated in the future, which is not a curiosity — an unset camera clock, a
    /// daylight-saving edge, or a machine whose time was wrong when the file landed
    /// all produce one, and a rule that treated a negative age as enormous would
    /// delete the newest thing in the folder first.
    /// </summary>
    internal double AgeDays(DateTime now) => (now - Stamp).TotalDays;

    internal bool IsFutureDated(DateTime now) => Stamp > now;
}

/// <summary>
/// A retention rule: remove received files of these kinds, older than this many
/// days, from one folder.
///
/// Off until switched on, one folder at a time, and never applied by anything but
/// a button press after a preview that names every file. There is no schedule in
/// this module and this did not add one.
/// </summary>
internal sealed class RetentionRule
{
    /// <summary>Matches <see cref="MessagingFolder.Key"/>.</summary>
    internal required string FolderKey { get; init; }

    /// <summary>
    /// Off on arrival, off after an upgrade, and off for a folder that appears on
    /// the list for the first time. A rule that deletes files does not get to
    /// default to on.
    /// </summary>
    internal bool Enabled { get; set; }

    /// <summary>
    /// Days. A file must be strictly older than this to match — see
    /// <see cref="Matches"/> for what that means at the boundary, which is the
    /// thing everybody gets wrong.
    /// </summary>
    internal int OlderThanDays { get; set; } = 30;

    /// <summary>
    /// The kinds this rule takes. Empty means it takes nothing, which is what a
    /// half-configured rule should do.
    /// </summary>
    internal HashSet<MediaKind> Kinds { get; init; } = [];

    /// <summary>The smallest sensible retention. Anything less is a rule that deletes today's files.</summary>
    internal const int MinimumDays = 7;

    /// <summary>
    /// Whether this rule takes <paramref name="file"/>, as of <paramref name="now"/>.
    ///
    /// The boundary: a file exactly <see cref="OlderThanDays"/> days old is
    /// <em>kept</em>. "Older than 30 days" means older than, not thirty or more —
    /// so at a retention of 30 days a file whose stamp is exactly thirty days ago
    /// to the second survives, and one a second older than that does not. The
    /// comparison is strictly greater than for that reason, and there is a check
    /// that nails it down on both sides because it is the single thing in this file
    /// most likely to be quietly changed to >= by somebody tidying up.
    ///
    /// This says nothing about whether the file may be removed — only whether the
    /// rule is interested in it. Links, read-only files, hidden files and files
    /// that do not look like the app saved them are refused separately, in
    /// <see cref="RetentionPlan"/>, so that the page can say how many were left
    /// alone and why rather than them simply not appearing.
    /// </summary>
    internal bool Matches(MessagingFile file, DateTime now)
    {
        if (!Enabled) return false;
        if (Kinds.Count == 0) return false;
        if (OlderThanDays < MinimumDays) return false;
        if (!Kinds.Contains(file.Kind)) return false;

        // A file dated in the future has a negative age and fails this outright,
        // which is the answer we want: we do not know when it arrived, so we do not
        // touch it.
        return file.AgeDays(now) > OlderThanDays;
    }
}

/// <summary>
/// What a rule would do to one folder: the files it takes, the files it wanted but
/// may not have, and the bytes each of those adds up to.
/// </summary>
internal sealed class RetentionPlan
{
    internal required MessagingFolder Folder { get; init; }

    /// <summary>Files the rule matched and nothing refused. These are what the button removes.</summary>
    internal List<MessagingFile> Removing { get; } = [];

    /// <summary>Files the rule matched but something refused, with the reason.</summary>
    internal List<(MessagingFile File, SkipReason Reason)> Skipping { get; } = [];

    internal long BytesRemoving => Removing.Sum(f => f.Bytes);

    internal long BytesSkipping => Skipping.Sum(s => s.File.Bytes);

    internal bool IsEmpty => Removing.Count == 0;
}

/// <summary>
/// Turning a rule and a folder's contents into a plan, and the refusals that stand
/// between a match and a deletion.
///
/// Every refusal here is a file that the rule said yes to and this said no to. They
/// are listed on the page with their reason, because a file that silently fails to
/// appear in either column is how "it reported success and the file is still there"
/// happens.
/// </summary>
internal static class Retention
{
    private static readonly string[] VideoExtensions =
    [
        ".mp4", ".m4v", ".mkv", ".mov", ".avi", ".webm", ".3gp", ".3g2",
        ".wmv", ".flv", ".mpg", ".mpeg", ".ts", ".mts", ".m2ts",
    ];

    private static readonly string[] ImageExtensions =
    [
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".heic", ".heif",
        ".avif", ".tif", ".tiff", ".jfif",
    ];

    private static readonly string[] AudioExtensions =
    [
        ".opus", ".ogg", ".oga", ".m4a", ".mp3", ".aac", ".wav", ".amr",
        ".flac", ".wma",
    ];

    private static readonly string[] DocumentExtensions =
    [
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt",
        ".rtf", ".csv", ".odt", ".ods", ".odp", ".epub", ".zip", ".rar",
        ".7z", ".tar", ".gz", ".apk", ".vcf", ".ics",
    ];

    /// <summary>The prefixes WhatsApp puts on the files it saves, as the phone does.</summary>
    private static readonly string[] WhatsAppPrefixes =
        ["IMG-", "VID-", "AUD-", "DOC-", "PTT-", "STK-", "GIF-"];

    /// <summary>What a file's extension says it is. Name only; nothing here opens a file.</summary>
    internal static MediaKind KindOf(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return MediaKind.Other;

        string extension;
        try { extension = Path.GetExtension(path); }
        catch (ArgumentException) { return MediaKind.Other; }

        if (string.IsNullOrEmpty(extension)) return MediaKind.Other;

        extension = extension.ToLowerInvariant();

        if (Array.IndexOf(VideoExtensions, extension) >= 0) return MediaKind.Video;
        if (Array.IndexOf(ImageExtensions, extension) >= 0) return MediaKind.Image;
        if (Array.IndexOf(AudioExtensions, extension) >= 0) return MediaKind.Audio;
        if (Array.IndexOf(DocumentExtensions, extension) >= 0) return MediaKind.Document;

        return MediaKind.Other;
    }

    internal static string Describe(MediaKind kind) => kind switch
    {
        MediaKind.Image => "photos",
        MediaKind.Video => "video",
        MediaKind.Audio => "audio and voice notes",
        MediaKind.Document => "documents",
        _ => "everything else",
    };

    /// <summary>
    /// Whether a name has the shape the app gives files it saved for you.
    ///
    /// WhatsApp names everything it writes after the pattern the phone uses —
    /// <c>IMG-20240115-WA0007.jpg</c>, <c>VID-…-WA…</c>, <c>PTT-…</c>, <c>STK-…</c>
    /// — so a file in that folder without the marker was put there by a person, and
    /// a person's file is not this feature's business. That is a real protection
    /// and it is used where it exists.
    ///
    /// Telegram has no such marker: it saves under the sender's own filename, so
    /// <c>budget.xlsx</c> that arrived in a chat and <c>budget.xlsx</c> that was
    /// dragged in are the same string. Rather than invent a test that would be
    /// wrong half the time, folders without a marker return true here and the page
    /// says in so many words that it cannot tell the two apart and that the folder
    /// should hold nothing but the app's own downloads.
    /// </summary>
    internal static bool LooksReceived(MessagingFolder folder, string path)
    {
        ArgumentNullException.ThrowIfNull(folder);

        if (folder.App != MessagingApp.WhatsApp) return true;

        string name;
        try { name = Path.GetFileNameWithoutExtension(path) ?? string.Empty; }
        catch (ArgumentException) { return false; }

        if (name.Length == 0) return false;

        // The marker, as WhatsApp writes it: a prefix saying what kind of thing it
        // is, and -WA followed by a counter. Checked case-insensitively because the
        // web app and the desktop app have not always agreed on the case.
        if (name.Contains("-WA", StringComparison.OrdinalIgnoreCase)) return true;

        foreach (var prefix in WhatsAppPrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>
    /// Builds the plan for one folder.
    ///
    /// <paramref name="root"/> is the folder's path already resolved through every
    /// link along it, and every file's own resolved path must still be inside it.
    /// That is the check that stops a symlink in a downloads folder pointing at
    /// somebody's photo library from being swept as though it were a forwarded
    /// clip: the link itself is refused for being a link, and anything whose
    /// resolution lands elsewhere is refused for leaving.
    /// </summary>
    internal static RetentionPlan Plan(
        MessagingFolder folder,
        string root,
        IEnumerable<MessagingFile> files,
        RetentionRule? rule,
        DateTime now)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(files);

        var plan = new RetentionPlan { Folder = folder };

        // A folder that is the app's own store never has a plan, whatever the
        // settings file says. This is the second of the two locks on that door; the
        // first is that the page will not offer a rule for one.
        if (!folder.Sweepable) return plan;
        if (rule is null || !rule.Enabled) return plan;

        foreach (var file in files)
        {
            if (!rule.Matches(file, now)) continue;

            var refusal = Refuse(folder, root, file);
            if (refusal != SkipReason.None)
            {
                plan.Skipping.Add((file, refusal));
                continue;
            }

            plan.Removing.Add(file);
        }

        return plan;
    }

    /// <summary>
    /// Why this file may not be removed, or <see cref="SkipReason.None"/>.
    ///
    /// Order matters a little: the link checks come first, because they are the
    /// ones where being wrong destroys something outside the folder.
    /// </summary>
    internal static SkipReason Refuse(MessagingFolder folder, string root, MessagingFile file)
    {
        ArgumentNullException.ThrowIfNull(folder);

        if ((file.Attributes & FileAttributes.ReparsePoint) != 0) return SkipReason.Reparse;

        // Resolved, then compared. Both sides resolved: comparing a resolved file
        // against an unresolved root is how a junctioned profile folder turns a
        // correct check into one that refuses everything or allows everything,
        // depending on which way round the link goes.
        var resolved = Allowlist.Resolve(file.Path);
        if (resolved is null) return SkipReason.Escapes;
        if (string.IsNullOrEmpty(root) || !Allowlist.IsWithin(resolved, root)) return SkipReason.Escapes;

        if ((file.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return SkipReason.Hidden;

        // Read-only is somebody saying "not this one". Clearing the bit to delete
        // the file anyway is a cleaner deciding it knows better, and the Recycle
        // Bin would take it quite happily, which is exactly why this has to be a
        // deliberate refusal rather than left to the shell.
        if ((file.Attributes & FileAttributes.ReadOnly) != 0) return SkipReason.ReadOnly;

        if (!LooksReceived(folder, file.Path)) return SkipReason.NotReceived;

        return SkipReason.None;
    }

    internal static string Describe(SkipReason reason) => reason switch
    {
        SkipReason.Reparse => "it is a shortcut to somewhere else",
        SkipReason.Escapes => "it leads outside this folder",
        SkipReason.ReadOnly => "it is marked read-only",
        SkipReason.Hidden => "it is hidden",
        SkipReason.NotReceived => "it does not look like a file the app saved",
        SkipReason.Refused => "something has it open, or Windows would not take it",
        SkipReason.StillThere => "Windows reported it gone and it is still there",
        _ => "no reason",
    };
}
