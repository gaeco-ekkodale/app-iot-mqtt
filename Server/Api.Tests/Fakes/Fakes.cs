// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.IotMqtt.Api.Messaging;
using Gaeco.IotMqtt.Api.Options;
using Gaeco.IotMqtt.Api.Services;
using Gaeco.IotMqtt.Domain.Graph;
using Gaeco.IotMqtt.Domain.Iot;
using Gaeco.IotMqtt.Domain.Models;
using Gaeco.IotMqtt.Domain.Repositories;
using Gaeco.Graph.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Gaeco.IotMqtt.Api.Tests.Fakes;

/// <summary>Records what would go into the inbox; a batch per call.</summary>
public sealed class RecordingWriter : IGraphWriter
{
    public List<(string UseCase, InboxEvent Event)> Sent { get; } = [];

    public List<(Guid UseCase, string? Actor, int Events)> Batches { get; } = [];

    public bool Fail { get; set; }

    public Task<string?> SendChangesAsync(Guid useCaseId, IReadOnlyCollection<InboxEvent> events, string? actor = null,
        CancellationToken cancellationToken = default)
    {
        if (Fail)
            throw new InvalidOperationException("broker down");
        if (events.Count == 0)
            return Task.FromResult<string?>(null);
        Sent.AddRange(events.Select(e => (useCaseId.ToString(), e)));
        Batches.Add((useCaseId, actor, events.Count));
        return Task.FromResult<string?>(Guid.NewGuid().ToString());
    }

    public IEnumerable<NodeUpserted> NodeUpserts => Sent.Select(s => s.Event).OfType<NodeUpserted>();

    public IEnumerable<T> Relations<T>() where T : RelationEvent => Sent.Select(s => s.Event).OfType<T>();
}

public sealed class InMemoryDataPoints : IDataPointRepository
{
    public Dictionary<Guid, DataPoint> Items { get; } = [];

    public Task<DataPoint?> FindAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(Items.GetValueOrDefault(id));

    public Task<IReadOnlyList<DataPoint>> FindManyAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DataPoint>>([.. ids.Distinct().Where(Items.ContainsKey).Select(id => Items[id])]);

    public Task<IReadOnlyList<DataPoint>> OfEdgeNodeAsync(string groupId, string edgeNodeId, string? deviceId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DataPoint>>([.. Items.Values.Where(p => p.GroupId == groupId && p.EdgeNodeId == edgeNodeId && (deviceId is null || p.DeviceId == deviceId))]);

    public Task<IReadOnlyList<DataPoint>> OfTargetAsync(Guid targetId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DataPoint>>([.. Items.Values.Where(p => p.TargetId == targetId || p.LinkedTargetId == targetId)]);

    public Task<IReadOnlyList<DataPoint>> WaitingAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DataPoint>>([.. Items.Values.Where(p => p.RequestedTargetId is not null && p.TargetId is null && !p.ManuallyAssigned)]);

    public Task<IReadOnlyList<DataPoint>> UnconfirmedAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DataPoint>>([.. Items.Values.Where(p => p.ConfirmedAt is null)]);

    public Task<IReadOnlyList<Guid>> TargetIdsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Guid>>([.. Items.Values.Select(p => p.TargetId).OfType<Guid>().Distinct()]);

    public Task<IReadOnlyList<DataPoint>> AllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DataPoint>>([.. Items.Values]);

    public Task<IReadOnlyList<DataPoint>> WithPendingValueAsync(int limit, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DataPoint>>([.. Items.Values.Where(p => p.LastValueAt is not null && (p.LastValueSentAt is null || p.LastValueAt > p.LastValueSentAt)).Take(limit)]);

    public Task<IReadOnlyList<DataPoint>> ListAsync(string? status, string? query, int limit, IReadOnlyCollection<Guid> assignedUseCases,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DataPoint>>([.. Items.Values.Where(p => status switch
        {
            null => true,
            DataPointStatus.NeedsAttention => p.TargetId is null || !(Guid.TryParse(p.UseCaseId, out var id) && assignedUseCases.Contains(id)),
            _ => p.Status == status,
        }).Take(limit)]);

    public Task<DataPointCounts> CountAsync(IReadOnlyCollection<Guid> assignedUseCases, CancellationToken cancellationToken = default) =>
        Task.FromResult(new DataPointCounts(Items.Count, Items.Values.Count(p => p.TargetId is not null), Items.Values.Count(p => p.Online),
            Items.Values.Count(p => !(Guid.TryParse(p.UseCaseId, out var id) && assignedUseCases.Contains(id)))));

    public Task<IReadOnlyList<DataPoint>> AboutAsync(IReadOnlyCollection<Guid> targetIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DataPoint>>([.. Items.Values.Where(p => p.TargetId is { } t && targetIds.Contains(t))]);

    public void Add(DataPoint point) => Items[point.Id] = point;

    public Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class InMemoryMeasurements : IMeasurementRepository
{
    public List<Measurement> Items { get; } = [];

    public Task AddAsync(IEnumerable<Measurement> measurements, CancellationToken cancellationToken = default)
    {
        Items.AddRange(measurements);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Measurement>> GetAsync(Guid dataPointId, DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Measurement>>([.. Items.Where(m => m.DataPointId == dataPointId && m.Timestamp >= from && m.Timestamp <= to).OrderBy(m => m.Timestamp).TakeLast(limit)]);

    public Task<long> CountAsync(Guid? dataPointId = null, CancellationToken cancellationToken = default) =>
        Task.FromResult((long)Items.Count(m => dataPointId is null || m.DataPointId == dataPointId));

    public Task<int> DeleteOlderThanAsync(DateTimeOffset before, CancellationToken cancellationToken = default) =>
        Task.FromResult(Items.RemoveAll(m => m.Timestamp < before));
}

public sealed class InMemoryProjection : IProjectionRepository
{
    public Dictionary<Guid, ProjectedNode> Nodes { get; } = [];

    public List<ProjectedEdge> Edges { get; } = [];

    public ProjectedNode Add(Guid id, string classification, string useCase, string? name = null)
    {
        var node = new ProjectedNode { Id = id, ClassificationIdentifier = classification, UseCaseIds = [Guid.Parse(useCase)], Name = name };
        Nodes[id] = node;
        return node;
    }

    public void Link(Guid subject, string property, Guid @object) =>
        Edges.Add(new ProjectedEdge { SubjectId = subject, PropertyUri = property, ObjectId = @object });

    /// <summary>Archives the node: it leaves the active graph, with its relations.</summary>
    public void Archive(Guid id)
    {
        Nodes.Remove(id);
        Edges.RemoveAll(e => e.SubjectId == id || e.ObjectId == id);
        Archived.Add(id);
    }

    public HashSet<Guid> Archived { get; } = [];

    public Task<ProjectedNode?> GetNodeAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(Nodes.GetValueOrDefault(id));

    public Task<IReadOnlyList<ProjectedNode>> GetNodesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProjectedNode>>([.. ids.Distinct().Where(Nodes.ContainsKey).Select(id => Nodes[id])]);

    public Task<IReadOnlyList<ProjectedEdge>> GetOutgoingAsync(IEnumerable<Guid> subjectIds, IReadOnlyCollection<string> propertyUris, CancellationToken cancellationToken = default)
    {
        var ids = subjectIds.ToHashSet();
        return Task.FromResult<IReadOnlyList<ProjectedEdge>>([.. Edges.Where(e => ids.Contains(e.SubjectId) && propertyUris.Contains(e.PropertyUri))]);
    }

    public Task<IReadOnlyList<ProjectedEdge>> GetIncomingAsync(IEnumerable<Guid> objectIds, IReadOnlyCollection<string> propertyUris, CancellationToken cancellationToken = default)
    {
        var ids = objectIds.ToHashSet();
        return Task.FromResult<IReadOnlyList<ProjectedEdge>>([.. Edges.Where(e => ids.Contains(e.ObjectId) && propertyUris.Contains(e.PropertyUri))]);
    }

    public Task<IReadOnlyList<ProjectedNode>> SearchAsync(string? query, IReadOnlyCollection<string> classificationPrefixes, int limit, Guid? useCaseId = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProjectedNode>>([.. Nodes.Values.Where(n => (useCaseId is null || n.UseCaseIds.Contains(useCaseId.Value))
            && classificationPrefixes.Any(p => n.ClassificationIdentifier.StartsWith(p, StringComparison.Ordinal))).Take(limit)]);

    public Task<IReadOnlySet<Guid>> GetArchivedAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlySet<Guid>>(ids.Where(Archived.Contains).ToHashSet());

    public Task<(int Nodes, int Edges)> CountAsync(CancellationToken cancellationToken = default) => Task.FromResult((Nodes.Count, Edges.Count));
}

/// <summary>The use cases assigned to the app, as a test sets them.</summary>
public sealed class FakeAssignedUseCases : IAssignedUseCases
{
    public List<Guid> Ids { get; } = [];

    public IReadOnlyList<Guid> UseCaseIds => [.. Ids.Order()];

    public bool Listed { get; set; } = true;

    public void Set(params string[] useCases)
    {
        Ids.Clear();
        Ids.AddRange(useCases.Select(Guid.Parse));
    }
}

/// <summary>The rights of the use cases on data points, as a test sets them; every property in every use case unless set.</summary>
public sealed class FakeDataPointRights : IDataPointRights
{
    /// <summary>The writable properties per use case; a use case not in it may write all.</summary>
    public Dictionary<Guid, IReadOnlySet<string>> Writable { get; } = [];

    public void Set(string useCase, params string[] properties) =>
        Writable[Guid.Parse(useCase)] = properties.ToHashSet(StringComparer.Ordinal);

    public Task<IReadOnlyDictionary<Guid, IReadOnlySet<string>>> WritableAsync(IReadOnlyCollection<Guid> useCaseIds,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlySet<string>>>(useCaseIds
            .Select(id => (Id: id, Properties: Writable.TryGetValue(id, out var set) ? set : IotVocabulary.Properties.ToHashSet(StringComparer.Ordinal)))
            .Where(x => x.Properties.Count > 0)
            .ToDictionary(x => x.Id, x => x.Properties));
}

/// <summary>A <see cref="DataPointService"/> on in-memory repositories, a fake clock and a recording producer.</summary>
public sealed class Harness
{
    public const string UseCase = "6f0f3c9e-2a41-4d5b-9a7e-0c1d2e3f4a5b";
    public const string Portfolio = "1b2c3d4e-5f60-4a7b-8c9d-0e1f2a3b4c5d";
    public const string Ifc = GraphVocabulary.Ifc;

    public InMemoryDataPoints Points { get; } = new();
    public InMemoryMeasurements Measurements { get; } = new();
    public InMemoryProjection Projection { get; } = new();
    public RecordingWriter Producer { get; } = new();
    public GraphSync Sync { get; } = new();
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 11, 9, 12, 0, 0, TimeSpan.Zero));
    public GraphVocabulary Vocabulary { get; } = new();

    /// <summary>Only <see cref="UseCase"/> unless a test assigns others.</summary>
    public FakeAssignedUseCases Assigned { get; } = new();

    /// <summary>Every property in every use case unless a test sets less.</summary>
    public FakeDataPointRights Rights { get; } = new();

    public Harness() => Assigned.Set(UseCase);

    public DataPointService Service(int intervalSeconds = 60, double deadband = 0) => new(
        Points, Measurements, Projection, Producer, Sync, Vocabulary, new DataPointLock(), Assigned, Rights,
        Microsoft.Extensions.Options.Options.Create(new LastValueThrottleOptions { IntervalSeconds = intervalSeconds, Deadband = deadband }),
        Clock, NullLogger<DataPointService>.Instance);

    public ViewService Views() => new(Points, Measurements, Projection, Vocabulary, Assigned);

    /// <summary>The user may assign in every use case.</summary>
    public static Task<string?> Allowed(Guid useCaseId, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
}
