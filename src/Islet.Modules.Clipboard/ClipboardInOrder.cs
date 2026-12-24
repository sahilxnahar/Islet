// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Clipboard;

/// <summary>Paste in order, as far as the module has to do with it: when it is there, its shortcuts and its commands.</summary>
public sealed partial class ClipboardModule
{
    private const string CollectId = "clipboard.collect";
    private const string NextId = "clipboard.next";
    private const string AllId = "clipboard.all";

    /// <summary>
    /// Ctrl+Alt+Shift+C and V. Three keys to hold, because with fewer every C and V belongs
    /// to Windows, PowerToys, ShareX or a letter with an accent. Only claimed once somebody
    /// has switched this on.
    /// </summary>
    internal static readonly HotKey CollectKey = new(HotKeyModifiers.Control | HotKeyModifiers.Alt | HotKeyModifiers.Shift, 0x43);

    internal static readonly HotKey NextKey = new(HotKeyModifiers.Control | HotKeyModifiers.Alt | HotKeyModifiers.Shift, 0x56);

    private PasteOrder? _order;
    private PasteOrderNotice? _orderNotice;

    /// <summary>For the checks and the harness.</summary>
    internal PasteOrder? Order => _order;

    /// <summary>What the option says now. Called at the start and when the page is saved.</summary>
    private void RefreshOrder()
    {
        var wanted = _watcher is not null && _options.PasteInOrder;
        if (wanted == (_order is not null)) return;

        if (!wanted)
        {
            StopOrder();
            return;
        }

        var dispatcher = Dispatcher.CurrentDispatcher;
        _order = new PasteOrder(PlaceNext, (target, done) => Paster.Next(target, done), NativeMethods.GetForegroundWindow, Later, TimeProvider.System);
        _order.Changed += ShowOrder;
        _watcher!.Copied = OnCopied;

        Add(CollectId, "Collect copies to paste in order, or stop collecting", CollectKey, ToggleOrder);
        Add(NextId, "Paste the next collected copy", NextKey, () => _order?.Next(NativeMethods.GetForegroundWindow()));
        Add(AllId, "Paste all collected copies, one per line", default, () => _order?.All(NativeMethods.GetForegroundWindow()));

        void Add(string id, string name, HotKey key, Action run) =>
            ShortcutRegistry.Shared.Add(new ShortcutAction(id, "Tools", name, key), () => dispatcher.BeginInvoke(run));
    }

    private void StopOrder()
    {
        if (_order is null) return;

        foreach (var id in new[] { CollectId, NextId, AllId }) ShortcutRegistry.Shared.Remove(id);
        if (_watcher is not null) _watcher.Copied = null;
        _order.Cancel();
        _order.Changed -= ShowOrder;
        _order = null;
    }

    private void ToggleOrder() => _order?.Toggle();

    /// <summary>
    /// As Islet's own write, so that it is not taken for a copy. Auto-clear is told of it all
    /// the same: this is something the person copied, and the last one would otherwise stay on
    /// the clipboard of somebody who asked for it to be emptied.
    /// </summary>
    private bool PlaceNext(ClipboardEntry thing)
    {
        if (_watcher?.PutBack(thing) != true) return false;
        _autoClear?.Arm(NativeMethods.GetClipboardSequenceNumber());
        return true;
    }

    private void OnCopied(ClipboardEntry? entry, bool isPrivate)
    {
        if (_order is not { Collecting: true } order) return;

        if (entry is { IsImage: true })
        {
            // From the file the history has just written, and into memory.
            entry = PictureOf(entry) is { } picture ? new ClipboardEntry { Kind = ClipboardEntryKind.Image, PictureInMemory = picture } : null;
        }

        if (entry is null) order.LeaveOut(isPrivate);
        else order.Take(entry);
    }

    private void ShowOrder()
    {
        if (_order is not { IsOn: true } order)
        {
            _orderNotice?.Close();
            _orderNotice = null;
            return;
        }

        if (_orderNotice is not null)
        {
            _orderNotice.Refresh();
            return;
        }

        _orderNotice = new PasteOrderNotice(order, NextKeyName, all =>
        {
            // The notice never has the keyboard, so this is still the window somebody is in.
            var window = NativeMethods.GetForegroundWindow();
            if (all) order.All(window);
            else order.Next(window);
        });
        _orderNotice.Show();
    }

    private static string NextKeyName() =>
        ShortcutRegistry.Shared.Bindings.FirstOrDefault(static b => b.Action.Id == NextId) is { IsLive: true } live ? live.Current.ToString() : string.Empty;

    private static void Later(TimeSpan when, Action what)
    {
        var timer = new DispatcherTimer { Interval = when };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            what();
        };
        timer.Start();
    }

    /// <summary>
    /// Always the same ones while this is switched on, so that an automation can be made with
    /// one before there is anything to paste. They count, and never say what was copied.
    /// </summary>
    private IEnumerable<ModuleCommand> OrderCommands()
    {
        if (_order is not { } order) yield break;

        const string Words = "paste in order sequence queue several multiple collect stack one after another";
        const string Nothing = "Nothing is collected yet.";

        yield return new ModuleCommand
        {
            Id = CollectId,
            Title = order.Collecting ? "Stop collecting copies" : "Collect copies to paste in order",
            Subtitle = "Copy several things, then paste them one after another",
            Glyph = "\uE8EF",
            Keywords = Words,
            Run = _ =>
            {
                ToggleOrder();
                return null;
            },
        };

        yield return new ModuleCommand
        {
            Id = NextId,
            Title = "Paste the next collected copy",
            Subtitle = order.Left == 0 ? Nothing : $"{order.Left} left",
            Glyph = "\uE77F",
            Keywords = Words,
            OpensWindow = true,
            Run = context => Do(order.Next, context),
        };

        yield return new ModuleCommand
        {
            Id = AllId,
            Title = "Paste all collected copies, one per line",
            Subtitle = order.Left == 0 ? Nothing : $"{order.Left} left",
            Glyph = "\uE77F",
            Keywords = Words,
            OpensWindow = true,
            Run = context => Do(order.All, context),
        };

        if (!order.IsOn) yield break;

        yield return new ModuleCommand
        {
            Id = "clipboard.back",
            Title = "Go back one in the collected copies",
            Subtitle = "The next paste is the last one again",
            Glyph = "\uE7A7",
            Keywords = Words,
            Run = _ =>
            {
                order.Back();
                return null;
            },
        };

        yield return new ModuleCommand
        {
            Id = "clipboard.cancel",
            Title = "Cancel paste in order",
            Subtitle = "Forgets what was collected",
            Glyph = "\uE711",
            Keywords = Words,
            Run = _ =>
            {
                order.Cancel();
                return null;
            },
        };

        string? Do(Action<IntPtr> what, ModuleCommandContext context)
        {
            if (order.Left == 0) return Nothing;
            what(context.WindowInFront != IntPtr.Zero ? context.WindowInFront : NativeMethods.GetForegroundWindow());
            return null;
        }
    }
}
