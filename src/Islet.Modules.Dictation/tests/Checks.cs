// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Islet.Core;
using Islet.Dictation.Worker;

namespace Islet.Modules.Dictation.Tests;

/// <summary>Headless checks for the Dictation module. Safe to run while Islet is live and while somebody is speaking.</summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        // This program is also the speech process that misbehaves.
        if (args is ["--speech", var how, ..]) return PretendSpeech.Run(how, args[2..]);

        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        Run(OptionChecks);
        Run(FrameChecks);
        Run(PieceChecks);
        Run(ProgramChecks);
        Run(FetchChecks);
        Run(StoreChecks);
        Run(SpeechChecks);
        Run(FlowChecks);
        Run(EndingChecks);
        Run(ModuleChecks);
        Run(PageChecks);
        Run(PromiseChecks);

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(Action section)
    {
        var began = Stopwatch.GetTimestamp();
        try
        {
            section();
        }
        catch (Exception ex)
        {
            Check($"{section.Method.Name} ran to the end", false, ex.ToString());
        }

        Console.WriteLine($"        ({Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s)");
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (ok) _passed++;
        else _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(ok || saw is null ? "" : $"  ({saw})")}");
    }

    private static string Scratch(string name)
    {
        var folder = Path.Combine(Log.Directory, "scratch", name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    // ---- the choices ----

    private static void OptionChecks()
    {
        Console.WriteLine("The choices");
        Check("the data folder is a throwaway one", Log.Directory.Contains("islet-checks", StringComparison.Ordinal));
        Check("with no file, the language is worked out and a space follows", DictationOptions.Load() is { Language: "", SpaceAfter: true });
        new DictationOptions { Language = "hi-IN", SpaceAfter = false }.Save();
        Check("the choices come back", DictationOptions.Load() is { Language: "hi-IN", SpaceAfter: false });
        Check("a language the model does not know is not asked for", DictationOptions.Parse("""{ "Language": "tlh" }""").Language.Length == 0);
        Check("nor is none at all", DictationOptions.Parse("""{ "Language": null }""").Language is "");
        File.WriteAllText(DictationOptions.FilePath, "{ nonsense");
        Check("a damaged file gives the defaults", DictationOptions.Load() is { Language: "", SpaceAfter: true });
        File.Delete(DictationOptions.FilePath);
        var names = DictationOptions.Languages.Select(DictationOptions.Describe).ToList();
        Check("every language has a name of its own, English and Hindi among them",
            names.Distinct().Count() == 33 && names.Contains("Hindi (India)") && names.Contains("English (United Kingdom)") && names[0] == "Work it out",
            string.Join(", ", names));
        Check("a new line, a tab and an escape become spaces", Desk.Tidy(" one\r\ntwo\tthree\u001b\u2028four ") == "one  two three  four");
        Check("Hindi is left as it is", Desk.Tidy("दो सखियाँ।") == "दो सखियाँ।");
    }

    // ---- the pipe ----

    private static void FrameChecks()
    {
        Console.WriteLine("The pipe");
        var pipe = new MemoryStream();
        Frames.Write(pipe, Kind.Text, "नमस्ते"u8);
        Frames.Write(pipe, Kind.End);
        pipe.Position = 0;
        var (first, second, third) = (Frames.Read(pipe), Frames.Read(pipe), Frames.Read(pipe));
        Check("what goes in comes out", first is { Kind: Kind.Text } && Encoding.UTF8.GetString(first.Value.Body) == "नमस्ते" && second is { Kind: Kind.End, Body.Length: 0 });
        Check("and then it has ended", third is null);
        Check("half a message is the end too", Frames.Read(new MemoryStream([(byte)'T', 9, 0, 0, 0, 65])) is null);
        Check("something that is not a message is noticed", Throws(() => Frames.Read(new MemoryStream("ggml: hello"u8.ToArray()))));
        Check("so is a length that makes no sense", Throws(() => Frames.Read(new MemoryStream([(byte)'T', 0xFF, 0xFF, 0xFF, 0x7F]))) && Throws(() => Frames.Read(new MemoryStream([(byte)'T', 0xFF, 0xFF, 0xFF, 0xFF]))));

        static bool Throws(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (InvalidDataException)
            {
                return true;
            }
        }
    }

    // ---- cutting long speech ----

    private static void PieceChecks()
    {
        Console.WriteLine("Long speech");
        var random = new Random(4);
        var sound = new short[95 * Frames.SampleRate];
        for (var i = 0; i < sound.Length; i++) sound[i] = (short)random.Next(-9000, 9000);
        Quiet(28.0, 0.5);
        Quiet(55.0, 0.4);
        Check("forty seconds are one piece", Pieces.Next(sound.AsSpan(0, Pieces.Longest)) == Pieces.Longest);
        var first = Pieces.Next(sound);
        Check("longer speech is cut in the pause", first > 28.0 * Frames.SampleRate && first < 28.5 * Frames.SampleRate, $"{first / 16000.0:0.00} s");
        var second = Pieces.Next(sound.AsSpan(first));
        Check("and again in the next one", (first + second) / 16000.0 is > 55.0 and < 55.4, $"{(first + second) / 16000.0:0.00} s");
        var steady = Pieces.Next(new short[60 * Frames.SampleRate]);
        Check("with no pause to find it is still cut, between twenty and forty seconds", steady is >= Pieces.Shortest and <= Pieces.Longest);

        void Quiet(double at, double seconds) => Array.Clear(sound, (int)(at * Frames.SampleRate), (int)(seconds * Frames.SampleRate));
    }

    // ---- which programs are loaded ----

    private static void ProgramChecks()
    {
        Console.WriteLine("The engine's programs");
        var folder = Scratch("programs");
        var good = "a program"u8.ToArray();
        var list = new[] { new EngineFile("a.dll", good.Length, Hash(good)), new EngineFile("b.dll", good.Length, Hash(good)) };
        File.WriteAllBytes(Path.Combine(folder, "a.dll"), good);
        Check("one missing: nothing is loaded", EngineFiles.Hold(folder, list) is null);
        File.WriteAllBytes(Path.Combine(folder, "b.dll"), good);
        var held = EngineFiles.Hold(folder, list);
        Check("the right ones are held", held?.Count == 2);
        var written = true;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "a.dll"), good);
        }
        catch (IOException)
        {
            written = false;
        }

        Check("and cannot be changed between the check and the loading", !written);
        EngineFiles.LetGo(held!);
        File.WriteAllBytes(Path.Combine(folder, "a.dll"), "b program"u8.ToArray());
        Check("one letter different, the same length: nothing is loaded", EngineFiles.Hold(folder, list) is null);
        File.WriteAllBytes(Path.Combine(folder, "a.dll"), good);
        File.WriteAllBytes(Path.Combine(folder, "ggml-cpu-extra.dll"), good);
        Check("a program that does not belong beside them: nothing is loaded", EngineFiles.Hold(folder, list) is null);
        Check("a folder that is not there: nothing is loaded", EngineFiles.Hold(Path.Combine(folder, "none"), list) is null);
    }

    private static string Hash(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
}
