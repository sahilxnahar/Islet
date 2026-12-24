// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Islet.Languages.Tests;

/// <summary>
/// <c>measure &lt;how many sentences&gt; [language]</c>: what the first sentence costs, in a
/// process that has done nothing else, and what each one after it does.
///
/// The files are made up, to the size all of Islet will come to: 4,700 sentences in forty
/// files, each about as long as the real ones, in Devanagari.
/// </summary>
internal static class Measure
{
    internal static int Run(string[] args)
    {
        var count = int.Parse(args[1], CultureInfo.InvariantCulture);
        var language = args.Length > 2 ? args[2] : "hi";
        var folder = Path.Combine(Path.GetTempPath(), "islet-languages-" + Guid.NewGuid().ToString("N"));
        long bytes = 0;

        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "hi"));
            foreach (var file in Enumerable.Range(0, count).GroupBy(static i => i % 40))
            {
                var text = new StringBuilder("msgid \"\"\nmsgstr \"\"\n\"Language: hi\\n\"\n\"Plural-Forms: nplurals=2; plural=n>1;\\n\"\n");
                foreach (var i in file)
                {
                    text.Append(CultureInfo.InvariantCulture, $"\n#: Somewhere.cs\nmsgid \"Sentence {i} of the ones that Islet has to say, with {{value}} in it.\"\nmsgstr \"वाक्य {i} जो Islet को कहना है, और जिसमें {{value}} आता है।\"\n");
                }

                var path = Path.Combine(folder, "hi", $"{file.Key}.po");
                File.WriteAllText(path, text.ToString());
                bytes += new FileInfo(path).Length;
            }

            // The antivirus reads a new file through the first time anybody opens it. That is a
            // cost of the first start after an update, whatever is in the files, so it is timed
            // on its own rather than put down to translating.
            var scanning = Stopwatch.GetTimestamp();
            foreach (var path in Directory.GetFiles(Path.Combine(folder, "hi"))) _ = File.ReadAllBytes(path).Length;
            var scanned = Stopwatch.GetElapsedTime(scanning).TotalMilliseconds;

            LanguageChoice.Folder = folder;
            LanguageChoice.Chosen = language;

            var before = GC.GetTotalMemory(forceFullCollection: true);
            var began = Stopwatch.GetTimestamp();
            var value = 5;
            var said = Tr($"Sentence {7} of the ones that Islet has to say, with {value} in it.");
            var first = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            var kept = GC.GetTotalMemory(forceFullCollection: true) - before;

            const int Times = 200_000;
            for (var i = 0; i < 50_000; i++) _ = Tr($"Sentence 7 of the ones, with {value} in it.").Length + Tr("Break over").Length;

            var plain = Each(static () => Tr("Break over").Length);
            var filled = Each(() => Tr($"Sentence 7 of the ones, with {value} in it.").Length);
            var ordinary = Each(() => $"Sentence 7 of the ones, with {value} in it.".Length);

            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{language}, {count} sentences, {bytes / 1024.0:n0} KB of files, read for the first time in {scanned:n0} ms: first sentence {first:n1} ms, {kept / 1024.0:n0} KB kept; then {plain:n0} ns plain, {filled:n0} ns with a value, {ordinary:n0} ns for the same $\"\" without Tr"));
            GC.KeepAlive(said);

            static double Each(Func<int> what)
            {
                var began = Stopwatch.GetTimestamp();
                for (var i = 0; i < Times; i++) _ = what();
                return Stopwatch.GetElapsedTime(began).TotalNanoseconds / Times;
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        return 0;
    }
}
