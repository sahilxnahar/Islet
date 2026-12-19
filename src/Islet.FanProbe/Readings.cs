// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text.Json.Serialization;

namespace Islet.FanProbe;

/// <summary>
/// One sample of what the firmware will tell us. Every field is nullable because
/// "this board does not answer that" is a normal, common result, and a zero would
/// be a lie.
/// </summary>
public sealed record Readings(
    int? FanCount,
    int? Fan1Rpm,
    int? Fan2Rpm,
    double? ThermalZoneC,
    bool? MaxFan,
    string? Error);

[JsonSerializable(typeof(Readings))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class ReadingsJson : JsonSerializerContext;
