// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Security.Cryptography;
using System.Text;

namespace Gaeco.IotMqtt.Domain.Iot;

/// <summary>
/// The <c>mont:</c> IRIs of an IoT data point (_docker/gaeco/mont-iot.ttl, _docker/gaeco/mont-iot.guideline). Property
/// identifiers are the guideline property identifiers, which are also the keys of the node properties in
/// graph events.
/// </summary>
public static class IotVocabulary
{
    public const string Namespace = "https://gaeco.ekkodale.com/ontology/mont#";

    public const string DataPoint = Namespace + "IotDataPoint";

    /// <summary>Shared with AASX and BACtwin: every query of it filters by the subject class (BACtwin stumbling block 9).</summary>
    public const string IsAbout = Namespace + "isAbout";

    public const string GroupId = Namespace + "iotGroupId";
    public const string EdgeNodeId = Namespace + "iotEdgeNodeId";
    public const string DeviceId = Namespace + "iotDeviceId";
    public const string MetricName = Namespace + "iotMetricName";
    public const string DataType = Namespace + "iotDataType";
    public const string Unit = Namespace + "iotUnit";
    public const string LastValue = Namespace + "iotLastValue";
    public const string LastValueTimestamp = Namespace + "iotLastValueTimestamp";
    public const string Status = Namespace + "iotStatus";
    public const string Protocol = Namespace + "iotProtocol";

    /// <summary>
    /// The display name. Without it the InstanceService names the node after a related node (the sensor or
    /// room it is about), see BACtwin stumbling block 4.
    /// </summary>
    public const string Name = "https://gaeco.ekkodale.com/ontology/mont/IotDataPoint/Name";

    /// <summary>Every property the app writes, in guideline order.</summary>
    public static readonly IReadOnlyList<string> Properties =
        [Name, GroupId, EdgeNodeId, DeviceId, MetricName, DataType, Unit, LastValue, LastValueTimestamp, Status, Protocol];

    public const string ProtocolSparkplugB = "sparkplug-b";

    /// <summary>Namespace of the UUIDv5 node ids of IoT data points (UC-12 2.6) and WoT thing ids (UC-13 2.7).</summary>
    public static readonly Guid NodeIdNamespace = Guid.Parse("6c1d7a3e-9b2f-5e8d-a5c7-0f3e2d1b4a96");

    /// <summary>
    /// The graph node id of a data point: UUIDv5 over <c>group_id/edge_node_id/device_id/metric</c> (UC-12
    /// BR-01). The same metric of the same device always hits the same node, across rebirths and restarts.
    /// </summary>
    public static Guid NodeId(string groupId, string edgeNodeId, string? deviceId, string metricName) =>
        Uuid.V5(NodeIdNamespace, $"{groupId}/{edgeNodeId}/{deviceId ?? string.Empty}/{metricName}");
}

/// <summary>The <c>iotStatus</c> values.</summary>
public static class DataPointStatus
{
    public const string Online = "online";
    public const string Offline = "offline";

    /// <summary>No (valid) target: the node exists without a <c>mont:isAbout</c> edge (UC-12 4.4, E1).</summary>
    public const string NotAssigned = "not assigned";

    public static readonly IReadOnlyList<string> All = [Online, Offline, NotAssigned];

    /// <summary>A list filter, not a status: not assigned, or not written for want of an assigned use case.</summary>
    public const string NeedsAttention = "needs attention";
}

/// <summary>Name-based UUIDs (RFC 9562, version 5).</summary>
public static class Uuid
{
    public static Guid V5(Guid @namespace, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var namespaceBytes = @namespace.ToByteArray(bigEndian: true);
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var input = new byte[namespaceBytes.Length + nameBytes.Length];
        namespaceBytes.CopyTo(input, 0);
        nameBytes.CopyTo(input, namespaceBytes.Length);

        var hash = SHA1.HashData(input);
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50); // version 5
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC variant
        return new Guid(bytes, bigEndian: true);
    }
}
