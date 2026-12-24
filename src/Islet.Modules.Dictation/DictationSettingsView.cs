// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Dictation.Worker;
using Islet.Shared;

namespace Islet.Modules.Dictation;

/// <summary>The engine, the shortcut, the language, and what happens to what is said.</summary>
internal sealed class DictationSettingsView : UserControl
{
    private readonly DictationModule _module;
    private readonly TextBlock _state = Look.Text("", "Ink");
    private readonly TextBlock _trouble = Look.Text("", "Warn");
    private readonly TextBlock _how = Look.Text("", "InkSoft");
    private readonly ProgressBar _bar;
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Md, 0, 0) };
    private readonly Button _download;
    private readonly Button _stop;
    private readonly Button _remove;
    private readonly Button _sure;
    private readonly Button _keep;
    private bool _asking;

    /// <summary>Whether Microsoft's runtime is there, and whether this connection is paid for by the megabyte. Replaced by the checks.</summary>
    internal static Func<bool> HasRuntime { get; set; } = static () =>
        Array.TrueForAll(Engine.RuntimeFiles, f => File.Exists(Path.Combine(Environment.SystemDirectory, f)));

    internal static Func<bool> IsMetered { get; set; } = MeteredConnection.IsMetered;

    internal DictationSettingsView(DictationModule module)
    {
        _module = module;
        var options = module.Options;
        var page = new StackPanel();
        Content = page;

        var engine = Look.Card(page, "SPEECH ENGINE");
        engine.Children.Add(_state);
        _bar = new ProgressBar { Height = 6, Maximum = module.Store.DownloadSize, Margin = new Thickness(0, Space.Md, 0, 0), BorderThickness = new Thickness(0) };
        _bar.SetResourceReference(BackgroundProperty, "Sunken");
        _bar.SetResourceReference(ForegroundProperty, "Accent");
        AutomationProperties.SetName(_bar, "Download of the speech engine");
        engine.Children.Add(_bar);
        _trouble.Margin = new Thickness(0, Space.Sm, 0, 0);
        engine.Children.Add(_trouble);

        _download = Look.Button("", "Download the speech engine and the model", () => _ = module.Store.DownloadAsync(), primary: true);
        _stop = Look.Button("Stop", "Stop the download", module.Store.StopDownload);
        _remove = Look.Button("Remove", "Remove the speech engine and the model", () => Ask(true));
        _sure = Look.Button("Remove it", "Yes, remove the speech engine and the model", () =>
        {
            _asking = false;
            module.RemoveEngine();
            Refresh();
        }, primary: true);
        _keep = Look.Button("Keep it", "Keep the speech engine and the model", () => Ask(false));
        foreach (var button in (Button[])[_download, _stop, _remove, _sure, _keep]) _buttons.Children.Add(button);
        engine.Children.Add(_buttons);

        // Always there, not only before the download: it is also the answer to "what is this file?"
        var store = module.Store;
        engine.Children.Add(Look.Hint(
            $"The engine is transcribe.cpp 0.6.0: {Megabytes(store.Engine.Size)} from {store.Engine.Url.Host}, MIT licence. The model is " +
            $"Nemotron 3.5 ASR by NVIDIA: {Megabytes(store.Model.Size)} from {store.Model.Url.Host}, OpenMDW 1.1 licence, which lets anybody " +
            "use it for anything. Both sites pass the request on to their own download servers. They see your internet address, as " +
            "every site does, and are told nothing else. Islet keeps the files only if they match the checksums written in its own code."));

        var how = Look.Card(page, "HOW TO DICTATE");
        how.Children.Add(_how);
        how.Children.Add(Look.Hint(
            "Hold the shortcut while you speak and let go, or press it once to start and once more to finish. Escape cancels. A small " +
            "window in the corner is there for as long as the microphone is on. After five minutes Islet finishes by itself."));
        how.Children.Add(Look.Hint(
            "The text goes into the window that was in front when you started. If that window has closed, the text is kept in the corner " +
            "for you to copy. Islet does not type into a password box when Windows can tell that it is one, and some programs do not say."));

        var words = Look.Card(page, "WORDS");
        words.Children.Add(Look.Labelled("Language", Look.Choice("Language you speak", DictationOptions.Languages, options.Language, DictationOptions.Describe, language =>
        {
            options.Language = language;
            options.Save();
        })));
        words.Children.Add(Look.Hint(
            "Working it out is right for most people, also for somebody who changes language between sentences. Choose one if short " +
            "sentences come out in the wrong language. English and Hindi were tried for Islet; for the others there is only the word of the model's maker."));
        words.Children.Add(Look.Tick("Put a space after the text", options.SpaceAfter, on =>
        {
            options.SpaceAfter = on;
            options.Save();
        }));

        var after = Look.Card(page, "WHAT HAPPENS TO WHAT YOU SAY");
        after.Children.Add(Look.Hint(
            "It stays in this computer's memory until it is text, and is then forgotten. It is never sent anywhere and never written to a " +
            "file. The text is not in Islet's log, its clipboard history or its backups. The last one can be copied for ten minutes, and " +
            "is then forgotten too."));
        after.Children.Add(Look.Hint(
            "The engine runs in a separate process, Islet.Dictation, which uses up to a gigabyte of memory while it works and is gone twenty " +
            "seconds after your last sentence."));

        Loaded += (_, _) =>
        {
            module.Changed += Refresh;
            module.Store.Changed += FromAnywhere;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            module.Changed -= Refresh;
            module.Store.Changed -= FromAnywhere;
        };
        Refresh();
    }

    private void FromAnywhere() => Dispatcher.BeginInvoke(Refresh);

    private void Ask(bool asking)
    {
        _asking = asking;
        Refresh();
        (asking ? _keep : _remove).Focus();
    }

    internal void Refresh()
    {
        var store = _module.Store;
        var (ready, downloading) = (store.IsReady, store.IsDownloading);
        if (!ready) _asking = false;

        var total = Megabytes(store.DownloadSize);
        _state.Text = _asking ? $"Remove the engine and the model, and get {total} back? Dictation needs them, and would have to download them again."
            : ready ? "The speech engine is on this computer, and works without the internet."
            : downloading ? store.Downloaded >= store.DownloadSize ? "Checking what came" : $"Downloading: {Megabytes(store.Downloaded)} of {total}"
            : store.HasPart ? $"Part of the download is here. Going on brings the rest of the {total}."
            : $"Dictation needs a speech engine and a model, {total} together, and neither comes with Islet. Nothing is downloaded until you press the button.";

        _bar.Visibility = Show(downloading);
        _bar.Value = store.Downloaded;

        Look.Say(_trouble, store.Problem != StoreProblem.None ? Explain(store.Problem)
            : !HasRuntime() ? "The engine also needs Microsoft's Visual C++ runtime (x64), which is not on this computer. Microsoft offers it as a free download, and Islet does not install it."
            : !ready && !downloading && IsMetered() ? "Windows says that this connection is paid for by the megabyte."
            : null);

        _download.Content = store.HasPart ? "Go on" : $"Download {total}";
        _download.Visibility = Show(!ready && !downloading);
        _stop.Visibility = Show(downloading);
        _remove.Visibility = Show(!downloading && !_asking && store.HasAnything);
        _sure.Visibility = _keep.Visibility = Show(_asking);

        var key = DictationModule.Chosen();
        _how.Text = _module.Dictation is null ? "Dictation is switched off. Switch it on at the top of this page to use it."
            : key.IsEmpty ? "There is no shortcut yet. Choose one on the Shortcuts page, or start from the command palette: \"Start dictating\"."
            : $"The shortcut is {key}. It can be changed on the Shortcuts page.";
    }

    private static Visibility Show(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>As the two sites count them, a million bytes each.</summary>
    internal static string Megabytes(long bytes) => (bytes / 1e6).ToString("0", CultureInfo.CurrentCulture) + " MB";

    private static string Explain(StoreProblem problem) => problem switch
    {
        StoreProblem.Interrupted => "The connection was lost, or the site did not answer. What came so far is kept, and the button goes on from there.",
        StoreProblem.Wrong => "What came is not the file that Islet knows, so it was deleted. Trying again may help. If it does not, a newer Islet may be needed.",
        StoreProblem.NoRoom => "There is not enough free space on this disk.",
        StoreProblem.InUse => "Some of it could not be removed, because another program has it open.",
        _ => "It could not be written to the disk.",
    };
}
