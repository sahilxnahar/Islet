// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Management;
using System.Text;

namespace Islet.FanProbe;

/// <summary>
/// Read-only calls into HP's BIOS WMI interface.
///
/// The wire format comes from OmenHwCtl (GeographicCone), which is where the
/// research into this interface was done. It is not documented by HP, and the
/// values were observed on particular machines rather than published — so none of
/// this is a contract, and a board that has never been tested may answer
/// differently or not at all.
///
/// SAFETY, and the reason this class is shaped the way it is:
///
/// The same interface that reads a fan speed also sets one. Set fan level is
/// 0x2E, one away from get fan level at 0x2D; set fan table is 0x32; set fan mode
/// is 0x1A. A typo in a hex literal is the difference between asking a laptop
/// about its fans and telling them what to do.
///
/// This file used to make writes unrepresentable. It no longer does. The owner of
/// this machine asked for fan speed control, twice, having been told the risk both
/// times — so two write opcodes are now reachable, and exactly two.
///
/// The gate was not removed to get there; it was split in two.
/// <see cref="Read"/> accepts only the eight opcodes in
/// <see cref="AllowedReads"/>. <see cref="Write"/> accepts only the two in
/// <see cref="AllowedWrites"/>. Neither will send the other's list, so the 0x2D /
/// 0x2E confusion this comment has always warned about now needs two mistakes
/// rather than one: a wrong digit AND the wrong method. There is still no path
/// here that can send an arbitrary opcode.
///
/// Note, before anything is added to the write list: as of the bring-up on board
/// 8BB2, NO WRITE OPCODE HAS EVER BEEN SENT TO THIS MACHINE. The reason is in
/// FAN-CONTROL.md — 0x2D does not report a live fan speed here, so there is no way
/// to confirm that a write did anything. The gate is open; nothing has walked
/// through it.
/// </summary>
internal static class BiosCalls
{
    private const string Namespace = @"root\wmi";

    /// <summary>The shared secret the firmware expects: the ASCII bytes "SECU".</summary>
    private static readonly byte[] Sign = [0x53, 0x45, 0x43, 0x55];

    /// <summary>
    /// The outer command constant. The same value carries both directions: what
    /// makes a call a read or a write is the command type and the output size, not
    /// this. OmenMon calls it <c>Cmd.Default</c>.
    /// </summary>
    private const uint DefaultCommand = 0x20008;

    /// <summary>
    /// The complete set of command types <see cref="Read"/> may send. Reads only.
    /// A write opcode listed here would be a bug; see <see cref="AllowedWrites"/>.
    /// </summary>
    private static readonly HashSet<uint> AllowedReads =
    [
        0x10, // fan count
        0x23, // temperature
        0x26, // max fan status
        0x28, // system design data
        0x2C, // fan type
        0x2D, // fan level (get — NOT 0x2E)
        0x2F, // fan table (get — NOT 0x32)
        0x35, // thermal throttling status
    ];

    /// <summary>
    /// The complete set of command types <see cref="Write"/> may send. Two, each
    /// one here because a named feature needs it and for no other reason:
    ///
    ///   0x2E  set fan level — the percentage slider. Four bytes: CPU fan level,
    ///         GPU fan level, 0, 0. 0xFF in both is OmenMon's own "give it back",
    ///         and is how this program lets go.
    ///
    ///   0x27  set max fan — the "max fans" toggle, which has to work whatever the
    ///         percentage says. One byte of payload: 1 on, 0 off. This is HP's own
    ///         max-fan flag, the same one the hardware's Omen key sets, so it is
    ///         the firmware's definition of maximum rather than this program's.
    ///
    /// Deliberately refused, and the reason, so that nobody completes the set out
    /// of a sense of symmetry:
    ///
    ///   0x1A  set fan mode — plausibly needed before 0x2E so that the embedded
    ///         controller accepts a manual level at all; OmenMon ships that as an
    ///         option (FanLevelNeedManual) and has it OFF by default, so on most
    ///         boards a bare level is enough. It is not here because nothing has
    ///         demonstrated this board needs it, and because there is no read
    ///         opcode for the fan mode: writing one means changing a performance
    ///         profile — power limits included — with no way to discover what it
    ///         was beforehand and no way to put it back. A fan slider does not get
    ///         to quietly change a CPU power limit. If bring-up ever shows a bare
    ///         level does not stick, add it back here with that evidence attached.
    ///
    ///   0x32  set fan table — would rewrite the firmware's own temperature-to-fan
    ///         curve, which is the thing requirement four exists to defer to. Worse,
    ///         OmenMon's source says of it: "Updating the table yields no error but
    ///         takes no effect … This appears to be a desktop-only functionality".
    ///         A write that reports success and may or may not have done something
    ///         to a persistent curve is the worst possible write to allow.
    ///
    ///   0x29  set CPU power limit — nothing here needs it, and it is not fans.
    /// </summary>
    private static readonly HashSet<uint> AllowedWrites =
    [
        0x27, // set max fan
        0x2E, // set fan level (NOT 0x2D, which is the read)
    ];

    internal sealed record Reply(uint ReturnCode, byte[]? Data)
    {
        public bool Ok => ReturnCode == 0;

        /// <summary>
        /// The firmware's own way of saying "I do not implement that", which is a
        /// perfectly good answer and not a fault.
        /// </summary>
        public string Describe() => ReturnCode switch
        {
            0 => "ok",
            0x03 => "not available on this board",
            0x05 => "buffer size wrong",
            _ => "error " + ReturnCode.ToString(CultureInfo.InvariantCulture),
        };
    }

    /// <summary>
    /// Sends one read command. Throws if asked for anything outside
    /// <see cref="AllowedReads"/>, which is the whole point of the allowlist.
    /// </summary>
    internal static Reply Read(uint commandType, byte[]? data, int outputSize)
    {
        if (!AllowedReads.Contains(commandType))
        {
            throw new InvalidOperationException(
                $"Command type 0x{commandType:X2} is not a permitted read. "
                + "Reads and writes have separate allowlists; this one is for reads.");
        }

        return Send(commandType, data, outputSize);
    }

    /// <summary>
    /// Sends one write command — one of the three in <see cref="AllowedWrites"/>,
    /// and nothing else, ever.
    ///
    /// Writes always use output size 0 (<c>hpqBIOSInt0</c>), the way OmenMon sends
    /// them: a write that asked for an output buffer would be a different call
    /// shape than the one these opcodes were observed working with.
    /// </summary>
    internal static Reply Write(uint commandType, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (!AllowedWrites.Contains(commandType))
        {
            throw new InvalidOperationException(
                $"Command type 0x{commandType:X2} is not a permitted write. "
                + "Only 0x1A set fan mode, 0x27 set max fan and 0x2E set fan level may be written.");
        }

        // Every one of the three takes exactly four bytes. A short buffer here would
        // leave the firmware reading whatever follows it.
        if (data.Length != 4)
        {
            throw new ArgumentOutOfRangeException(
                nameof(data), data.Length, "Every permitted write takes exactly four bytes.");
        }

        return Send(commandType, data, outputSize: 0);
    }

    /// <summary>
    /// The one place a command actually leaves this process. Private, and reached
    /// only through <see cref="Read"/> or <see cref="Write"/>, each of which has
    /// already decided that this particular opcode is one it is allowed to send.
    /// </summary>
    private static Reply Send(uint commandType, byte[]? data, int outputSize)
    {
        if (outputSize is not (0 or 4 or 128 or 1024 or 4096))
            throw new ArgumentOutOfRangeException(nameof(outputSize), outputSize, "Not a valid hpqBIOSInt size.");

        var scope = new ManagementScope(Namespace);
        scope.Connect();

        using var inClass = new ManagementClass(scope, new ManagementPath("hpqBDataIn"), null);
        using var inData = inClass.CreateInstance()
            ?? throw new InvalidOperationException("Could not create an hpqBDataIn instance.");

        inData["Sign"] = Sign;
        inData["Command"] = DefaultCommand;
        inData["CommandType"] = commandType;
        inData["Size"] = (uint)(data?.Length ?? 0);
        if (data is not null) inData["hpqBData"] = data;

        using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM hpqBIntM"));
        using var results = searcher.Get();

        var instance = results.Cast<ManagementObject>().FirstOrDefault()
            ?? throw new InvalidOperationException("hpqBIntM has no instances.");

        using (instance)
        {
            var method = "hpqBIOSInt" + outputSize.ToString(CultureInfo.InvariantCulture);

            using var inParams = instance.GetMethodParameters(method);
            inParams["InData"] = inData;

            using var outParams = instance.InvokeMethod(method, inParams, null);
            if (outParams is null) throw new InvalidOperationException($"{method} returned nothing.");

            var outObject = outParams["OutData"] as ManagementBaseObject
                ?? throw new InvalidOperationException("OutData was missing from the reply.");

            using (outObject)
            {
                var code = Convert.ToUInt32(outObject["rwReturnCode"], CultureInfo.InvariantCulture);
                var payload = outObject["Data"] as byte[];
                return new Reply(code, payload);
            }
        }
    }

    internal static string Hex(byte[]? bytes, int take = 24)
    {
        if (bytes is null || bytes.Length == 0) return "(no data)";

        var sb = new StringBuilder();
        for (var i = 0; i < Math.Min(take, bytes.Length); i++)
            sb.Append(CultureInfo.InvariantCulture, $"{bytes[i]:X2} ");

        if (bytes.Length > take) sb.Append(CultureInfo.InvariantCulture, $"… ({bytes.Length} bytes)");
        return sb.ToString().TrimEnd();
    }
}
