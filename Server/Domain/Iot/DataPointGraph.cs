// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.IotMqtt.Domain.Models;
using Gaeco.Graph.Contracts;

namespace Gaeco.IotMqtt.Domain.Iot;

/// <summary>The events that bring the graph in line with a data point, and what the graph has afterwards.</summary>
/// <param name="Events">In order: node.upserted, then relation.deleted of an old link, then relation.upserted.</param>
/// <param name="SentProperties">The node properties the graph has once the events are applied.</param>
/// <param name="LinkedTargetId">The target of the isAbout edge once the events are applied.</param>
/// <param name="LastValueSent">True when the events write lastValue (the throttle restarts).</param>
public sealed record GraphPlan(
    IReadOnlyList<InboxEvent> Events,
    Dictionary<string, string> SentProperties,
    Guid? LinkedTargetId,
    bool LastValueSent)
{
    public bool IsEmpty => Events.Count == 0;
}

/// <summary>
/// Plans the graph events of one data point (UC-12 5.1 steps 2-3 and 6). Only the data point node and its
/// own <c>mont:isAbout</c> edge are ever written (BR-02): the target appears only as the object of the edge.
/// Idempotent: values the graph already has are not sent again, so a repeated birth or a replay of the
/// broker sends nothing (BR-01, T8).
/// </summary>
public static class DataPointGraph
{
    /// <summary>The node properties the data point should have.</summary>
    /// <param name="includeLastValue">
    /// False keeps lastValue/lastValueTimestamp as the graph has them (the throttle decides when they move).
    /// </param>
    public static Dictionary<string, string> Desired(DataPoint point, bool includeLastValue)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [IotVocabulary.Name] = point.DisplayName,
            [IotVocabulary.GroupId] = point.GroupId,
            [IotVocabulary.EdgeNodeId] = point.EdgeNodeId,
            [IotVocabulary.MetricName] = point.MetricName,
            [IotVocabulary.DataType] = point.DataType,
            [IotVocabulary.Status] = point.Status,
            [IotVocabulary.Protocol] = IotVocabulary.ProtocolSparkplugB,
        };
        if (point.DeviceId.Length > 0)
            values[IotVocabulary.DeviceId] = point.DeviceId;
        if (!string.IsNullOrWhiteSpace(point.Unit))
            values[IotVocabulary.Unit] = point.Unit;

        if (includeLastValue && point.LastValue is not null && point.LastValueAt is { } at)
        {
            values[IotVocabulary.LastValue] = point.LastValue;
            values[IotVocabulary.LastValueTimestamp] = at.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
        }
        else
        {
            foreach (var key in new[] { IotVocabulary.LastValue, IotVocabulary.LastValueTimestamp })
            {
                if (point.SentProperties.TryGetValue(key, out var sent))
                    values[key] = sent;
            }
        }

        return values;
    }

    /// <summary>
    /// The inbox events that bring the graph to what the data point should be: the changed values (null states
    /// an empty field), then the withdrawal of an old <c>mont:isAbout</c> link and the new link. Only properties
    /// in <paramref name="writable"/> are sent, since the event router refuses a change with any other; the rest
    /// stay pending (not in <see cref="GraphPlan.SentProperties"/>) until the use case may write them.
    /// </summary>
    /// <param name="useCaseId">The use case the events are written through (<see cref="DataPoint.UseCaseId"/>).</param>
    /// <param name="writable">The properties of <see cref="IotVocabulary.DataPoint"/> the use case may write; null: all.</param>
    public static GraphPlan Plan(DataPoint point, bool includeLastValue, Guid useCaseId, IReadOnlySet<string>? writable = null)
    {
        var events = new List<InboxEvent>();
        var desired = Desired(point, includeLastValue);
        var nodeId = point.Id.ToString();

        var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, value) in desired)
        {
            if (!point.SentProperties.TryGetValue(key, out var sent) || sent != value)
                changes[key] = value;
        }

        foreach (var key in point.SentProperties.Keys.Where(k => !desired.ContainsKey(k)))
            changes[key] = null; // gone (e.g. the unit is no longer in the birth): the field is empty

        if (writable is not null)
        {
            foreach (var key in changes.Keys.Where(k => !writable.Contains(k)).ToList())
                changes.Remove(key);
        }

        var graphHas = new Dictionary<string, string>(point.SentProperties, StringComparer.Ordinal);
        foreach (var (key, value) in changes)
        {
            if (value is null)
                graphHas.Remove(key);
            else
                graphHas[key] = value;
        }

        if (changes.Count > 0)
        {
            events.Add(new NodeUpserted
            {
                UseCaseId = useCaseId,
                NodeId = nodeId,
                Classification = IotVocabulary.DataPoint,
                Values = changes,
            });
        }

        var linked = point.LinkedTargetId;
        if (linked is { } old && old != point.TargetId)
        {
            events.Add(new RelationDeleted { UseCaseId = useCaseId, Subject = nodeId, Predicate = IotVocabulary.IsAbout, Object = old.ToString() });
            linked = null;
        }

        // A relation needs its subject: the node exists once any of its values was written.
        if (point.TargetId is { } target && linked != target && graphHas.Count > 0)
        {
            events.Add(new RelationUpserted { UseCaseId = useCaseId, Subject = nodeId, Predicate = IotVocabulary.IsAbout, Object = target.ToString() });
            linked = target;
        }

        var lastValueSent = changes.ContainsKey(IotVocabulary.LastValue) || changes.ContainsKey(IotVocabulary.LastValueTimestamp);
        return new GraphPlan(events, graphHas, linked, lastValueSent);
    }

    /// <summary>
    /// The events that take the data point out of a use case it was written to: its link, then the node.
    /// Empty when nothing of it was written there.
    /// </summary>
    public static IReadOnlyList<InboxEvent> Withdraw(DataPoint point, Guid useCaseId)
    {
        if (point.SentProperties.Count == 0 && point.LinkedTargetId is null)
            return [];
        var nodeId = point.Id.ToString();
        var events = new List<InboxEvent>();
        if (point.LinkedTargetId is { } linked)
            events.Add(new RelationDeleted { UseCaseId = useCaseId, Subject = nodeId, Predicate = IotVocabulary.IsAbout, Object = linked.ToString() });
        events.Add(new NodeDeleted { UseCaseId = useCaseId, NodeId = nodeId });
        return events;
    }

    /// <summary>Applies a plan whose events were delivered.</summary>
    public static void Applied(DataPoint point, GraphPlan plan, DateTimeOffset now)
    {
        point.SentProperties = new Dictionary<string, string>(plan.SentProperties, StringComparer.Ordinal);
        point.LinkedTargetId = plan.LinkedTargetId;
        if (plan.LastValueSent)
            point.LastValueSentAt = now;
    }
}

/// <summary>
/// When the last value goes to the graph (UC-12 BR-04): at most once per interval per data point, and only
/// when it moved more than the deadband since the value the graph has (any change for non-numeric values).
/// </summary>
public sealed record LastValuePolicy(TimeSpan Interval, double Deadband)
{
    public static readonly LastValuePolicy Default = new(TimeSpan.FromSeconds(60), 0);

    public bool IsDue(DataPoint point, DateTimeOffset now) => DueAt(point) is { } at && at <= now;

    /// <summary>
    /// When the last value is due for the graph: at once when the graph has none, else one interval after the
    /// last write; null when the graph already has it or the change stays within the deadband.
    /// </summary>
    public DateTimeOffset? DueAt(DataPoint point)
    {
        if (point.LastValue is null || point.LastValueAt is null)
            return null;

        if (point.SentProperties.TryGetValue(IotVocabulary.LastValue, out var sent))
        {
            if (sent == point.LastValue)
                return null;

            if (Deadband > 0 && point.LastNumber is { } current
                && double.TryParse(sent, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var previous)
                && Math.Abs(current - previous) <= Deadband)
                return null;
        }

        return point.LastValueSentAt is { } sentAt ? sentAt + Interval : DateTimeOffset.MinValue;
    }
}
