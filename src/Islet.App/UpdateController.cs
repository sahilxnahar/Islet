// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Threading;
using Islet.Core;

namespace Islet.App;

/// <summary>Where an update has got to. The settings card is a rendering of this and nothing else.</summary>
internal enum UpdateState
{
    Idle,
    Checking,
    Available,
    Downloading,
    Ready,
    UpToDate,
    Unavailable,
    Failed,
}

/// <summary>
/// The one place that knows what the update is doing.
///
/// <para>
/// There are three ways into the update path — the settings card, the tray menu, and
/// the once-a-day background check — and they must not be able to disagree about what
/// is going on. Two downloads of the same 200 MB zip because the user pressed the
/// button while a balloon's menu item was also running would be bad; two of them
/// writing into the same staging folder would be worse. So the state lives here, every
/// entry point goes through it, and <see cref="Changed"/> is how the views find out.
/// </para>
/// <para>
/// Everything here runs on the UI thread. That is not laziness: the work it does is a
/// handful of awaits around network and disk, and keeping it single-threaded means the
/// guard against two downloads at once is a field read rather than a lock.
/// </para>
/// </summary>
internal sealed class UpdateController : IDisposable
{
    private readonly Settings _settings;
    private CancellationTokenSource? _work;

    public UpdateController(Settings settings)
    {
        _settings = settings;
        Site = UpdateSite.Detect();
        Log.Write($"Update path: {Site.Kind} ({Site.Directory})");
    }

    /// <summary>Raised whenever anything a view shows has changed. Always on the UI thread.</summary>
    public event EventHandler? Changed;

    public UpdateState State { get; private set; } = UpdateState.Idle;

    /// <summary>How this copy got here, and so which of the two downloads applies.</summary>
    public InstallSite Site { get; }

    /// <summary>The release found, once there is one.</summary>
    public UpdateInfo? Found { get; private set; }

    /// <summary>The verified, unpacked update waiting for Islet to close.</summary>
    public StagedUpdate? Staged { get; private set; }

    /// <summary>A line of prose for the card: what happened, or what is happening.</summary>
    public string Status { get; private set; } = "";

    /// <summary>0 to 100 while downloading, null otherwise.</summary>
    public int? Percent { get; private set; }

    /// <summary>
    /// What the last update attempt did, read once at startup from the settings file
    /// and shown on the card until something else replaces it. Empty when the last
    /// start was an ordinary one.
    /// </summary>
    public string LastOutcome { get; private set; } = "";

    public bool Busy => State is UpdateState.Checking or UpdateState.Downloading;

    /// <summary>True when a release has been found and the user has not skipped it.</summary>
    public bool HasOffer => Found is not null && !IsSkipped(Found);

    /// <summary>
    /// Reads the note the previous run left, says what became of it, and clears it.
    ///
    /// <para>
    /// Called once, at startup. This is how a user finds out that the update they
    /// asked for last night did not take: the swap helper rolled back hours ago and
    /// wrote its reasons to update.log, but nothing would have told them unless they
    /// went looking at the version number.
    /// </para>
    /// </summary>
    public void ReadLastOutcome()
    {
        var pending = _settings.PendingUpdateVersion;
        if (string.IsNullOrWhiteSpace(pending)) return;

        _settings.PendingUpdateVersion = string.Empty;
        _settings.Save();

        if (Updater.TryParseTag(pending, out var wanted) && wanted == Updater.Current)
        {
            LastOutcome = $"Updated to {Updater.Current.ToString(3)}.";
            Log.Write($"Update to {Updater.Current.ToString(3)} completed.");
            return;
        }

        LastOutcome =
            $"The update to {pending} did not finish — Islet is still {Updater.Current.ToString(3)}. " +
            $"What happened is in {UpdateApply.HelperLog}.";
        Log.Write($"Update to {pending} did not complete; still on {Updater.Current.ToString(3)}.");
    }

    /// <summary>
    /// Asks whether a newer release exists.
    /// </summary>
    /// <param name="userAsked">
    /// True when a button was pressed. A skipped version is offered again, because
    /// asking is as clear a way of unskipping as there is; the background check does
    /// not do that.
    /// </param>
    public async Task CheckAsync(bool userAsked, CancellationToken cancellationToken = default)
    {
        if (Busy) return;

        Set(UpdateState.Checking, "Asking GitHub whether there is a newer version…");

        var result = await Updater.CheckAsync(cancellationToken).ConfigureAwait(true);

        switch (result.Outcome)
        {
            case UpdateOutcome.Available when result.Update is { } update:
                Found = update;

                if (!userAsked && IsSkipped(update))
                {
                    Set(UpdateState.Idle, "");
                    return;
                }

                if (userAsked && IsSkipped(update))
                {
                    _settings.SkippedUpdateVersion = string.Empty;
                    _settings.Save();
                }

                Set(UpdateState.Available, Offer(update));
                break;

            case UpdateOutcome.UpToDate:
                Found = null;
                Set(UpdateState.UpToDate, $"Islet {Updater.Current.ToString(3)} is the latest version.");
                break;

            case UpdateOutcome.NotConfigured:
                Set(UpdateState.Unavailable,
                    "Islet has no published releases yet, so there is nothing to check against.");
                break;

            default:
                // Deliberately not "you are up to date". Nothing was checked.
                Set(UpdateState.Unavailable,
                    "Could not reach GitHub to check for updates. Nothing has changed.");
                break;
        }
    }

    private string Offer(UpdateInfo update)
    {
        var heading = $"Islet {update.Version.ToString(3)} is available. You have {Updater.Current.ToString(3)}.";

        return Site.Kind == InstallKind.Unknown
            ? heading + " " + Site.Reason
            : heading;
    }

    /// <summary>
    /// Downloads, checks and unpacks, leaving the update ready to go in on the next
    /// restart. Nothing on disk outside the staging folder changes here.
    /// </summary>
    public async Task DownloadAsync()
    {
        if (Busy || Found is not { } update) return;

        if (Site.Kind == InstallKind.Unknown)
        {
            Shell.Open(update.PageUrl);
            return;
        }

        _work?.Dispose();
        _work = new CancellationTokenSource();

        Set(UpdateState.Downloading, "Starting…", 0);

        var progress = new Progress<UpdateStage>(stage =>
        {
            Status = stage.Text;
            Percent = stage.Percent;
            Changed?.Invoke(this, EventArgs.Empty);
        });

        try
        {
            var staged = await UpdateApply
                .PrepareAsync(Site, update, progress, _work.Token)
                .ConfigureAwait(true);

            if (staged is null)
            {
                Set(UpdateState.Failed,
                    "The update could not be downloaded, or it did not match its published checksum. " +
                    $"Nothing has been changed. The log has the details: {Log.FilePath}");
                return;
            }

            Staged = staged;
            Set(UpdateState.Ready,
                $"Islet {update.Version.ToString(3)} is ready. It goes in when Islet restarts.");
        }
        catch (OperationCanceledException)
        {
            Set(UpdateState.Available, Offer(update));
        }
        catch (Exception ex)
        {
            Log.Write($"Update failed: {ex}");
            Set(UpdateState.Failed, $"The update failed: {ex.Message}. Nothing has been changed.");
        }
    }

    public void Cancel() => _work?.Cancel();

    /// <summary>
    /// Restarts Islet so the staged update can be put in place. The work itself
    /// happens in <c>App.OnExit</c>, after the tray icon and every module have gone;
    /// see <see cref="UpdateApply"/> for why that ordering is the whole design.
    /// </summary>
    public void RestartNow()
    {
        if (Staged is not { } staged) return;

        // Written before the restart rather than after, because after there may not be
        // an Islet to write it. The next start reads it and says what became of it.
        _settings.PendingUpdateVersion = staged.Version.ToString(3);
        _settings.Save();

        Application.Current.Shutdown();
    }

    /// <summary>Refuses this version, for good, until a newer one turns up.</summary>
    public void Skip()
    {
        if (Found is not { } update) return;

        _settings.SkippedUpdateVersion = update.Version.ToString(3);
        _settings.Save();

        Log.Write($"Update {update.Version.ToString(3)} skipped.");
        Set(UpdateState.Idle, $"Islet {update.Version.ToString(3)} will not be offered again.");
    }

    private bool IsSkipped(UpdateInfo update) =>
        !string.IsNullOrWhiteSpace(_settings.SkippedUpdateVersion) &&
        Updater.TryParseTag(_settings.SkippedUpdateVersion, out var skipped) &&
        skipped >= Updater.Normalise(update.Version);

    private void Set(UpdateState state, string status, int? percent = null)
    {
        State = state;
        Status = status;
        Percent = percent;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _work?.Cancel();
        _work?.Dispose();
    }
}
