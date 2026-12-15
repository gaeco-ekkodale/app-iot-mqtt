// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.IotMqtt.Domain.Graph;
using Gaeco.IotMqtt.Domain.Iot;
using Gaeco.IotMqtt.Domain.Models;
using Gaeco.IotMqtt.Domain.Repositories;

namespace Gaeco.IotMqtt.Api.Services;

/// <summary>A node of the building graph, as the client shows it.</summary>
public sealed record PlaceView(Guid Id, string? Name, string Classification, string? Kind);

/// <summary>One data point with its current value, status and place (UC-12 5.1 step 7).</summary>
/// <param name="UseCaseId">The use case the data point is written to; empty while none is chosen.</param>
/// <param name="UseCaseAssigned">False while it is not written to the graph: no use case chosen, or one no longer assigned to the app.</param>
/// <param name="TargetId">The app's own link; null where the view shows another source's link.</param>
/// <param name="LinkedByOtherSource">
/// <paramref name="Target"/> is linked by another source (e.g. in the Instance Service), not by the app: the app cannot
/// withdraw that link.
/// </param>
public sealed record DataPointView(
    Guid Id,
    string Name,
    string GroupId,
    string EdgeNodeId,
    string DeviceId,
    string MetricName,
    string DataType,
    string? Unit,
    string Status,
    bool Online,
    DateTimeOffset? OfflineSince,
    string? LastValue,
    double? LastNumber,
    DateTimeOffset? LastValueAt,
    Guid? TargetId,
    Guid? RequestedTargetId,
    bool ManuallyAssigned,
    string UseCaseId,
    bool UseCaseAssigned,
    DateTimeOffset? ConfirmedAt,
    PlaceView? Target,
    IReadOnlyList<PlaceView> Location,
    bool LinkedByOtherSource = false);

/// <summary>The data points at a node and below it (viewer, UC-12 A2).</summary>
public sealed record NodeDataPoints(PlaceView? Node, IReadOnlyList<PlaceView> Ancestors, IReadOnlyList<DataPointView> DataPoints);

public sealed record HistoryValue(DateTimeOffset T, double? V, string? Text);

public sealed record History(Guid DataPointId, string? Unit, string DataType, DateTimeOffset From, DateTimeOffset To,
    IReadOnlyList<HistoryValue> Values);

public sealed record DeviceView(string GroupId, string EdgeNodeId, string DeviceId, bool Online, int DataPoints, int Assigned,
    DateTimeOffset? LastValueAt);

/// <summary>Read models of the API: data points, their place, the viewer context and the history.</summary>
public class ViewService(
    IDataPointRepository points,
    IMeasurementRepository measurements,
    IProjectionRepository projection,
    GraphVocabulary vocabulary,
    IAssignedUseCases assigned)
{
    private const int MaxDepth = 10;

    public async Task<IReadOnlyList<DataPointView>> ListAsync(string? status, string? query, int limit, CancellationToken cancellationToken)
    {
        var list = await points.ListAsync(status, query, Math.Clamp(limit, 1, 5000), assigned.UseCaseIds, cancellationToken);
        return await ViewsAsync(list, withLocation: false, cancellationToken);
    }

    public async Task<DataPointView?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var list = await points.FindManyAsync([id], cancellationToken);
        if (list.Count == 0)
            return null;
        return (await ViewsAsync(list, withLocation: true, cancellationToken))[0];
    }

    /// <summary>
    /// The viewer context of a node: the node, its location chain and every data point about it or about a node
    /// below it (a space shows the data points of its sensors, a building those of all storeys, spaces and sensors).
    /// A data point is about a node by the app's own link or by a <c>mont:isAbout</c> edge of any source in the graph.
    /// A data point node itself shows only itself.
    /// </summary>
    public async Task<NodeDataPoints> ForNodeAsync(Guid nodeId, bool descendants, CancellationToken cancellationToken)
    {
        var self = await points.FindManyAsync([nodeId], cancellationToken);
        if (self.Count > 0)
        {
            var view = (await ViewsAsync(self, withLocation: true, cancellationToken))[0];
            return new NodeDataPoints(Place(await projection.GetNodeAsync(nodeId, cancellationToken)), view.Location, [view]);
        }

        var node = await projection.GetNodeAsync(nodeId, cancellationToken);
        var scope = new HashSet<Guid> { nodeId };
        if (descendants)
            scope.UnionWith(await DescendantsAsync(nodeId, cancellationToken));

        var about = (await points.AboutAsync(scope, cancellationToken)).ToList();
        var own = about.Select(p => p.Id).ToHashSet();
        var edges = (await projection.GetIncomingAsync(scope, [IotVocabulary.IsAbout], cancellationToken))
            .Where(e => !own.Contains(e.SubjectId))
            .GroupBy(e => e.SubjectId)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ObjectId).ToList());
        var linked = new Dictionary<Guid, Guid>();
        if (edges.Count > 0)
        {
            // Only the app's data points have values; its own link not withdrawn from the graph yet is not another source's.
            // A point the app linked elsewhere is shown here too: the other source's link is in this scope.
            foreach (var point in await points.FindManyAsync(edges.Keys, cancellationToken))
            {
                var target = edges[point.Id].FirstOrDefault(o => o != point.LinkedTargetId && o != point.TargetId);
                if (target == Guid.Empty)
                    continue;
                about.Add(point);
                linked[point.Id] = target;
            }
        }

        var views = await ViewsAsync(about, withLocation: true, cancellationToken, linked);
        return new NodeDataPoints(Place(node), await AncestorsAsync(nodeId, cancellationToken), views);
    }

    public async Task<History?> HistoryAsync(Guid dataPointId, DateTimeOffset? from, DateTimeOffset? to, int limit,
        CancellationToken cancellationToken)
    {
        var point = (await points.FindManyAsync([dataPointId], cancellationToken)).FirstOrDefault();
        if (point is null)
            return null;
        var end = to ?? DateTimeOffset.UtcNow;
        var start = from ?? end.AddHours(-24);
        var values = await measurements.GetAsync(dataPointId, start, end, Math.Clamp(limit, 1, 20_000), cancellationToken);
        return new History(dataPointId, point.Unit, point.DataType, start, end,
            [.. values.Select(v => new HistoryValue(v.Timestamp, v.Number, v.Text))]);
    }

    /// <summary>
    /// Nodes a data point may be assigned to (UC-12 A1): sensors, spaces, storeys and buildings only; with
    /// <paramref name="useCaseId"/> only those of that use case.
    /// </summary>
    public async Task<IReadOnlyList<PlaceView>> SearchTargetsAsync(string? query, int limit, Guid? useCaseId, CancellationToken cancellationToken)
    {
        var prefixes = new List<string> { vocabulary.SensorClass, vocabulary.SpaceClass, vocabulary.StoreyClass, vocabulary.IfcBuildingClass };
        prefixes.AddRange(vocabulary.PortfolioBuildingClasses);
        var nodes = await projection.SearchAsync(query, prefixes, Math.Clamp(limit, 1, 500) * 3, useCaseId, cancellationToken);
        return [.. nodes.Where(n => vocabulary.IsTarget(n.ClassificationIdentifier)).Take(Math.Clamp(limit, 1, 500)).Select(n => Place(n)!)];
    }

    public async Task<IReadOnlyList<PlaceView>> AncestorsAsync(Guid nodeId, CancellationToken cancellationToken)
    {
        var chain = new List<PlaceView>();
        var seen = new HashSet<Guid> { nodeId };
        var current = nodeId;
        for (var depth = 0; depth < MaxDepth; depth++)
        {
            var parents = await projection.GetIncomingAsync([current], vocabulary.DownwardRelations, cancellationToken);
            var parent = parents.Select(e => e.SubjectId).FirstOrDefault(seen.Add);
            if (parent == Guid.Empty)
                break;
            var node = await projection.GetNodeAsync(parent, cancellationToken);
            if (node is null)
                break;
            chain.Add(Place(node)!);
            current = parent;
        }

        return chain;
    }

    public async Task<IReadOnlyList<DeviceView>> DevicesAsync(CancellationToken cancellationToken)
    {
        var all = await points.ListAsync(null, null, 100_000, [], cancellationToken);
        return
        [
            .. all.GroupBy(p => (p.GroupId, p.EdgeNodeId, p.DeviceId))
                .Select(g => new DeviceView(g.Key.GroupId, g.Key.EdgeNodeId, g.Key.DeviceId, g.Any(p => p.Online), g.Count(),
                    g.Count(p => p.TargetId is not null), g.Max(p => p.LastValueAt)))
                .OrderBy(d => d.GroupId).ThenBy(d => d.EdgeNodeId).ThenBy(d => d.DeviceId),
        ];
    }

    private async Task<HashSet<Guid>> DescendantsAsync(Guid rootId, CancellationToken cancellationToken)
    {
        var reached = new HashSet<Guid> { rootId };
        var frontier = new List<Guid> { rootId };
        for (var depth = 0; depth < MaxDepth && frontier.Count > 0 && reached.Count < 50_000; depth++)
        {
            var edges = await projection.GetOutgoingAsync(frontier, vocabulary.DownwardRelations, cancellationToken);
            frontier = [.. edges.Select(e => e.ObjectId).Where(reached.Add)];
        }

        return reached;
    }

    /// <param name="linkedByOtherSource">The target another source linked a point to, shown instead of the app's own link.</param>
    private async Task<IReadOnlyList<DataPointView>> ViewsAsync(IReadOnlyList<DataPoint> list, bool withLocation, CancellationToken cancellationToken,
        IReadOnlyDictionary<Guid, Guid>? linkedByOtherSource = null)
    {
        linkedByOtherSource ??= new Dictionary<Guid, Guid>();
        Guid? TargetOf(DataPoint p) => linkedByOtherSource.TryGetValue(p.Id, out var t) ? t : p.TargetId;
        var targets = (await projection.GetNodesAsync(list.Select(TargetOf).OfType<Guid>(), cancellationToken))
            .ToDictionary(n => n.Id);
        var locations = new Dictionary<Guid, IReadOnlyList<PlaceView>>();
        if (withLocation)
        {
            foreach (var target in targets.Keys)
                locations[target] = await AncestorsAsync(target, cancellationToken);
        }

        return
        [
            .. list.Select(p =>
            {
                var foreign = linkedByOtherSource.ContainsKey(p.Id);
                var target = TargetOf(p);
                return new DataPointView(
                    p.Id, p.DisplayName, p.GroupId, p.EdgeNodeId, p.DeviceId, p.MetricName, p.DataType, p.Unit,
                    foreign ? (p.Online ? DataPointStatus.Online : DataPointStatus.Offline) : p.Status, p.Online,
                    p.OfflineSince, p.LastValue, p.LastNumber, p.LastValueAt, foreign ? null : p.TargetId, p.RequestedTargetId, p.ManuallyAssigned,
                    p.UseCaseId, assigned.Contains(p.UseCaseId), p.ConfirmedAt,
                    target is { } t ? Place(targets.GetValueOrDefault(t)) ?? new PlaceView(t, null, p.TargetClassification ?? string.Empty, null) : null,
                    target is { } l && locations.TryGetValue(l, out var chain) ? chain : [],
                    foreign);
            }),
        ];
    }

    private PlaceView? Place(ProjectedNode? node) =>
        node is null ? null : new PlaceView(node.Id, node.Name, node.ClassificationIdentifier, vocabulary.KindOf(node.ClassificationIdentifier)?.ToString());
}
