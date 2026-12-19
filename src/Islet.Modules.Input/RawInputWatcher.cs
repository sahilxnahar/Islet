// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>
/// Watches raw input for wheel events and tells the classifier which device made
/// each one.
///
/// It runs on a thread of its own, and that is the whole point rather than a
/// detail. A low-level mouse hook is a synchronous callback on the thread that
/// installed it; while that callback is running, that thread is not pumping
/// messages, so a WM_INPUT delivered to a window on the same thread could not
/// possibly be seen until after the hook had already decided. Giving raw input its
/// own pump is what makes same-event correlation possible at all.
///
/// The window is message-only (HWND_MESSAGE), so it is never drawn, never appears
/// in the task bar and cannot be activated. Registration uses RIDEV_INPUTSINK,
/// which is what delivers input while something else is in the foreground —
/// without it this would only see scrolling aimed at Islet's own windows, which is
/// exactly the case nobody cares about.
/// </summary>
internal sealed class RawInputWatcher : IDisposable
{
    private readonly WheelClassifier _classifier;
    private readonly Dictionary<IntPtr, PointerKind> _kinds = [];

    private Thread? _thread;
    private Dispatcher? _dispatcher;
    private HwndSource? _source;
    private IntPtr _buffer;
    private int _bufferSize;
    private bool _disposed;

    /// <summary>True once the window exists and Windows accepted the registration.</summary>
    internal bool IsRunning { get; private set; }

    /// <summary>Why it is not running, when it is not.</summary>
    internal string? Failure { get; private set; }

    /// <summary>The pointing devices as last enumerated, for the settings page.</summary>
    internal IReadOnlyList<PointingDevice> Devices { get; private set; } = [];

    internal RawInputWatcher(WheelClassifier classifier)
    {
        _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));
    }

    /// <summary>
    /// Starts the thread and waits for it to say whether registration took. Blocks
    /// for as long as that takes and no longer; the caller is the module's
    /// <c>Start</c>, which runs once.
    /// </summary>
    internal void Start()
    {
        if (_thread is not null || _disposed) return;

        using var ready = new ManualResetEventSlim();

        _thread = new Thread(() => Pump(ready))
        {
            IsBackground = true,
            Name = "Islet raw input",
        };

        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();

        // If the thread cannot get going in five seconds something is very wrong,
        // and the module carries on without device evidence rather than hanging
        // the host's startup.
        if (!ready.Wait(TimeSpan.FromSeconds(5)))
        {
            Failure = "the raw-input thread did not start";
            Log.Write("input: raw-input thread did not start; falling back to the delta heuristic");
        }
    }

    private void Pump(ManualResetEventSlim ready)
    {
        try
        {
            _bufferSize = Marshal.SizeOf<NativeMethods.RawInputMouse>();
            _buffer = Marshal.AllocHGlobal(_bufferSize);

            RefreshDevices();

            var parameters = new HwndSourceParameters("Islet raw input")
            {
                ParentWindow = new IntPtr(-3),   // HWND_MESSAGE
                Width = 0,
                Height = 0,
                WindowStyle = 0,
            };

            _source = new HwndSource(parameters);
            _source.AddHook(WindowProc);

            var registration = new[]
            {
                new NativeMethods.RawInputDevice
                {
                    UsagePage = NativeMethods.UsagePageGeneric,
                    Usage = NativeMethods.UsageMouse,
                    Flags = NativeMethods.RidevInputSink,
                    Target = _source.Handle,
                },
            };

            if (!NativeMethods.RegisterRawInputDevices(registration, (uint)registration.Length,
                    (uint)Marshal.SizeOf<NativeMethods.RawInputDevice>()))
            {
                Failure = $"RegisterRawInputDevices failed (Win32 error {Marshal.GetLastWin32Error()})";
                Log.Write($"input: {Failure}; falling back to the delta heuristic");
                ready.Set();
                return;
            }

            IsRunning = true;
            _dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();

            Dispatcher.Run();
        }
        catch (Exception ex)
        {
            // This thread is nobody's child: an exception escaping it takes the
            // whole process with it, and the module it serves is a nicety.
            Failure = ex.Message;
            Log.Write($"input: raw-input watcher stopped ({ex.GetType().Name}: {ex.Message})");
            ready.Set();
        }
        finally
        {
            IsRunning = false;

            _source?.RemoveHook(WindowProc);
            _source?.Dispose();
            _source = null;

            if (_buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
            }
        }
    }

    /// <summary>Re-reads the device list and rebuilds the handle-to-kind map.</summary>
    internal void RefreshDevices()
    {
        var pointers = PointingDevices.Classify(PointingDevices.Enumerate());

        lock (_kinds)
        {
            _kinds.Clear();
            foreach (var pointer in pointers) _kinds[pointer.Handle] = pointer.Kind;
        }

        Devices = pointers;
    }

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != NativeMethods.WmInput || _buffer == IntPtr.Zero) return IntPtr.Zero;

        var size = (uint)_bufferSize;
        var written = NativeMethods.GetRawInputData(lParam, NativeMethods.RidInput, _buffer, ref size,
            (uint)Marshal.SizeOf<NativeMethods.RawInputHeader>());

        if (written == unchecked((uint)-1) || written == 0) return IntPtr.Zero;

        var raw = Marshal.PtrToStructure<NativeMethods.RawInputMouse>(_buffer);
        if (raw.Header.Type != NativeMethods.RimTypeMouse) return IntPtr.Zero;

        var wheel = (raw.Mouse.ButtonFlags &
            (NativeMethods.RiMouseWheel | NativeMethods.RiMouseHwheel)) != 0;
        if (!wheel) return IntPtr.Zero;

        _classifier.Observe(KindOf(raw.Header.Device), (short)raw.Mouse.ButtonData,
            Environment.TickCount64);

        return IntPtr.Zero;
    }

    private PointerKind KindOf(IntPtr device)
    {
        lock (_kinds)
        {
            if (_kinds.TryGetValue(device, out var known)) return known;
        }

        // A handle we have never seen means a mouse was plugged in since the last
        // enumeration. Re-read, once, and take whatever that says — including
        // Unknown, so a handle that genuinely is not in the list cannot make this
        // re-enumerate on every notch.
        RefreshDevices();

        lock (_kinds)
        {
            return _kinds.TryGetValue(device, out var fresh) ? fresh : PointerKind.Unknown;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _dispatcher?.InvokeShutdown();
        _dispatcher = null;

        // Do not join: the thread is a background thread with a pump, and a module
        // being switched off should not be able to block the UI thread on it.
        _thread = null;
        IsRunning = false;
    }
}
