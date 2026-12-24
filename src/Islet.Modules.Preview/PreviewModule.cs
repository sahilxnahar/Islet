// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Preview;

/// <summary>
/// Space on a file in File Explorer or on the desktop shows what is in it.
///
/// Off by default: it listens to the keyboard. Off, it is this object and nothing else. On, it is a
/// keyboard hook on a thread of its own. Everything else exists while a preview is open.
/// </summary>
public sealed class PreviewModule : IConfigurableModule, IOffersCommands, IDisposable
{
    private const string ShowId = "preview.show";

    private Previewer? _previewer;
    private KeyHook? _keys;
    private PreviewOptions? _options;

    public string Id => "preview";

    public string Name => Tr("Quick preview");

    public string Description => Tr("Press Space on a file in File Explorer to see what is in it without opening it.");

    public bool EnabledByDefault => false;

    internal ISelection Selection { get => field ??= new ExplorerSelection(); init; }

    internal IOpener Opener { get => field ??= new Opener(); init; }

    internal PreviewOptions Options => _options ??= PreviewOptions.Load();

    /// <summary>Null while the module is off.</summary>
    internal Previewer? Previewer => _previewer;

    internal KeyHook? Keys => _keys;

    /// <summary>Windows would not let Islet hear the keyboard.</summary>
    internal bool KeysRefused { get; private set; }

    public void Start()
    {
        if (_previewer is not null) return;

        _previewer = new Previewer(Selection, Opener);
        _previewer.OpenChanged += TellKeys;
        SetKeys();

        // No keys to begin with: Ctrl+Space, the one people would look for, is Peek's in PowerToys.
        ShortcutRegistry.Shared.Add(new ShortcutAction(ShowId, Name, Tr("Preview the selected file, or go to the preview that is open"), default), () => ShowFrom(Where.GetForegroundWindow()));
    }

    public void Stop()
    {
        if (_previewer is null) return;

        ShortcutRegistry.Shared.Remove(ShowId);
        _keys?.Dispose();
        _keys = null;
        _previewer.OpenChanged -= TellKeys;
        _previewer.Dispose();
        _previewer = null;
        Player.LetThemFinish();
    }

    public void Dispose() => Stop();

    public object CreateSettingsView() => new PreviewSettingsView(this);

    /// <summary>
    /// Programs that are running and can show files on Space as well, or null. All of them would
    /// answer, one window on top of the other. Asked when the page is opened, and nothing is done about it.
    /// </summary>
    internal static string? OtherPreview(Func<string, bool>? isRunning = null)
    {
        isRunning ??= static name =>
        {
            var found = System.Diagnostics.Process.GetProcessesByName(name);
            foreach (var one in found) one.Dispose();
            return found.Length > 0;
        };

        // Not translated: names of programs.
        string[] running = [.. new[] { ("PowerToys.Peek.UI", "PowerToys Peek"), ("QuickLook", "QuickLook"), ("Seer", "Seer") }.Where(p => isRunning(p.Item1)).Select(static p => p.Item2)];
        return running.Length > 0 ? string.Join(", ", running) : null;
    }

    internal void UseSpace(bool on)
    {
        Options.UseSpace = on;
        Options.Save();
        SetKeys();
    }

    private void SetKeys()
    {
        var wanted = _previewer is not null && Options.UseSpace;
        if (wanted == _keys is not null) return;

        _keys?.Dispose();
        _keys = null;
        KeysRefused = false;
        if (!wanted) return;

        try
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            _keys = new KeyHook((act, list) => dispatcher.BeginInvoke(DispatcherPriority.Send, () => Heard(act, list)));
            TellKeys();
        }
        catch (InvalidOperationException ex)
        {
            // The shortcut and the palette still work, and the page says what does not.
            KeysRefused = true;
            Log.Write("preview: " + ex.Message);
        }
    }

    private void TellKeys()
    {
        if (_keys is not null) _keys.PreviewIsOpen = _previewer?.IsOpen == true;
    }

    private void Heard(KeyAct act, FileList list)
    {
        if (_previewer is not { } previewer) return;
        switch (act)
        {
            case KeyAct.Show: previewer.Show(list); break;
            case KeyAct.Close: previewer.Close(); break;
            case KeyAct.Follow: previewer.Follow(); break;
        }
    }

    /// <summary>The shortcut and the palette. Both have been given the right to bring a window to the front, so the preview takes the keyboard.</summary>
    /// <returns>Why nothing will happen, or null.</returns>
    private string? ShowFrom(IntPtr window)
    {
        if (_previewer is not { } previewer) return null;
        if (previewer.IsOpen)
        {
            previewer.TakeKeyboardOrClose();
            return null;
        }

        if (window == IntPtr.Zero || !Where.IsExplorer(window)) return Tr("Select a file in File Explorer first.");
        var list = Where.In(window);
        if (!list.IsKnown) return Tr("Select a file in File Explorer first.");
        previewer.Show(list, keyboard: true);
        return null;
    }

    public IEnumerable<ModuleCommand> Commands()
    {
        if (_previewer is null) yield break;
        yield return new ModuleCommand
        {
            Id = ShowId,
            Title = Tr("Preview the selected file"),
            Subtitle = Tr("What is selected in File Explorer"),
            Glyph = "\uE8FF",
            Keywords = TrKeywords("quick look peek see show file space"),
            OpensWindow = true,
            Run = context => ShowFrom(context.WindowInFront),
        };
    }
}
