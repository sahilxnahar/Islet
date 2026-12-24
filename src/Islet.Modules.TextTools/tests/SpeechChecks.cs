// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.TextTools.Tests;

/// <summary>Reading aloud, without a sound.</summary>
internal static partial class Checks
{
    private static readonly Voice Heera = new("heera", "Microsoft Heera", "en-IN"), Hazel = new("hazel", "Microsoft Hazel", "en-GB"), Kalpana = new("kalpana", "Microsoft Kalpana", "hi-IN"), Zira = new("zira", "Microsoft Zira", "en-US");

    private static void SentenceChecks()
    {
        static string Cut(string text) => string.Join(" | ", Sentences.In(text));
        Is("sentences", Cut("One. Two! Is it? \"Yes.\" No"), "One. | Two! | Is it? | \"Yes.\" | No");
        Is("a doctor does not end one, nor do initials", Cut("Dr. Rao met R. K. Narayan. They spoke."), "Dr. Rao met R. K. Narayan. | They spoke.");
        Is("nor does a figure", Cut("It costs 3.50 today. Good."), "It costs 3.50 today. | Good.");
        Is("Hindi ends with a danda", Cut("यह एक वाक्य है। यह दूसरा है।"), "यह एक वाक्य है। | यह दूसरा है।");
        Is("a line that a PDF broke goes on", Cut("this goes\non here\nNew one"), "this goes on here | New one");
        Is("a row of dashes is not read", Cut("Hello.\n-----\nBye."), "Hello. | Bye.");
        var long_ = Sentences.In(string.Concat(Enumerable.Repeat("no stop at all ", 200))).ToList();
        Check("without a full stop it is cut anyway, and nothing is lost", long_.TrueForAll(s => s.Length <= Sentences.Longest) && string.Join(' ', long_) == string.Concat(Enumerable.Repeat("no stop at all ", 200)).Trim());
        var began = System.Diagnostics.Stopwatch.GetTimestamp();
        var many = Sentences.In(string.Concat(Enumerable.Repeat("A sentence of a book. ", 20_000))).Count();
        Check("a long book", many == 20_000 && System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds < 3);
        _ = Sentences.In(new string('a', 400_000)).Count();
        Check("one word without end", System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds < 6);

        Is("English", Tongue.Of("This is the first of them."), "en");
        Is("Hindi", Tongue.Of("यह पहला है।"), "hi");
        Is("Hindi with an English word in it", Tongue.Of("मेरा laptop बहुत धीमा चल रहा है"), "hi");
        Is("German", Tongue.Of("Das ist nicht der richtige Weg für uns"), "de");
        Is("two words do not say", Tongue.Of("Grand Hotel"), null);
        Is("a number does not say", Tongue.Of("42"), null);
    }

    private static void VoiceChecks()
    {
        var none = new Dictionary<string, string>();
        Is("from this part of the world first", Voices.For("en", [Zira, Heera, Hazel], none)?.Id, "hazel");
        Is("the one that was chosen before that", Voices.For("en", [Zira, Heera, Hazel], new Dictionary<string, string> { ["en"] = "heera" })?.Id, "heera");
        Is("one that was chosen and has gone", Voices.For("en", [Zira], new Dictionary<string, string> { ["en"] = "heera" })?.Id, "zira");
        Is("no voice for Hindi is no voice, and not an English one", Voices.For("hi", [Zira, Heera], none), null);
        Is("a language nobody could tell gets the one of Windows", Voices.For(null, [Kalpana, Zira], none)?.Id, "zira");
        Is("the numbers in the registry", (Voices.LanguageOf("4009"), Voices.LanguageOf("409;9"), Voices.LanguageOf("439"), Voices.LanguageOf("zz"), Voices.LanguageOf(null)), ("en-IN", "en-US", "hi-IN", null, null));
        Check("the voices of this Windows are read without an error", Voices.Installed() is { } here && here.TrueForAll(v => v.Id.StartsWith("HKEY_", StringComparison.Ordinal)));
        Is("a voice says who and where", Heera.Described, "Heera, India");
        Is("the engine's speeds", (Sapi.Rate(1), Sapi.Rate(0.01) >= -10, Sapi.Rate(50) <= 10, Sapi.Rate(2) > Sapi.Rate(1.5)), (0, true, true, true));
    }

    private static void ReaderChecks()
    {
        PretendSpeaker? speaker = null;
        var opened = 0;
        IReadOnlyList<Voice> installed = [Heera, Kalpana];
        var options = new TextToolsOptions();
        var reader = new Reader(() =>
        {
            opened++;
            return speaker = new PretendSpeaker();
        }, () => installed, options, static action => action());
        Check("no engine until there is something to read", opened == 0 && reader.State == Reading.Nothing);

        reader.Start("This is the first one. यह दूसरा है। And this is the last.");
        Check("it starts with the first sentence", reader is { State: Reading.Reading, At: 0, Count: 3, Sentence: "This is the first one." } && speaker!.Said is [{ Text: "This is the first one.", Voice.Id: "heera" }]);
        speaker!.Finish();
        Check("the next one is Hindi, and has a Hindi voice", speaker.Said[^1] is { Text: "यह दूसरा है।", Voice.Id: "kalpana" } && reader.At == 1);
        reader.Pause();
        Check("pause", reader.State == Reading.Paused && speaker.IsPaused);
        reader.Toggle();
        Check("and go on, from the middle and not from the start", reader.State == Reading.Reading && !speaker.IsPaused && speaker.Said.Count == 2);
        reader.Step(-1);
        Check("back a sentence", reader.At == 0 && speaker.Said.Count == 3);
        reader.Step(-1);
        Check("and not before the first", speaker.Said.Count == 3);
        var late = speaker.Late;
        reader.Step(1);
        late(true);
        Check("the end of the one that was skipped changes nothing", reader.At == 1 && speaker.Said.Count == 4);
        options.Speed = 1.5;
        reader.Again();
        Check("another speed starts the sentence again", speaker.Said[^1] is { Speed: 1.5, Text: "यह दूसरा है।" });
        reader.Pause();
        speaker.Finish();
        Check("paused in the moment between two sentences: the next one waits", reader is { State: Reading.Paused, At: 2 } && speaker.Said.Count == 5);
        reader.Resume();
        Check("and is read afterwards", reader.State == Reading.Reading && speaker.Said[^1].Text == "And this is the last.");
        speaker.Finish();
        Check("at the end the engine is let go of, and so is the text", reader is { State: Reading.Nothing, Count: 0, Sentence: "" } && !speaker.IsOpen);

        reader.Start("One of the things. Two of the things.");
        reader.Stop();
        Check("stop lets go of both too", reader is { State: Reading.Nothing, Count: 0 } && !speaker.IsOpen);

        installed = [Heera];
        reader.Start("यह हिन्दी है।");
        Check("no Hindi voice: it says so, names the language, and loads no engine", reader is { State: Reading.Trouble, NeedsVoice: true } && reader.Message.Contains("Hindi", StringComparison.Ordinal) && opened == 2, reader.Message);
        reader.Start("This is one of them. यह हिन्दी है। And that was it.");
        Check("part of it Hindi: the rest is read, and it says what is left out", reader is { State: Reading.Reading, Count: 2 } && reader.Message.StartsWith("1 sentence is left out", StringComparison.Ordinal), reader.Message);
        speaker.Finish();
        speaker.Finish();
        Check("and again at the end", reader is { State: Reading.Trouble, NeedsVoice: true } && !speaker.IsOpen);
        reader.Stop();
        installed = [];
        reader.Start("Hello to all of you.");
        Check("no voice at all", reader is { State: Reading.Trouble, NeedsVoice: true }, reader.Message);
        installed = [Heera];
        reader.Start(" -- ");
        Check("no words", reader is { State: Reading.Trouble, NeedsVoice: false });
        reader.Start("This is the one.");
        speaker.Finish(good: false);
        Check("no sound: it says so", reader is { State: Reading.Trouble, NeedsVoice: false } && !speaker.IsOpen, reader.Message);
        reader.Start("SECRET words of the first text. More of it.");
        var old = speaker;
        reader.Start("Another text.");
        Check("another text takes the place of the first", !old.IsOpen && reader is { Count: 1, Sentence: "Another text." });
        reader.Dispose();
        Check("switched off, it is quiet", !speaker.IsOpen);

        var broken = new Reader(static () => throw new InvalidOperationException(), () => installed, options, static action => action());
        broken.Start("This is it.");
        Is("an engine that does not start", broken.State, Reading.Trouble);
    }
}
