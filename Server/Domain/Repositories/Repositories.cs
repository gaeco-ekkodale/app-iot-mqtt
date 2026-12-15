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

namespace Gaeco.IotMqtt.Domain.Repositories;

/// <summary>
/// The graph as the use cases of <see cref="Graph.IAssignedUseCases"/> see it, read-only: active nodes and the
/// relations whose two ends are active. A node seen by several use cases counts once, with all of them.
/// </summary>
public interface IProjectionRepository
{
    Task<ProjectedNode?> GetNodeAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProjectedNode>> GetNodesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>Edges with one of the properties that start at one of the subjects.</summary>
    Task<IReadOnlyList<ProjectedEdge>> GetOutgoingAsync(IEnumerable<Guid> subjectIds, IReadOnlyCollection<string> propertyUris,
        CancellationToken cancellationToken = default);

    /// <summary>Edges with one of the properties that end at one of the objects.</summary>
    Task<IReadOnlyList<ProjectedEdge>> GetIncomingAsync(IEnumerable<Guid> objectIds, IReadOnlyCollection<string> propertyUris,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Case-insensitive search over name and classification among nodes whose classification starts with one
    /// of the prefixes (the caller filters exactly with <c>GraphVocabulary.KindOf</c>); with
    /// <paramref name="useCaseId"/> only among the nodes of that assigned use case.
    /// </summary>
    Task<IReadOnlyList<ProjectedNode>> SearchAsync(string? query, IReadOnlyCollection<string> classificationPrefixes,
        int limit, Guid? useCaseId = null, CancellationToken cancellationToken = default);

    /// <summary>The nodes among <paramref name="ids"/> that are archived (deleted from the real world or withdrawn by every source).</summary>
    Task<IReadOnlySet<Guid>> GetArchivedAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default);

    Task<(int Nodes, int Edges)> CountAsync(CancellationToken cancellationToken = default);
}

public interface IDataPointRepository
{
    /// <summary>Tracked: changes are written by <see cref="SaveAsync"/>.</summary>
    Task<DataPoint?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Tracked.</summary>
    Task<IReadOnlyList<DataPoint>> FindManyAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>Tracked: every data point of an edge node, or of one device of it.</summary>
    Task<IReadOnlyList<DataPoint>> OfEdgeNodeAsync(string groupId, string edgeNodeId, string? deviceId,
        CancellationToken cancellationToken = default);

    /// <summary>Tracked: data points linked (or to be linked) to the target.</summary>
    Task<IReadOnlyList<DataPoint>> OfTargetAsync(Guid targetId, CancellationToken cancellationToken = default);

    /// <summary>Tracked: data points waiting for the target their birth named to appear in the graph.</summary>
    Task<IReadOnlyList<DataPoint>> WaitingAsync(CancellationToken cancellationToken = default);

    /// <summary>Tracked: data points the graph projection has not shown yet.</summary>
    Task<IReadOnlyList<DataPoint>> UnconfirmedAsync(CancellationToken cancellationToken = default);

    /// <summary>The distinct targets data points are linked to.</summary>
    Task<IReadOnlyList<Guid>> TargetIdsAsync(CancellationToken cancellationToken = default);

    /// <summary>Tracked: every data point.</summary>
    Task<IReadOnlyList<DataPoint>> AllAsync(CancellationToken cancellationToken = default);

    /// <summary>Tracked: data points whose last value may be due for the graph (newer than what was sent).</summary>
    Task<IReadOnlyList<DataPoint>> WithPendingValueAsync(int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Read-only listing with optional filters; <paramref name="assignedUseCases"/> decides the filter
    /// <see cref="Iot.DataPointStatus.NeedsAttention"/>.
    /// </summary>
    Task<IReadOnlyList<DataPoint>> ListAsync(string? status, string? query, int limit, IReadOnlyCollection<Guid> assignedUseCases,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts over every data point: linked to a target, online, and not written for want of a use case among
    /// <paramref name="assignedUseCases"/>.
    /// </summary>
    Task<DataPointCounts> CountAsync(IReadOnlyCollection<Guid> assignedUseCases, CancellationToken cancellationToken = default);

    /// <summary>Read-only: every data point about one of the targets.</summary>
    Task<IReadOnlyList<DataPoint>> AboutAsync(IReadOnlyCollection<Guid> targetIds, CancellationToken cancellationToken = default);

    void Add(DataPoint point);

    Task SaveAsync(CancellationToken cancellationToken = default);
}

public sealed record DataPointCounts(int Total, int Assigned, int Online, int WithoutUseCase);

public interface IMeasurementRepository
{
    Task AddAsync(IEnumerable<Measurement> measurements, CancellationToken cancellationToken = default);

    /// <summary>Values of one data point in [from, to], oldest first, at most <paramref name="limit"/> (the newest ones).</summary>
    Task<IReadOnlyList<Measurement>> GetAsync(Guid dataPointId, DateTimeOffset from, DateTimeOffset to, int limit,
        CancellationToken cancellationToken = default);

    Task<long> CountAsync(Guid? dataPointId = null, CancellationToken cancellationToken = default);

    /// <summary>Deletes the values older than <paramref name="before"/> (history retention) and returns how many.</summary>
    Task<int> DeleteOlderThanAsync(DateTimeOffset before, CancellationToken cancellationToken = default);
}
