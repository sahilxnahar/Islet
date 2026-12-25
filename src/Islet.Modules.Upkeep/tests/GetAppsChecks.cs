// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Upkeep.Tests;

/// <summary>Reading what winget found, and a list of apps from another computer.</summary>
internal static class GetAppsChecks
{
    internal static void Run(Action<string, bool> check)
    {
        Console.WriteLine();
        Console.WriteLine("Getting apps");

        Searches(check);
        Ids(check);
        Lists(check);
    }

    private static void Searches(Action<string, bool> check)
    {
        // As winget 1.30.320 printed it, with a row whose name is in Japanese moved
        // the way winget moves it: two columns for each character, so fewer characters.
        const string table = """
            Name                Id                         Version    Match
            ----------------------------------------------------------------------
            VLC media player    VideoLAN.VLC               3.0.24     Moniker: vlc
            wcap                mmozeiko.wcap              2025.11.27 Tag: vlc
            日本語の再生           Example.Player             1.0        Tag: vlc
            Streamlink          Streamlink.Streamlink      Nightly    Tag: vlc
            A long one          Somebody.WithAVeryLongNam… 2.0        Tag: vlc
            <additional entries truncated due to result limit>
            """;

        var (found, unreadable) = WingetTable.ParseSearch(table);

        check("four rows are read", found.Count == 4);
        check("the first with its id", found[0] is { Name: "VLC media player", Id: "VideoLAN.VLC", Version: "3.0.24" });
        check("a version with no digit in it does not end the table", found.Exists(f => f.Id == "Streamlink.Streamlink"));
        check("a row that has slid along is not guessed at", unreadable == 1 && !found.Exists(f => f.Name.StartsWith('日')));
        check("an id that was cut short is kept, and marked", found[3].IdIsTruncated);

        check("no answer is no apps", WingetTable.ParseSearch("No package found matching input criteria.").Found.Count == 0);
        check("and nor is nothing at all", WingetTable.ParseSearch(null).Found.Count == 0);

        var offers = InstallView.Offers(found, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "videolan.vlc" });
        check("an app that is here is marked and cannot be ticked", offers[0] is { IsHere: true, CanInstall: false });
        check("one that is not can be", offers[1].CanInstall);
        check("one with half an id cannot", !offers[3].CanInstall);

        check("nothing found says so", InstallView.Counted(0, "zzz").Contains("zzz", StringComparison.Ordinal));
        check("what happened, all of it", InstallView.Finished(1, 2, ["Paint"]) is { } said &&
            said.StartsWith("1 app installed. 2 apps were on this PC already. Not installed: Paint.", StringComparison.Ordinal));
        check("and no more than happened", InstallView.Finished(3, 0, []) == "3 apps installed.");
        check("one is one", InstallView.Counted(1, "a") == "1 app found.");
    }

    private static void Ids(Action<string, bool> check)
    {
        check("an ordinary id", AppList.IsPackageId("VideoLAN.VLC"));
        check("one with a plus and a hyphen", AppList.IsPackageId("Notepad++.Notepad-Plus+"));

        foreach (var bad in (string?[])[null, "", "VLC", "--override", "-x.y", "a b.c", "a.b;c", "a.b\"", @"..\evil.exe", "a.b\n",
                     "A." + new string('b', AppList.LongestId)])
        {
            check($"refused: {(bad is null ? "nothing" : bad.Trim()[..Math.Min(bad.Trim().Length, 20)])}", !AppList.IsPackageId(bad));
        }

        check("installing something that is not an id starts nothing", !WingetRunner.Install("--override", null).Succeeded);
    }

    private static void Lists(Action<string, bool> check)
    {
        const string list = """
            {
              "Sources": [
                { "Packages": [ { "PackageIdentifier": "VideoLAN.VLC" }, { "PackageIdentifier": "videolan.vlc" },
                                { "PackageIdentifier": "--source" }, { "Version": "1" }, 7 ],
                  "SourceDetails": { "Name": "winget", "Argument": "https://cdn.winget.microsoft.com/cache" } },
                { "Packages": [ { "PackageIdentifier": "Some.App" } ],
                  "SourceDetails": { "Name": "somebody", "Argument": "https://example.com" } },
                { "Packages": 3 }
              ],
              "WinGetVersion": "1.30.320"
            }
            """;

        var read = AppList.Read(list);
        check("one app out of a list with rubbish in it", read is { Ids: ["VideoLAN.VLC"] });
        check("and what was refused is counted, another source among it", read?.Refused == 4);

        check("no sources is not a list", AppList.Read("{}") is null);
        check("nor is an array", AppList.Read("[]") is null);
        check("nor is something that is not JSON", AppList.Read("hello") is null);
        check("nor is an empty file", AppList.Read("") is null);
        var leftOut = AppList.LeftOut(
            "Installed package is not available from any source: VLC media player\r\n" +
            "Installed package is not available from any source: VLC media player\r\n" +
            "Installed package is not available from any source: Tool: the second\r\nDone\r\n");
        check("the apps winget left out, once each", leftOut.SequenceEqual(["VLC media player", "Tool: the second"]));

        var added = AppList.Read(AppList.With(list, ["Git.Git", "videolan.vlc", "--bad", "Git.Git"]));
        check("an app put into a list is in it, once", added is { Ids: ["VideoLAN.VLC", "Git.Git"] });
        check("and what was there stays", added?.Refused == 4);

        // VLC is here and the export did not know. Only what it did not know is asked for.
        var askedFor = new System.Collections.Concurrent.ConcurrentBag<string>();
        var told = 0;
        var here = WingetRunner.InstalledOf(
            ["Git.Git", "VideoLAN.VLC", "Not.Here"],
            new HashSet<string>(["git.git", "Other.App"], StringComparer.OrdinalIgnoreCase),
            id => { askedFor.Add(id); return id == "VideoLAN.VLC"; },
            (_, of) => { if (of == 2) Interlocked.Increment(ref told); });
        check("an app the export missed is found by asking", here.SetEquals(["Git.Git", "VideoLAN.VLC"]));
        check("and only those it missed are asked for", askedFor.Order().SequenceEqual(["Not.Here", "VideoLAN.VLC"]) && told == 2);

        check("a list of nothing is a list", AppList.Read("""{"Sources":[]}""") is { Ids.Count: 0, Refused: 0 });
    }
}
