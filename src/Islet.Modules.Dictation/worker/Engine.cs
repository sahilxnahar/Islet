// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Dictation.Worker;

/// <summary>The engine would not. The message is a word from <see cref="Faults"/>.</summary>
internal sealed class EngineException(string fault) : Exception(fault);

/// <summary>transcribe.cpp, through its C interface.</summary>
internal sealed unsafe partial class Engine
{
    private const string Library = "transcribe";
    private const int OutOfMemory = 7;
    private const int TooShort = 21;
    private const uint ProcessorOnly = 1;

    // Filled in by the engine itself, which writes the size it expects at the front, and with
    // room to spare. Only the one field that is changed needs a known place.
    private const int Room = 512;
    private const int BackendAt = 8;
    private const int ThreadsAt = 8;
    private const int LanguageAt = 32;
    private const int FolderAt = 8;
    private const int AllowedAt = 16;

    private readonly IntPtr _session;

    private Engine(IntPtr session) => _session = session;

    /// <exception cref="EngineException">With the reason.</exception>
    internal static Engine Load(string folder, string model)
    {
        var held = EngineFiles.Hold(folder) ?? throw new EngineException(Faults.Files);
        try
        {
            var library = Path.Combine(folder, Library + ".dll");
            const DllImportSearchPath Where = DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32;
            if (!NativeLibrary.TryLoad(library, typeof(Engine).Assembly, Where, out var handle))
            {
                var system = Environment.SystemDirectory;
                throw new EngineException(
                    Array.TrueForAll(RuntimeFiles, f => File.Exists(Path.Combine(system, f))) ? Faults.Engine : Faults.Runtime);
            }

            NativeLibrary.SetDllImportResolver(typeof(Engine).Assembly, (name, _, _) => name == Library ? handle : IntPtr.Zero);

            // It would write its progress to the pipe that the text goes back on.
            transcribe_log_set(&Ignore, IntPtr.Zero);

            var parts = stackalloc byte[Room];
            var where = Marshal.StringToCoTaskMemUTF8(folder);
            transcribe_backend_init_params_init(parts);
            *(IntPtr*)(parts + FolderAt) = where;

            // No graphics card. Waking one costs more than it saves on a sentence, and a bad
            // driver would bring the process down before it had loaded anything.
            *(uint*)(parts + AllowedAt) = ProcessorOnly;
            Check(transcribe_init_backends_ex(parts), Faults.Engine);
            Marshal.FreeCoTaskMem(where);
        }
        finally
        {
            EngineFiles.LetGo(held);
        }

        var load = stackalloc byte[Room];
        transcribe_model_load_params_init(load);
        *(int*)(load + BackendAt) = (int)ProcessorOnly;
        Check(transcribe_model_load_file(model, load, out var loaded), Faults.Model);

        // Measured: four is as fast as eight, and leaves the computer usable.
        var session = stackalloc byte[Room];
        transcribe_session_params_init(session);
        *(int*)(session + ThreadsAt) = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        Check(transcribe_session_init(loaded, session, out var made), Faults.Model);
        return new Engine(made);
    }

    /// <summary>What the engine needs that Windows does not always have.</summary>
    internal static readonly string[] RuntimeFiles = ["msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll"];

    /// <param name="language">Such as "hi-IN", or nothing to have it worked out.</param>
    internal string Run(ReadOnlySpan<short> sound, string language)
    {
        var samples = new float[sound.Length];
        for (var i = 0; i < samples.Length; i++) samples[i] = sound[i] / 32768f;

        var named = language.Length == 0 ? IntPtr.Zero : Marshal.StringToCoTaskMemUTF8(language);
        try
        {
            var how = stackalloc byte[Room];
            transcribe_run_params_init(how);
            *(IntPtr*)(how + LanguageAt) = named;

            var result = transcribe_run(_session, samples, samples.Length, how);
            if (result == TooShort) return "";
            Check(result, Faults.Engine);
            return (Marshal.PtrToStringUTF8(transcribe_full_text(_session)) ?? "").Trim();
        }
        finally
        {
            Marshal.FreeCoTaskMem(named);
            Array.Clear(samples);
        }
    }

    private static void Check(int result, string fault)
    {
        if (result != 0) throw new EngineException(result == OutOfMemory ? Faults.Memory : fault);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void Ignore(int level, byte* message, IntPtr context)
    {
    }

    [LibraryImport(Library)]
    private static partial void transcribe_log_set(delegate* unmanaged[Cdecl]<int, byte*, IntPtr, void> log, IntPtr context);

    [LibraryImport(Library)]
    private static partial void transcribe_backend_init_params_init(byte* parts);

    [LibraryImport(Library)]
    private static partial int transcribe_init_backends_ex(byte* parts);

    [LibraryImport(Library)]
    private static partial void transcribe_model_load_params_init(byte* load);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int transcribe_model_load_file(string path, byte* load, out IntPtr model);

    [LibraryImport(Library)]
    private static partial void transcribe_session_params_init(byte* session);

    [LibraryImport(Library)]
    private static partial int transcribe_session_init(IntPtr model, byte* parameters, out IntPtr session);

    [LibraryImport(Library)]
    private static partial void transcribe_run_params_init(byte* how);

    [LibraryImport(Library)]
    private static partial int transcribe_run(IntPtr session, [In] float[] samples, int count, byte* how);

    [LibraryImport(Library)]
    private static partial IntPtr transcribe_full_text(IntPtr session);
}
