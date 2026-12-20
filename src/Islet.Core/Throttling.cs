// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Core;

/// <summary>
/// Why the machine is slowing itself down, read without administrator.
///
/// Islet cannot control this laptop's fans and never will: the BIOS WMI that
/// sets a fan level needs administrator on every HP board, and the embedded
/// controller is reachable only through a kernel driver, which this project
/// will not ship. That is settled. What is left is the next most useful thing,
/// and arguably the more useful one — telling the person *why* the machine has
/// gone slow, instead of leaving them to guess between a hot CPU, a power cap
/// and a background process.
///
/// Two counters in the same "Thermal Zone Information" set that already gives
/// the CPU zone temperature, and on the same unelevated footing:
///
///   Throttle Reasons   A bit field. Zero means nothing is holding the
///                      processor back.
///   % Passive Limit    How much of the available performance the passive
///                      cooling policy is still allowing. 100 means no
///                      passive limit is being applied; below that, the
///                      platform is trading speed for heat.
///
/// Both are read-only, need no elevation, and touch nothing the vendor's own
/// thermal services own, so this cannot fight HP's stack or Intel's the way a
/// fan write would.
///
/// The bit meanings are not documented by Microsoft as a public contract. They
/// come from the ACPI processor throttling model, and a value this code does
/// not recognise is reported as unknown rather than guessed at — saying "the
/// platform is limiting the processor, reason 0x40" is honest, while inventing
/// a label for it is not.
/// </summary>
public static partial class Throttling
{
    /// <summary>A reading, or null for each part the machine would not answer.</summary>
    /// <param name="Reasons">The raw bit field, or null if unavailable.</param>
    /// <param name="PassiveLimitPercent">
    /// Percentage of performance the passive cooling policy still allows, or null.
    /// </param>
    public readonly record struct Reading(uint? Reasons, double? PassiveLimitPercent)
    {
        /// <summary>True when something is measurably holding the processor back.</summary>
        public bool IsThrottled =>
            (Reasons is > 0) || (PassiveLimitPercent is { } p && p < 99.5);

        /// <summary>
        /// A sentence for a person, or null when nothing is limiting the machine.
        /// Deliberately plain: this is read by someone wondering why their laptop
        /// feels slow, not by someone debugging ACPI.
        /// </summary>
        public string? Describe()
        {
            if (!IsThrottled) return null;

            var parts = new List<string>();

            if (Reasons is { } r && r != 0)
            {
                var named = Explain(r);
                parts.Add(named.Count > 0
                    ? string.Join(", ", named)
                    : $"the platform is limiting the processor (reason 0x{r:X})");
            }

            if (PassiveLimitPercent is { } p && p < 99.5)
            {
                parts.Add($"passive cooling is allowing {p:0.#}% of full speed");
            }

            return string.Join("; ", parts);
        }
    }

    /// <summary>
    /// Known bits of the throttle reason field. Anything not listed here is left
    /// to the caller to report as a raw value rather than mislabelled.
    /// </summary>
    private static List<string> Explain(uint reasons)
    {
        var found = new List<string>();
        if ((reasons & 0x1) != 0) found.Add("the processor is too hot");
        if ((reasons & 0x2) != 0) found.Add("a power budget is being enforced");
        if ((reasons & 0x4) != 0) found.Add("the current limit was reached");
        if ((reasons & 0x8) != 0) found.Add("the system is on a reduced power policy");
        return found;
    }

    private const string ReasonsPath = @"\Thermal Zone Information(*)\Throttle Reasons";
    private const string PassivePath = @"\Thermal Zone Information(*)\% Passive Limit";

    /// <summary>
    /// Reads both counters. Never throws: a machine that does not expose them —
    /// and plenty will not — gives a reading with nulls in it, which the caller
    /// shows as "not available" rather than as "nothing is throttling". Those are
    /// different statements and conflating them would be a lie by omission.
    /// </summary>
    public static Reading Read()
    {
        var reasons = FirstValue(ReasonsPath);
        var passive = FirstValue(PassivePath);
        return new Reading(reasons is { } r ? (uint)Math.Max(0, Math.Round(r)) : null, passive);
    }

    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;

    /// <summary>
    /// The first instance's value for a wildcard counter path. This board exposes
    /// exactly one thermal zone, \_tz.tz01, so "first" and "only" coincide here;
    /// a board with several would need the caller to say which, and this returns
    /// the first rather than silently summing or averaging them.
    /// </summary>
    private static double? FirstValue(string path)
    {
        nint query = 0;
        try
        {
            if (PdhOpenQuery(null, 0, out query) != 0) return null;
            if (PdhAddEnglishCounter(query, path, 0, out var counter) != 0) return null;
            if (PdhCollectQueryData(query) != 0) return null;

            uint size = 0;
            if (PdhGetFormattedCounterArray(counter, PdhFmtDouble, ref size, out _, 0) != PdhMoreData)
            {
                return null;
            }

            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArray(counter, PdhFmtDouble, ref size, out var count, buffer) != 0
                    || count == 0)
                {
                    return null;
                }

                var item = Marshal.PtrToStructure<CounterValueItem>(buffer);
                return item.Status != 0 ? null : item.Value;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            // Closing a query that failed to open is not interesting, and there is
            // nothing useful to do if the close itself fails.
            if (query != 0) _ = PdhCloseQuery(query);
        }
    }

    /// <summary>PDH_FMT_COUNTERVALUE_ITEM_W: pointer, status, padding, double.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct CounterValueItem
    {
        public nint Name;
        public uint Status;
        private readonly uint _padding;
        public double Value;
    }

    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhOpenQuery(string? dataSource, nint userData, out nint query);

    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhAddEnglishCounter(nint query, string path, nint userData, out nint counter);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCollectQueryData(nint query);

    [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static partial uint PdhGetFormattedCounterArray(
        nint counter, uint format, ref uint bufferSize, out uint itemCount, nint buffer);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCloseQuery(nint query);
}
