// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json;
using Gaeco.Graph.Contracts;
using Gaeco.Graph.Projection;
using Gaeco.IotMqtt.Domain.Graph;
using Gaeco.IotMqtt.Domain.Iot;
using Gaeco.IotMqtt.Domain.Models;
using Gaeco.IotMqtt.Domain.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using GraphRow = Gaeco.Graph.Projection.Entities.ProjectedNode;
using ProjectedNode = Gaeco.IotMqtt.Domain.Models.ProjectedNode;

namespace Gaeco.IotMqtt.Infrastructure.Repositories;

/// <summary>
/// The graph projection (<c>Gaeco.Graph.Projection</c>) restricted to the assigned use cases: active nodes, and
/// relations whose two ends are active. Node ids are GUIDs in this app; others are skipped.
/// </summary>
public class ProjectionRepository(IGraphQueries graph, IotMqttDbContext db, IAssignedUseCases assigned) : IProjectionRepository
{
    private List<Guid> UseCases => [.. assigned.UseCaseIds];

    private IQueryable<GraphRow> ActiveNodes
    {
        get
        {
            var useCases = UseCases;
            return graph.Nodes.Where(n => useCases.Contains(n.UseCaseId) && n.Status == NodeStatus.Active);
        }
    }

    public async Task<ProjectedNode?> GetNodeAsync(Guid id, CancellationToken cancellationToken = default) =>
        (await GetNodesAsync([id], cancellationToken)).FirstOrDefault();

    public async Task<IReadOnlyList<ProjectedNode>> GetNodesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        var keys = Keys(ids);
        if (keys.Count == 0)
            return [];
        var rows = await ActiveNodes.Where(n => keys.Contains(n.NodeId)).ToListAsync(cancellationToken);
        return [.. FirstPerNode(rows)];
    }

    public async Task<IReadOnlyList<ProjectedEdge>> GetOutgoingAsync(IEnumerable<Guid> subjectIds, IReadOnlyCollection<string> propertyUris,
        CancellationToken cancellationToken = default)
    {
        var keys = Keys(subjectIds);
        var uris = propertyUris.ToList();
        var useCases = UseCases;
        if (keys.Count == 0)
            return [];
        var rows = await graph.VisibleRelations
            .Where(r => useCases.Contains(r.UseCaseId) && keys.Contains(r.Subject) && uris.Contains(r.Predicate))
            .Select(r => new { r.Subject, r.Predicate, r.Object })
            .ToListAsync(cancellationToken);
        return Edges(rows.Select(r => (r.Subject, r.Predicate, r.Object)));
    }

    public async Task<IReadOnlyList<ProjectedEdge>> GetIncomingAsync(IEnumerable<Guid> objectIds, IReadOnlyCollection<string> propertyUris,
        CancellationToken cancellationToken = default)
    {
        var keys = Keys(objectIds);
        var uris = propertyUris.ToList();
        var useCases = UseCases;
        if (keys.Count == 0)
            return [];
        var rows = await graph.VisibleRelations
            .Where(r => useCases.Contains(r.UseCaseId) && keys.Contains(r.Object) && uris.Contains(r.Predicate))
            .Select(r => new { r.Subject, r.Predicate, r.Object })
            .ToListAsync(cancellationToken);
        return Edges(rows.Select(r => (r.Subject, r.Predicate, r.Object)));
    }

    /// <summary>
    /// In SQL over the values (<c>jsonb_each_text</c>): the name is the first non-empty value, in key order, of a
    /// property whose identifier ends in <c>/Name</c>. Ordered by name.
    /// </summary>
    public async Task<IReadOnlyList<ProjectedNode>> SearchAsync(string? query, IReadOnlyCollection<string> classificationPrefixes,
        int limit, Guid? useCaseId = null, CancellationToken cancellationToken = default)
    {
        var useCases = useCaseId is { } only ? [.. UseCases.Where(u => u == only)] : UseCases;
        if (useCases.Count == 0)
            return [];
        var table = IotMqttDbContext.GraphTablePrefix + "node";
        var pattern = string.IsNullOrWhiteSpace(query) ? null : "%" + EscapeLike(query.Trim()) + "%";
        var prefixes = classificationPrefixes.Select(p => EscapeLike(p) + "%").ToArray();
        var sql = $"""
            SELECT n.node_id AS "Value"
            FROM {table} n
            LEFT JOIN LATERAL (
                SELECT v.value AS name FROM jsonb_each_text(n.property_values) v
                WHERE lower(v.key) LIKE '%/name' AND v.value <> ''
                ORDER BY v.key COLLATE "C" LIMIT 1) named ON true
            WHERE n.use_case_id = ANY(@useCases) AND n.status = @active
              AND (cardinality(@prefixes) = 0 OR n.classification LIKE ANY(@prefixes))
              AND (@pattern IS NULL OR named.name ILIKE @pattern OR n.classification ILIKE @pattern OR n.node_id ILIKE @pattern)
            ORDER BY named.name NULLS LAST, n.node_id
            LIMIT @limit
            """;
        var ids = await db.Database.SqlQueryRaw<string>(sql,
                new NpgsqlParameter("useCases", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = useCases.ToArray() },
                new NpgsqlParameter("active", NpgsqlDbType.Text) { Value = NodeStatus.Active },
                new NpgsqlParameter("prefixes", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = prefixes },
                new NpgsqlParameter("pattern", NpgsqlDbType.Text) { Value = (object?)pattern ?? DBNull.Value },
                new NpgsqlParameter("limit", NpgsqlDbType.Integer) { Value = limit * useCases.Count })
            .ToListAsync(cancellationToken);
        var ordered = ids.Select(ParseGuid).OfType<Guid>().Distinct().ToList();
        var nodes = (await GetNodesAsync(ordered, cancellationToken)).ToDictionary(n => n.Id);
        return [.. ordered.Where(nodes.ContainsKey).Select(id => nodes[id]).Take(limit)];
    }

    public async Task<IReadOnlySet<Guid>> GetArchivedAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        var keys = Keys(ids);
        var useCases = UseCases;
        if (keys.Count == 0)
            return new HashSet<Guid>();
        var archived = await graph.Nodes
            .Where(n => useCases.Contains(n.UseCaseId) && keys.Contains(n.NodeId) && n.Status == NodeStatus.Archived)
            .Select(n => n.NodeId)
            .Distinct()
            .ToListAsync(cancellationToken);
        return archived.Select(ParseGuid).OfType<Guid>().ToHashSet();
    }

    public async Task<(int Nodes, int Edges)> CountAsync(CancellationToken cancellationToken = default)
    {
        var useCases = UseCases;
        var nodes = await ActiveNodes.Select(n => n.NodeId).Distinct().CountAsync(cancellationToken);
        var edges = await graph.VisibleRelations.Where(r => useCases.Contains(r.UseCaseId))
            .Select(r => new { r.Subject, r.Predicate, r.Object }).Distinct().CountAsync(cancellationToken);
        return (nodes, edges);
    }

    private static List<string> Keys(IEnumerable<Guid> ids) => [.. ids.Distinct().Select(id => id.ToString())];

    /// <summary>One node per id, with every use case that sees it; the values are those of the first.</summary>
    private static IEnumerable<ProjectedNode> FirstPerNode(IEnumerable<GraphRow> rows) =>
        rows.Where(r => ParseGuid(r.NodeId) is not null)
            .GroupBy(r => r.NodeId, StringComparer.Ordinal)
            .Select(g => ToNode([.. g.OrderBy(r => r.UseCaseId)]));

    private static ProjectedNode ToNode(IReadOnlyList<GraphRow> rows)
    {
        var row = rows[0];
        var properties = Values(row.Values);
        return new ProjectedNode
        {
            Id = Guid.Parse(row.NodeId),
            ClassificationIdentifier = row.Classification,
            UseCaseIds = [.. rows.Select(r => r.UseCaseId)],
            Name = NodeValues.Name(properties),
            Properties = properties,
        };
    }

    /// <summary>The values that are set; explicitly empty ones (<c>null</c>) are left out.</summary>
    private static Dictionary<string, string> Values(string json)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        using var document = JsonDocument.Parse(json);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
                values[property.Name] = property.Value.GetString()!;
        }

        return values;
    }

    private static List<ProjectedEdge> Edges(IEnumerable<(string Subject, string Predicate, string Object)> rows) =>
    [
        .. rows.Select(r => (Subject: ParseGuid(r.Subject), r.Predicate, Object: ParseGuid(r.Object)))
            .Where(r => r.Subject is not null && r.Object is not null)
            .Distinct()
            .Select(r => new ProjectedEdge { SubjectId = r.Subject!.Value, PropertyUri = r.Predicate, ObjectId = r.Object!.Value }),
    ];

    private static Guid? ParseGuid(string? value) => Guid.TryParse(value, out var id) ? id : null;

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}

public class DataPointRepository(IotMqttDbContext db) : IDataPointRepository
{
    public Task<DataPoint?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.DataPoints.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<DataPoint>> FindManyAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        var list = ids.Distinct().ToList();
        return list.Count == 0 ? [] : await db.DataPoints.Where(p => list.Contains(p.Id)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DataPoint>> OfEdgeNodeAsync(string groupId, string edgeNodeId, string? deviceId,
        CancellationToken cancellationToken = default)
    {
        var query = db.DataPoints.Where(p => p.GroupId == groupId && p.EdgeNodeId == edgeNodeId);
        if (deviceId is not null)
            query = query.Where(p => p.DeviceId == deviceId);
        return await query.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DataPoint>> OfTargetAsync(Guid targetId, CancellationToken cancellationToken = default) =>
        await db.DataPoints.Where(p => p.TargetId == targetId || p.LinkedTargetId == targetId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DataPoint>> WaitingAsync(CancellationToken cancellationToken = default) =>
        await db.DataPoints.Where(p => p.RequestedTargetId != null && p.TargetId == null && !p.ManuallyAssigned)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DataPoint>> UnconfirmedAsync(CancellationToken cancellationToken = default) =>
        await db.DataPoints.Where(p => p.ConfirmedAt == null).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> TargetIdsAsync(CancellationToken cancellationToken = default) =>
        await db.DataPoints.Where(p => p.TargetId != null).Select(p => p.TargetId!.Value).Distinct().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DataPoint>> AllAsync(CancellationToken cancellationToken = default) =>
        await db.DataPoints.ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DataPoint>> WithPendingValueAsync(int limit, CancellationToken cancellationToken = default) =>
        await db.DataPoints
            .Where(p => p.LastValueAt != null && (p.LastValueSentAt == null || p.LastValueAt > p.LastValueSentAt))
            // Most overdue first: never sent (due at once), then by the last write.
            .OrderBy(p => p.LastValueSentAt != null)
            .ThenBy(p => p.LastValueSentAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DataPoint>> ListAsync(string? status, string? query, int limit, IReadOnlyCollection<Guid> assignedUseCases,
        CancellationToken cancellationToken = default)
    {
        var useCases = assignedUseCases.Select(id => id.ToString()).ToList();
        var points = db.DataPoints.AsNoTracking();
        points = status switch
        {
            DataPointStatus.NotAssigned => points.Where(p => p.TargetId == null),
            DataPointStatus.NeedsAttention => points.Where(p => p.TargetId == null || !useCases.Contains(p.UseCaseId.ToLower())),
            DataPointStatus.Online => points.Where(p => p.TargetId != null && p.Online),
            DataPointStatus.Offline => points.Where(p => p.TargetId != null && !p.Online),
            _ => points,
        };
        if (!string.IsNullOrWhiteSpace(query))
        {
            var pattern = "%" + query.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            points = points.Where(p => EF.Functions.ILike(p.MetricName, pattern) || EF.Functions.ILike(p.DeviceId, pattern)
                                       || EF.Functions.ILike(p.EdgeNodeId, pattern) || EF.Functions.ILike(p.GroupId, pattern));
        }

        return await points.OrderBy(p => p.GroupId).ThenBy(p => p.EdgeNodeId).ThenBy(p => p.DeviceId).ThenBy(p => p.MetricName)
            .Take(limit).ToListAsync(cancellationToken);
    }

    public async Task<DataPointCounts> CountAsync(IReadOnlyCollection<Guid> assignedUseCases, CancellationToken cancellationToken = default)
    {
        var useCases = assignedUseCases.Select(id => id.ToString()).ToList();
        var points = db.DataPoints.AsNoTracking();
        return new DataPointCounts(
            await points.CountAsync(cancellationToken),
            await points.CountAsync(p => p.TargetId != null, cancellationToken),
            await points.CountAsync(p => p.Online, cancellationToken),
            await points.CountAsync(p => !useCases.Contains(p.UseCaseId.ToLower()), cancellationToken));
    }

    public async Task<IReadOnlyList<DataPoint>> AboutAsync(IReadOnlyCollection<Guid> targetIds, CancellationToken cancellationToken = default)
    {
        var ids = targetIds.ToList();
        return ids.Count == 0
            ? []
            : await db.DataPoints.AsNoTracking().Where(p => p.TargetId != null && ids.Contains(p.TargetId.Value))
                .OrderBy(p => p.DeviceId).ThenBy(p => p.MetricName).ToListAsync(cancellationToken);
    }

    public void Add(DataPoint point) => db.DataPoints.Add(point);

    public Task SaveAsync(CancellationToken cancellationToken = default) => db.SaveChangesAsync(cancellationToken);
}

public class MeasurementRepository(IotMqttDbContext db) : IMeasurementRepository
{
    public async Task AddAsync(IEnumerable<Measurement> measurements, CancellationToken cancellationToken = default)
    {
        db.Measurements.AddRange(measurements);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Measurement>> GetAsync(Guid dataPointId, DateTimeOffset from, DateTimeOffset to, int limit,
        CancellationToken cancellationToken = default)
    {
        var newest = await db.Measurements.AsNoTracking()
            .Where(m => m.DataPointId == dataPointId && m.Timestamp >= from && m.Timestamp <= to)
            .OrderByDescending(m => m.Timestamp)
            .Take(limit)
            .ToListAsync(cancellationToken);
        newest.Reverse();
        return newest;
    }

    public Task<long> CountAsync(Guid? dataPointId = null, CancellationToken cancellationToken = default) =>
        dataPointId is null
            ? db.Measurements.LongCountAsync(cancellationToken)
            : db.Measurements.LongCountAsync(m => m.DataPointId == dataPointId, cancellationToken);

    public Task<int> DeleteOlderThanAsync(DateTimeOffset before, CancellationToken cancellationToken = default) =>
        db.Measurements.Where(m => m.Timestamp < before).ExecuteDeleteAsync(cancellationToken);
}
