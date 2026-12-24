// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using Islet.Core;
using Islet.Dictation.Worker;

namespace Islet.Modules.Dictation;

/// <summary>The speech process could not do it. The message is a word from <see cref="Faults"/>, or one of these.</summary>
internal sealed class SpeechException(string fault) : Exception(fault)
{
    /// <summary>It ended without saying why.</summary>
    internal const string Crashed = "crashed";

    internal const string TooSlow = "slow";

    /// <summary>Islet.Dictation.exe is not beside Islet.</summary>
    internal const string NoProgram = "program";
}

/// <summary>Speech into text. The checks have one that makes it up.</summary>
internal interface ISpeech : IDisposable
{
    /// <summary>Somebody has started to speak. The model is loaded while they do.</summary>
    void Begin(string language);

    /// <summary>From any thread.</summary>
    void Hear(short[] sound);

    /// <exception cref="SpeechException">With the reason.</exception>
    /// <exception cref="OperationCanceledException">It was cancelled.</exception>
    Task<string> EndAsync();

    /// <summary>Forgets what was said, in both processes.</summary>
    void Cancel();
}

/// <summary>
/// Keeps the speech process for as long as there is something to say to it, and for a short
/// while after, because a second sentence often follows the first.
/// </summary>
internal sealed class Speech(Func<ProcessStartInfo> start) : ISpeech
{
    private readonly Lock _gate = new();
    private readonly List<short[]> _heard = [];
    private SpeechProcess? _process;
    private Timer? _leave;
    private string _language = "";
    private int _turn;

    /// <summary>How long the process stays after it has answered.</summary>
    internal TimeSpan Lingers { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>On top of the length of the speech itself. Loading a model from a cold disk took five seconds here.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(60);

    internal static ProcessStartInfo Program(EngineStore store) => new()
    {
        FileName = Path.Combine(AppContext.BaseDirectory, "Islet.Dictation.exe"),
        ArgumentList = { store.EngineFolder, store.ModelPath },
    };

    internal bool IsRunning
    {
        get
        {
            lock (_gate) return _process is { HasEnded: false };
        }
    }

    internal int? ProcessId
    {
        get
        {
            lock (_gate) return _process?.Id;
        }
    }

    public void Begin(string language)
    {
        lock (_gate)
        {
            _turn++;
            Forget();
            _language = language;
            _leave?.Dispose();
            _leave = null;
            if (_process is null || _process.HasEnded)
            {
                _process?.Dispose();
                _process = new SpeechProcess(start());
            }

            _process.Send(Kind.Begin, Encoding.UTF8.GetBytes(language));
        }
    }

    public void Hear(short[] sound)
    {
        lock (_gate)
        {
            _heard.Add(sound);
            _process?.Send(Kind.Sound, MemoryMarshal.AsBytes<short>(sound).ToArray());
        }
    }

    public async Task<string> EndAsync()
    {
        int turn;
        TimeSpan wait;
        SpeechProcess process;
        Task<string> answer;
        lock (_gate)
        {
            turn = _turn;
            wait = Patience + TimeSpan.FromSeconds(_heard.Sum(h => (long)h.Length) / (double)Frames.SampleRate);
            process = _process ?? throw new OperationCanceledException();
            answer = process.EndAsync();
        }

        try
        {
            try
            {
                return await answer.WaitAsync(wait).ConfigureAwait(false);
            }
            catch (SpeechException ex) when (ex.Message == SpeechException.Crashed)
            {
                Log.Write("dictation: the speech process stopped, trying once more");
                lock (_gate)
                {
                    if (turn != _turn) throw new OperationCanceledException();
                    process.Dispose();
                    process = _process = new SpeechProcess(start());
                    process.Send(Kind.Begin, Encoding.UTF8.GetBytes(_language));
                    foreach (var sound in _heard) process.Send(Kind.Sound, MemoryMarshal.AsBytes<short>(sound).ToArray());
                    answer = process.EndAsync();
                }

                return await answer.WaitAsync(wait).ConfigureAwait(false);
            }
        }
        catch (TimeoutException)
        {
            process.Dispose();
            throw new SpeechException(SpeechException.TooSlow);
        }
        catch (SpeechException) when (Superseded(turn))
        {
            throw new OperationCanceledException();
        }
        finally
        {
            lock (_gate)
            {
                if (turn == _turn)
                {
                    Forget();
                    _leave?.Dispose();
                    _leave = new Timer(_ => Leave(turn), null, Lingers, Timeout.InfiniteTimeSpan);
                }
            }
        }
    }

    private bool Superseded(int turn)
    {
        lock (_gate) return turn != _turn;
    }

    private void Leave(int turn)
    {
        lock (_gate)
        {
            if (turn == _turn) End();
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _turn++;
            Forget();
            End();
        }
    }

    public void Dispose() => Cancel();

    private void End()
    {
        _leave?.Dispose();
        _leave = null;
        _process?.Dispose();
        _process = null;
    }

    private void Forget()
    {
        foreach (var sound in _heard) Array.Clear(sound);
        _heard.Clear();
    }
}

/// <summary>One run of Islet.Dictation.exe, and the pipe to it.</summary>
internal sealed class SpeechProcess : IDisposable
{
    private readonly Channel<(Kind Kind, byte[] Body)> _out = Channel.CreateUnbounded<(Kind, byte[])>(new() { SingleReader = true });
    private readonly TaskCompletionSource<string> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _gate = new();
    private TaskCompletionSource<string>? _asked;
    private Process? _process;
    private bool _disposed;

    internal SpeechProcess(ProcessStartInfo start)
    {
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;

        // Starting a program takes tens of milliseconds, and somebody is already speaking.
        _ = Task.Run(() => RunAsync(start));
    }

    internal bool HasEnded { get; private set; }

    internal int? Id { get; private set; }

    internal void Send(Kind kind, byte[] body) => _out.Writer.TryWrite((kind, body));

    internal Task<string> EndAsync()
    {
        lock (_gate)
        {
            _asked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            // It may have ended while somebody was still speaking.
            if (_ended.Task.IsFaulted) _asked.TrySetException(_ended.Task.Exception!.InnerException!);
            Send(Kind.End, []);
            return _asked.Task;
        }
    }

    private async Task RunAsync(ProcessStartInfo start)
    {
        var fault = SpeechException.Crashed;
        try
        {
            lock (_gate)
            {
                if (_disposed) return;
                _process = Process.Start(start);
                Id = _process?.Id;
            }

            if (_process is null) return;

            var (input, output) = (_process.StandardInput.BaseStream, _process.StandardOutput.BaseStream);
            var writing = Task.Run(() => WriteAsync(input));
            while (Frames.Read(output) is { } message)
            {
                if (message.Kind == Kind.Text)
                {
                    lock (_gate) _asked?.TrySetResult(Encoding.UTF8.GetString(message.Body));
                }
                else if (message.Kind == Kind.Fault)
                {
                    fault = Encoding.UTF8.GetString(message.Body);
                    break;
                }
            }
        }
        catch (Win32Exception ex)
        {
            fault = ex.NativeErrorCode == 2 ? SpeechException.NoProgram : SpeechException.Crashed;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ObjectDisposedException)
        {
        }
        finally
        {
            lock (_gate)
            {
                HasEnded = true;
                var why = new SpeechException(fault);
                _ended.TrySetException(why);
                _ = _ended.Task.Exception;
                _asked?.TrySetException(why);
            }

            Dispose();
        }
    }

    private async Task WriteAsync(Stream input)
    {
        try
        {
            await foreach (var (kind, body) in _out.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                Frames.Write(input, kind, body);
                Array.Clear(body);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // It has gone. The reading side says so.
        }
    }

    /// <summary>Killed rather than asked. It has nothing to save, and it may be in the middle of a sentence.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _out.Writer.TryComplete();
            if (_disposed) return;
            (_disposed, HasEnded) = (true, true);
            if (_process is null) return;
            try
            {
                _process.Kill();

                // So that its files can be removed as soon as this returns.
                _process.WaitForExit(2000);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // Already gone.
            }

            _process.Dispose();
        }
    }
}
