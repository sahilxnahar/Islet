// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Preview.Tests;

/// <summary>When Space is for the preview, and when it is only a space.</summary>
internal static partial class Checks
{
    /// <summary>A keyboard, a clock, and whether the file list has the keyboard.</summary>
    private sealed class Keys
    {
        private readonly KeyRules _rules = new();

        internal long Now { get; set; } = 1_000_000;
        internal bool InList { get; set; } = true;
        internal bool Open { get; set; }
        internal int Asked { get; private set; }
        internal bool TookUp { get; private set; }

        internal KeyAnswer Down(int key, bool modifier = false) => _rules.Down(key, modifier, Now, () => { Asked++; return InList; }, Open);

        internal KeyAnswer Press(int key, bool modifier = false)
        {
            var answer = Down(key, modifier);
            TookUp = _rules.Up(key);
            return answer;
        }

        /// <summary>What Space asks for after these keys, each so long after the last.</summary>
        internal KeyAct After(string typed, long apart = 100)
        {
            foreach (var c in typed)
            {
                Now += apart;
                Press(char.ToUpperInvariant(c));
            }

            Now += apart;
            return Press(KeyRules.Space).Act;
        }
    }

    private static void SpaceChecks()
    {
        Is("Space on a file shows it", new Keys().Press(KeyRules.Space), new KeyAnswer(KeyAct.Show));
        Is("Space again closes it", new Keys { Open = true }.Press(KeyRules.Space), new KeyAnswer(KeyAct.Close));
        Is("anywhere but in the list of files it is a space", new Keys { InList = false }.Press(KeyRules.Space), default);
        Is("also with a preview open", new Keys { InList = false, Open = true }.Press(KeyRules.Space), default);
        Is("with Ctrl, Alt, Shift or the Windows key it means something else", new Keys().Press(KeyRules.Space, modifier: true), default);

        Is("typing \"my\" and then Space is typing", new Keys().After("my"), KeyAct.Nothing);
        Is("typing slowly too", new Keys().After("my", 1900), KeyAct.Nothing);
        Is("two seconds after the last letter it is not", new Keys().After("my", 2001), KeyAct.Show);
        Is("a number is typing", new Keys().After("2024"), KeyAct.Nothing);

        var keys = new Keys();
        keys.After("my");
        keys.Now += 1500;
        Is("after a space in a name, the next Space is still part of it", keys.Press(KeyRules.Space).Act, KeyAct.Nothing);
        keys.Now += 2001;
        Is("until nothing has been typed for two seconds", keys.Press(KeyRules.Space).Act, KeyAct.Show);

        foreach (var (key, name) in new[] { (0xBD, "a hyphen"), (0xDE, "a quotation mark"), (0x61, "1 on the number pad"), (0xE5, "an input method"), (KeyRules.Packet, "a character from another program"), (0x08, "Backspace") })
        {
            keys = new Keys();
            keys.Press(key);
            keys.Now += 500;
            Is($"{name} counts as typing", keys.Press(KeyRules.Space).Act, KeyAct.Nothing);
        }

        foreach (var (key, name) in new[] { (0x28, "an arrow"), (0x0D, "Enter"), (0x09, "Tab"), (0x24, "Home"), (KeyRules.Escape, "Escape") })
        {
            keys = new Keys();
            keys.Press('M');
            keys.Press(key);
            keys.Now += 100;
            Is($"{name} is the end of typing", keys.Press(KeyRules.Space).Act, KeyAct.Show);
        }

        keys = new Keys();
        Is("held down, Space counts once", (keys.Down(KeyRules.Space).Act, keys.Down(KeyRules.Space).Act, keys.Down(KeyRules.Space).Act), (KeyAct.Show, KeyAct.Nothing, KeyAct.Nothing));

        // Every key there is, in every state: a space is never kept from anybody.
        var taken = 0;
        foreach (var open in new[] { false, true })
            foreach (var inList in new[] { false, true })
                foreach (var modifier in new[] { false, true })
                    for (var key = 1; key < 255; key++)
                    {
                        keys = new Keys { Open = open, InList = inList };
                        if (key != KeyRules.Escape && (keys.Press(key, modifier).Take || keys.TookUp || keys.Press(KeyRules.Space).Take || keys.TookUp)) taken++;
                    }

        Is("no key but Escape is ever taken from File Explorer", taken, 0);
    }

    private static void KeyChecks()
    {
        var keys = new Keys { Open = true };
        Is("Escape closes a preview, and Explorer does not hear it", keys.Press(KeyRules.Escape), new KeyAnswer(KeyAct.Close, Take: true));
        Check("nor the key coming up again", keys.TookUp);
        keys.Open = false;
        Is("the next Escape is Explorer's", keys.Press(KeyRules.Escape), default);
        Check("both down and up", !keys.TookUp);
        Is("Escape while renaming is not for the preview", new Keys { Open = true, InList = false }.Press(KeyRules.Escape), default);
        Is("Ctrl+Escape is the Start menu", new Keys { Open = true }.Press(KeyRules.Escape, modifier: true), default);

        Is("an arrow goes on to Explorer, and the preview follows", new Keys { Open = true }.Press(0x27), new KeyAnswer(KeyAct.Follow));
        Is("without a preview it means nothing", new Keys().Press(0x27), default);

        keys = new Keys();
        for (var key = 1; key < 255; key++)
            if (key is not (KeyRules.Space or KeyRules.Escape)) keys.Press(key);
        Is("where the keyboard is gets asked for no other key", keys.Asked, 0);
    }
}
