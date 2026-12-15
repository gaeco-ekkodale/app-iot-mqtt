// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.IotMqtt.Domain.Iot;

namespace Gaeco.IotMqtt.Domain.Models;

/// <summary>
/// An active node of the graph as a use case the app reads sees it (a row of the graph projection,
/// read through <c>IProjectionRepository</c>).
/// </summary>
public class ProjectedNode
{
    public Guid Id { get; set; }

    /// <summary>The guideline class identifier, e.g. <c>.../ifc/4.3/class/IfcSensor</c>.</summary>
    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>The assigned use cases in which the node is active, ordered by id: a link to it is written in one of them.</summary>
    public IReadOnlyList<Guid> UseCaseIds { get; set; } = [];

    /// <summary>Derived from the property whose identifier ends in <c>/Name</c> (as the InstanceService names nodes).</summary>
    public string? Name { get; set; }

    /// <summary>The values the use case may read, keyed by the guideline property identifier; explicitly empty ones are left out.</summary>
    public Dictionary<string, string> Properties { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>A relation of the graph whose two ends are active: subject -propertyUri-> object.</summary>
public class ProjectedEdge
{
    public Guid SubjectId { get; set; }

    public string PropertyUri { get; set; } = string.Empty;

    public Guid ObjectId { get; set; }
}

/// <summary>
/// One Sparkplug metric = one <c>mont:IotDataPoint</c> node (UC-12 BR-01). The app's own record of it:
/// what the edge node said in its birth, where it is linked to, the last value, and what the graph has
/// (<see cref="SentProperties"/>, <see cref="LinkedTargetId"/>) so that nothing is sent twice.
/// </summary>
public class DataPoint
{
    /// <summary>UUIDv5 over group/edge node/device/metric = the graph node id.</summary>
    public Guid Id { get; set; }

    public string GroupId { get; set; } = string.Empty;

    public string EdgeNodeId { get; set; } = string.Empty;

    /// <summary>The device; empty for a metric of the edge node itself (NBIRTH/NDATA).</summary>
    public string DeviceId { get; set; } = string.Empty;

    public string MetricName { get; set; } = string.Empty;

    /// <summary>The alias of the last birth (DATA messages may carry only the alias).</summary>
    public long? Alias { get; set; }

    /// <summary>Sparkplug data type name, e.g. <c>Double</c>, <c>Boolean</c>.</summary>
    public string DataType { get; set; } = string.Empty;

    /// <summary>The metric property <c>engUnit</c> (or <c>unit</c>) of the birth.</summary>
    public string? Unit { get; set; }

    /// <summary>
    /// The use case the node is written in, one of those assigned to the app: chosen by the user, or set
    /// automatically when only one fits. Empty while none is chosen; a use case no longer assigned is not written.
    /// </summary>
    public string UseCaseId { get; set; } = string.Empty;

    /// <summary>The metric property <c>gaecoNodeId</c> of the last birth (mock / pre-configured gateways).</summary>
    public Guid? RequestedTargetId { get; set; }

    /// <summary>The node the data point is about; null = not assigned.</summary>
    public Guid? TargetId { get; set; }

    public string? TargetClassification { get; set; }

    /// <summary>True when a user picked the target in the app: a later birth does not override it (UC-12 A1).</summary>
    public bool ManuallyAssigned { get; set; }

    public string? AssignedBy { get; set; }

    /// <summary>Between DBIRTH/NBIRTH and DDEATH/NDEATH.</summary>
    public bool Online { get; set; }

    public DateTimeOffset? OfflineSince { get; set; }

    public DateTimeOffset? BirthAt { get; set; }

    /// <summary>Last received value (text, invariant), its numeric form and its time.</summary>
    public string? LastValue { get; set; }

    public double? LastNumber { get; set; }

    public DateTimeOffset? LastValueAt { get; set; }

    /// <summary>The node properties as last sent to the graph (keys: <see cref="IotVocabulary"/>).</summary>
    public Dictionary<string, string> SentProperties { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The target of the <c>mont:isAbout</c> edge last sent; null when no edge was sent.</summary>
    public Guid? LinkedTargetId { get; set; }

    /// <summary>When <c>lastValue</c> was last written to the graph (throttle, UC-12 BR-04).</summary>
    public DateTimeOffset? LastValueSentAt { get; set; }

    /// <summary>When the node first appeared in the graph projection (the event router accepted it).</summary>
    public DateTimeOffset? ConfirmedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The <c>iotStatus</c> the node should have.</summary>
    public string Status => TargetId is null ? DataPointStatus.NotAssigned : Online ? DataPointStatus.Online : DataPointStatus.Offline;

    /// <summary>The display name: device / metric (node metrics: edge node / metric).</summary>
    public string DisplayName => $"{(DeviceId.Length > 0 ? DeviceId : EdgeNodeId)} / {MetricName}";

    /// <summary>The Sparkplug device path, which is also the WoT thing (UC-13 2.7).</summary>
    public string DevicePath => $"{GroupId}/{EdgeNodeId}/{DeviceId}";
}

/// <summary>One received value (UC-12 BR-03: history only in the app database).</summary>
public class Measurement
{
    public long Id { get; set; }

    public Guid DataPointId { get; set; }

    /// <summary>The metric timestamp, else the payload timestamp, else the receive time.</summary>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>Numeric value (bool = 0/1); null for text values.</summary>
    public double? Number { get; set; }

    /// <summary>The value as text (invariant), always set unless the value was null.</summary>
    public string? Text { get; set; }
}
