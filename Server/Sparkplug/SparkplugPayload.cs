// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Globalization;
using Gaeco.IotMqtt.Sparkplug.Protobuf;

namespace Gaeco.IotMqtt.Sparkplug;

/// <summary>
/// A decoded Sparkplug payload, independent of the wire format. What the host application works with:
/// a different payload convention only needs another <see cref="ISparkplugDecoder"/> (UC-12 BR-08).
/// </summary>
/// <param name="Timestamp">Payload timestamp (send time).</param>
/// <param name="Seq">Sequence number 0-255; absent in NDEATH.</param>
/// <param name="Metrics">The metrics in payload order.</param>
public sealed record SparkplugPayload(DateTimeOffset? Timestamp, ulong? Seq, IReadOnlyList<SparkplugMetric> Metrics)
{
    /// <summary>The <c>bdSeq</c> metric of an NBIRTH/NDEATH (Sparkplug 3.0, 6.4.6).</summary>
    public ulong? BdSeq => Metrics.FirstOrDefault(m => m.Name == SparkplugMetric.BdSeqName)?.Value.Integer is { } v ? (ulong)v : null;
}

/// <summary>One metric. <see cref="Name"/> is set in a birth, later messages may carry only the <see cref="Alias"/>.</summary>
public sealed record SparkplugMetric(
    string? Name,
    ulong? Alias,
    DataType DataType,
    SparkplugValue Value,
    DateTimeOffset? Timestamp,
    IReadOnlyDictionary<string, string> Properties)
{
    public const string BdSeqName = "bdSeq";

    /// <summary>The node control metric a host writes to request a new birth (Sparkplug 3.0, 6.4.17).</summary>
    public const string RebirthName = "Node Control/Rebirth";

    /// <summary>Metrics a host does not turn into data points: bdSeq and the node/device control metrics.</summary>
    public bool IsControl => Name is not null && IsControlName(Name);

    public static bool IsControlName(string name) => name == BdSeqName
        || name.StartsWith("Node Control/", StringComparison.Ordinal)
        || name.StartsWith("Device Control/", StringComparison.Ordinal)
        || name.StartsWith("Properties/", StringComparison.Ordinal);

    /// <summary>The value of a metric property, e.g. <c>engUnit</c> or <c>gaecoNodeId</c>.</summary>
    public string? Property(string key) => Properties.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
}

/// <summary>
/// A metric value: <see cref="Raw"/> keeps the CLR value (long, ulong, double, bool, string, byte[],
/// DateTimeOffset), <see cref="Text"/> the invariant text form that is stored and written to the graph,
/// <see cref="Number"/> the numeric form for the deadband and charts (bool = 0/1).
/// </summary>
public readonly record struct SparkplugValue(object? Raw)
{
    public static readonly SparkplugValue Null = new(null);

    public bool IsNull => Raw is null;

    public long? Integer => Raw switch
    {
        long l => l,
        ulong u when u <= long.MaxValue => (long)u,
        bool b => b ? 1 : 0,
        _ => null,
    };

    public double? Number => Raw switch
    {
        long l => l,
        ulong u => u,
        double d => d,
        float f => f,
        bool b => b ? 1 : 0,
        _ => null,
    };

    public string? Text => Raw switch
    {
        null => null,
        bool b => b ? "true" : "false",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        DateTimeOffset t => t.ToString("O", CultureInfo.InvariantCulture),
        byte[] bytes => Convert.ToBase64String(bytes),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => Raw.ToString(),
    };

    public override string ToString() => Text ?? "null";
}
