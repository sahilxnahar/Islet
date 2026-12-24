// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Text;
using Islet.Dictation.Worker;

namespace Islet.Modules.Dictation.Tests;

/// <summary>This program again, as a speech process that does what it is told to, crashing included.</summary>
internal static class PretendSpeech
{
    internal static ProcessStartInfo Start(string how, string note = "") => new()
    {
        FileName = Environment.ProcessPath!,
        ArgumentList = { "--speech", how, note },
    };

    internal static int Run(string how, string[] more)
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        if (how == "no-model")
        {
            Frames.Write(output, Kind.Fault, Encoding.UTF8.GetBytes(Faults.Model));
            return 1;
        }

        if (how == "junk")
        {
            output.Write("ggml: loaded a backend\n"u8);
            output.Flush();
        }

        Frames.Write(output, Kind.Ready);
        var (language, sound) = ("", 0L);
        while (Frames.Read(input) is { } message)
        {
            switch (message.Kind)
            {
                case Kind.Begin:
                    (language, sound) = (Encoding.UTF8.GetString(message.Body), 0);
                    break;
                case Kind.Sound:
                    sound += message.Body.Length / 2;

                    // Only the first time: it leaves a note for the next one.
                    if (how == "crash-once" && !File.Exists(more[0]))
                    {
                        File.WriteAllText(more[0], "");
                        return 3;
                    }

                    break;
                case Kind.End:
                    if (how == "crash") return 3;
                    if (how == "hang") Thread.Sleep(Timeout.Infinite);
                    Frames.Write(output, Kind.Text, Encoding.UTF8.GetBytes($"{sound} samples in [{language}] by {Environment.ProcessId}"));
                    break;
            }
        }

        return 0;
    }
}

internal static partial class Checks
{
    private static void SpeechChecks()
    {
        Console.WriteLine("The speech process");

        using (var speech = new Speech(() => PretendSpeech.Start("echo")) { Lingers = TimeSpan.FromMilliseconds(400) })
        {
            Check("there is none until somebody speaks", !speech.IsRunning);
            var one = Say(speech, "hi-IN");
            Check("all of the sound arrives, and the language", one.StartsWith("3200 samples in [hi-IN]", StringComparison.Ordinal), one);
            var two = Say(speech, "");
            Check("a second sentence goes to the same process, and starts from nothing",
                two.StartsWith("3200 samples in []", StringComparison.Ordinal) && Who(one) == Who(two), two);
            Check("it stays for a moment", speech.IsRunning);
            Check("and then it leaves", Wait(() => !speech.IsRunning && Gone(Who(two)), 5000));
            var three = Say(speech, "");
            Check("the next sentence starts another", Who(three) != Who(two));

            speech.Begin("");
            speech.Hear(new short[1600]);
            Wait(() => speech.ProcessId is not null, 5000);
            speech.Cancel();
            Check("cancelling ends it at once", !speech.IsRunning && Gone(Who(three)));
        }

        var note = Path.Combine(Scratch("speech"), "note");
        using (var speech = new Speech(() => PretendSpeech.Start("crash-once", note)))
        {
            var text = Say(speech, "en-GB");
            Check("a crash in the middle is not noticed: it is started again and told everything again",
                text.StartsWith("3200 samples in [en-GB]", StringComparison.Ordinal) && File.Exists(note), text);
        }

        Check("two crashes are an answer", Fault("crash") == SpeechException.Crashed);
        Check("something that is not a message is a crash too", Fault("junk") == SpeechException.Crashed);
        Check("what it says is wrong is passed on, and not tried again", Fault("no-model") == Faults.Model);
        Check("a program that is not there is said to be missing", Try(() => new ProcessStartInfo(Path.Combine(Log(), "nothing.exe"))) == SpeechException.NoProgram);

        using (var speech = new Speech(() => PretendSpeech.Start("hang")) { Patience = TimeSpan.FromMilliseconds(700) })
        {
            var (said, id) = ("", 0);
            try
            {
                speech.Begin("");
                speech.Hear(new short[1600]);
                var answer = speech.EndAsync();
                Wait(() => (id = speech.ProcessId ?? 0) != 0, 5000);
                answer.GetAwaiter().GetResult();
            }
            catch (SpeechException ex)
            {
                said = ex.Message;
            }

            Check("one that never answers is given up on, and ended", said == SpeechException.TooSlow && Gone(id), said);
        }

        using (var speech = new Speech(() => PretendSpeech.Start("hang")))
        {
            speech.Begin("");
            speech.Hear(new short[1600]);
            var answer = speech.EndAsync();
            Wait(() => speech.ProcessId is not null, 5000);
            speech.Cancel();
            var cancelled = false;
            try
            {
                answer.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }

            Check("cancelled while it thinks, there is no text and no complaint", cancelled);
        }

        // The real program, with an engine that is not the one Islet knows.
        var folder = Scratch("wrong-engine");
        foreach (var file in EngineFiles.All) File.WriteAllBytes(Path.Combine(folder, file.Name), new byte[file.Size]);
        var real = Path.Combine(AppContext.BaseDirectory, "Islet.Dictation.exe");
        Check("the real one is put beside the program", File.Exists(real));
        Check("and will not load an engine that has been changed", Try(() => new ProcessStartInfo(real) { ArgumentList = { folder, Path.Combine(folder, "model") } }) == Faults.Files);
        using var alone = Process.Start(new ProcessStartInfo(real) { UseShellExecute = false })!;
        Check("started by hand it goes away again", alone.WaitForExit(10_000) && alone.ExitCode == 2);

        // What happens when Islet itself is ended: the pipe closes.
        var start = PretendSpeech.Start("echo");
        (start.RedirectStandardInput, start.RedirectStandardOutput) = (true, true);
        using var orphan = Process.Start(start)!;
        orphan.StandardInput.Close();
        Check("a closed pipe ends it", orphan.WaitForExit(10_000));

        static string Log() => Islet.Core.Log.Directory;
        static int Who(string answer) => int.Parse(answer[(answer.LastIndexOf(' ') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        string Fault(string how) => Try(() => PretendSpeech.Start(how));
        static string Try(Func<ProcessStartInfo> start)
        {
            using var speech = new Speech(start);
            try
            {
                return "said: " + Say(speech, "");
            }
            catch (SpeechException ex)
            {
                return ex.Message;
            }
        }
    }

    private static string Say(Speech speech, string language)
    {
        speech.Begin(language);
        speech.Hear(new short[1600]);
        speech.Hear(new short[1600]);
        return speech.EndAsync().GetAwaiter().GetResult();
    }

    private static bool Gone(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return process.HasExited || process.WaitForExit(2000);
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static bool Wait(Func<bool> until, int milliseconds)
    {
        var began = Stopwatch.GetTimestamp();
        while (!until())
        {
            if (Stopwatch.GetElapsedTime(began).TotalMilliseconds > milliseconds) return false;
            Thread.Sleep(10);
        }

        return true;
    }
}
