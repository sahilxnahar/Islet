// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Islet.Dictation.Worker;

/// <summary>
/// Reads sound, writes text. Started by Islet when somebody starts to dictate, and ended by
/// Islet closing the pipe, which also happens by itself when Islet stops for any reason.
/// </summary>
internal static partial class Program
{
    private static int Main(string[] args)
    {
        if (args.Length != 2 || !Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;

        // A crash report holds a copy of memory, and this memory holds what somebody said.
        _ = SetErrorMode(NoCriticalErrorBox | NoCrashReport);

        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        var waiting = new BlockingCollection<(Kind Kind, byte[] Body)>();
        new Thread(() => Listen(input, waiting)) { IsBackground = true, Name = "Listen" }.Start();

        try
        {
            var engine = Engine.Load(args[0], args[1]);
            Frames.Write(output, Kind.Ready);
            Work(engine, waiting, output);
            return 0;
        }
        catch (Exception ex)
        {
            // One word, because the message of an exception can hold anything.
            var fault = ex is EngineException ? ex.Message : ex is OutOfMemoryException ? Faults.Memory : Faults.Engine;
            try
            {
                Frames.Write(output, Kind.Fault, Encoding.UTF8.GetBytes(fault));
            }
            catch (IOException)
            {
                // Islet has gone, and there is nobody to tell.
            }

            return 1;
        }
    }

    /// <summary>On its own thread, so that Islet going away is noticed in the middle of a sentence.</summary>
    private static void Listen(Stream input, BlockingCollection<(Kind, byte[])> waiting)
    {
        try
        {
            while (Frames.Read(input) is { } message) waiting.Add(message);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
        }

        // Not a tidy exit, which would wait for the engine.
        Process.GetCurrentProcess().Kill();
    }

    private static void Work(Engine engine, BlockingCollection<(Kind Kind, byte[] Body)> waiting, Stream output)
    {
        var (sound, length, language) = (new short[Pieces.Longest], 0, "");
        var said = new List<string>();

        foreach (var (kind, body) in waiting.GetConsumingEnumerable())
        {
            switch (kind)
            {
                case Kind.Begin:
                    (length, language) = (0, Encoding.UTF8.GetString(body));
                    said.Clear();
                    break;

                case Kind.Sound:
                    var more = MemoryMarshal.Cast<byte, short>(body);
                    if (length + more.Length > sound.Length) Array.Resize(ref sound, length + more.Length);
                    more.CopyTo(sound.AsSpan(length));
                    length += more.Length;
                    Array.Clear(body);

                    // While the rest is still being said, so that a long dictation is not
                    // followed by a long wait.
                    while (length > Pieces.Longest) Take(Pieces.Next(sound.AsSpan(0, length)));
                    break;

                case Kind.End:
                    if (length > 0) Take(length);
                    Frames.Write(output, Kind.Text, Encoding.UTF8.GetBytes(string.Join(' ', said)));
                    said.Clear();
                    break;
            }
        }

        void Take(int count)
        {
            var text = engine.Run(sound.AsSpan(0, count), language);
            if (text.Length > 0) said.Add(text);
            sound.AsSpan(count, length - count).CopyTo(sound);
            sound.AsSpan(length - count, count).Clear();
            length -= count;
        }
    }

    private const uint NoCriticalErrorBox = 0x0001;
    private const uint NoCrashReport = 0x0002;

    [LibraryImport("kernel32.dll")]
    private static partial uint SetErrorMode(uint mode);
}
