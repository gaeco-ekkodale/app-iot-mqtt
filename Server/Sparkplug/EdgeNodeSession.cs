// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.IotMqtt.Sparkplug;

/// <summary>
/// What a host application has to remember about one edge node between messages (Sparkplug 3.0, 7):
/// the bdSeq of its birth (an NDEATH with another bdSeq is stale), the expected sequence number
/// (0-255, shared by the node and all its devices) and the metric aliases of the births.
/// </summary>
public sealed class EdgeNodeSession(string groupId, string edgeNodeId)
{
    private readonly Dictionary<(string? Device, ulong Alias), string> _aliases = [];

    public string GroupId { get; } = groupId;

    public string EdgeNodeId { get; } = edgeNodeId;

    /// <summary>bdSeq of the current NBIRTH; null before a birth was seen.</summary>
    public ulong? BdSeq { get; private set; }

    /// <summary>The sequence number of the last message of the node or one of its devices.</summary>
    public ulong? LastSeq { get; private set; }

    /// <summary>True between NBIRTH and NDEATH.</summary>
    public bool Online { get; private set; }

    /// <summary>NBIRTH: a new session, seq starts at its value (0), aliases of the node metrics.</summary>
    public void Birth(SparkplugPayload payload)
    {
        _aliases.Clear();
        BdSeq = payload.BdSeq;
        LastSeq = payload.Seq;
        Online = true;
        Learn(null, payload);
    }

    /// <summary>DBIRTH: (re)learns the aliases of one device.</summary>
    public void DeviceBirth(string deviceId, SparkplugPayload payload)
    {
        foreach (var key in _aliases.Keys.Where(k => k.Device == deviceId).ToList())
            _aliases.Remove(key);
        Learn(deviceId, payload);
    }

    /// <summary>NDEATH: ends the session when its bdSeq matches the birth (or either is unknown).</summary>
    /// <returns>False when the death belongs to an older session and must be ignored.</returns>
    public bool Death(SparkplugPayload payload)
    {
        if (payload.BdSeq is { } bd && BdSeq is { } current && bd != current)
            return false;
        Online = false;
        return true;
    }

    /// <summary>
    /// Checks the sequence number of a message after the birth and moves on.
    /// </summary>
    /// <returns>False on a gap (or a message without birth): the host should request a rebirth.</returns>
    public bool Advance(ulong? seq)
    {
        if (seq is null)
            return true;
        if (!Online || LastSeq is null)
        {
            LastSeq = seq;
            return false;
        }

        var expected = (LastSeq.Value + 1) % 256;
        LastSeq = seq;
        return seq.Value == expected;
    }

    /// <summary>The metric name behind an alias of the node (device null) or of one device.</summary>
    public string? Resolve(string? deviceId, SparkplugMetric metric) =>
        metric.Name ?? (metric.Alias is { } alias && _aliases.TryGetValue((deviceId, alias), out var name) ? name : null);

    private void Learn(string? deviceId, SparkplugPayload payload)
    {
        foreach (var metric in payload.Metrics)
        {
            if (metric is { Name: { } name, Alias: { } alias })
                _aliases[(deviceId, alias)] = name;
        }
    }
}
