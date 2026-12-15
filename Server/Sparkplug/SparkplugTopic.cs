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

/// <summary>The Sparkplug message types (Sparkplug 3.0, 4.1.3).</summary>
public enum SparkplugMessageType
{
    NBIRTH,
    NDEATH,
    DBIRTH,
    DDEATH,
    NDATA,
    DDATA,
    NCMD,
    DCMD,
    STATE,
}

/// <summary>
/// A Sparkplug topic: <c>spBv1.0/group_id/message_type/edge_node_id/[device_id]</c>, or the host state
/// topic <c>spBv1.0/STATE/host_id</c>.
/// </summary>
public sealed record SparkplugTopic(SparkplugMessageType Type, string GroupId, string EdgeNodeId, string? DeviceId)
{
    /// <summary>The only namespace this app speaks (UC-12 BR-07).</summary>
    public const string Namespace = "spBv1.0";

    /// <summary>Every Sparkplug B message of every group.</summary>
    public const string SubscribeAll = Namespace + "/#";

    /// <summary>
    /// The longest group, edge node, device or host id (and metric name) the host accepts. The ids become
    /// data point properties in the database and the graph; a longer one is not a valid topic.
    /// </summary>
    public const int MaxIdLength = 256;

    /// <summary>Host id, for a <see cref="SparkplugMessageType.STATE"/> topic (kept in <see cref="EdgeNodeId"/>).</summary>
    public string HostId => EdgeNodeId;

    public bool IsDeviceMessage => Type is SparkplugMessageType.DBIRTH or SparkplugMessageType.DDEATH
        or SparkplugMessageType.DDATA or SparkplugMessageType.DCMD;

    public static string State(string hostId) => $"{Namespace}/STATE/{hostId}";

    public static string Node(string groupId, SparkplugMessageType type, string edgeNodeId) =>
        $"{Namespace}/{groupId}/{type}/{edgeNodeId}";

    public static string Device(string groupId, SparkplugMessageType type, string edgeNodeId, string deviceId) =>
        $"{Namespace}/{groupId}/{type}/{edgeNodeId}/{deviceId}";

    public override string ToString() => Type switch
    {
        SparkplugMessageType.STATE => State(HostId),
        _ when DeviceId is not null => Device(GroupId, Type, EdgeNodeId, DeviceId),
        _ => Node(GroupId, Type, EdgeNodeId),
    };

    /// <summary>Parses a topic; false for anything outside the spBv1.0 namespace, malformed or with an id longer than <see cref="MaxIdLength"/>.</summary>
    public static bool TryParse(string? topic, out SparkplugTopic? result)
    {
        result = null;
        if (string.IsNullOrEmpty(topic))
            return false;

        var parts = topic.Split('/');
        if (parts.Length < 3 || parts[0] != Namespace || parts.Any(p => p.Length > MaxIdLength))
            return false;

        if (parts[1] == "STATE")
        {
            if (parts.Length != 3 || parts[2].Length == 0)
                return false;
            result = new SparkplugTopic(SparkplugMessageType.STATE, string.Empty, parts[2], null);
            return true;
        }

        if (parts.Length is < 4 or > 5 || !Enum.TryParse<SparkplugMessageType>(parts[2], ignoreCase: false, out var type)
            || type == SparkplugMessageType.STATE)
            return false;

        if (parts[1].Length == 0 || parts[3].Length == 0)
            return false;

        var isDevice = type is SparkplugMessageType.DBIRTH or SparkplugMessageType.DDEATH
            or SparkplugMessageType.DDATA or SparkplugMessageType.DCMD;
        if (isDevice != (parts.Length == 5) || (isDevice && parts[4].Length == 0))
            return false;

        result = new SparkplugTopic(type, parts[1], parts[3], isDevice ? parts[4] : null);
        return true;
    }
}
