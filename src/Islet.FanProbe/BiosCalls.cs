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
/// So writes are not merely "not called here" — they are **unrepresentable**.
/// Every call goes through <see cref="Read"/>, which refuses any command type not
/// in <see cref="AllowedReads"/>. There is no method in this file that can send an
/// arbitrary opcode, and adding one would mean deliberately defeating the guard.
/// </summary>
internal static class BiosCalls
{
    private const string Namespace = @"root\wmi";

    /// <summary>The shared secret the firmware expects: the ASCII bytes "SECU".</summary>
    private static readonly byte[] Sign = [0x53, 0x45, 0x43, 0x55];

    /// <summary>The constant the read operations use.</summary>
    private const uint ReadCommand = 0x20008;

    /// <summary>
    /// The complete set of command types this program may send. Read operations
    /// only. Anything absent cannot be sent at all.
    ///
    /// Deliberately excluded, and listed so nobody adds one back by accident:
    ///   0x2E set fan level · 0x32 set fan table · 0x1A set fan mode
    ///   0x29 set CPU power · 0x27 set max fan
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
    /// Sends one read command. Throws if asked for anything outside the allowlist,
    /// which is the whole point of the allowlist.
    /// </summary>
    internal static Reply Read(uint commandType, byte[]? data, int outputSize)
    {
        if (!AllowedReads.Contains(commandType))
        {
            throw new InvalidOperationException(
                $"Command type 0x{commandType:X2} is not a permitted read. This program does not write to the BIOS.");
        }

        if (outputSize is not (0 or 4 or 128 or 1024 or 4096))
            throw new ArgumentOutOfRangeException(nameof(outputSize), outputSize, "Not a valid hpqBIOSInt size.");

        var scope = new ManagementScope(Namespace);
        scope.Connect();

        using var inClass = new ManagementClass(scope, new ManagementPath("hpqBDataIn"), null);
        using var inData = inClass.CreateInstance()
            ?? throw new InvalidOperationException("Could not create an hpqBDataIn instance.");

        inData["Sign"] = Sign;
        inData["Command"] = ReadCommand;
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
