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
using Gaeco.IotMqtt.Domain.Graph;
using Gaeco.IotMqtt.Domain.Iot;
using Gaeco.IotMqtt.Domain.Models;
using Gaeco.IotMqtt.Domain.Repositories;
using Gaeco.IotMqtt.Sparkplug;
using Microsoft.Extensions.Options;

namespace Gaeco.IotMqtt.Api.Services;

/// <summary>
/// Serializes every change of data points: the MQTT host, the graph sync and the REST API all write them,
/// and a data point must not be planned twice from the same state.
/// </summary>
public sealed class DataPointLock
{
    public SemaphoreSlim Gate { get; } = new(1, 1);
}

/// <summary>A failed request on a data point, with its HTTP status.</summary>
public sealed class DataPointException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

/// <summary>Result of a Sparkplug DATA message for the host: whether it should ask for a rebirth.</summary>
public sealed record DataResult(int Stored, bool NeedsRebirth);

/// <summary>Result of a graph sync: events sent, whether a write failed, and when the next pending last value is due.</summary>
public sealed record SyncResult(int Sent, bool Failed, DateTimeOffset? NextDue);

/// <summary>A data point after a user's change, and the batch that carries it to the graph (null: nothing to write).</summary>
public sealed record AssignResult(DataPoint DataPoint, string? BatchId, string UseCaseId);

/// <summary>
/// The host application logic of UC-12 5.1: a birth creates or updates one data point per metric and links
/// it to its target (steps 2-3), every value goes to the history (5), the last value reaches the graph
/// throttled (6), a death sets the status offline (A3). Only data point nodes and their own isAbout edges are
/// written (BR-02), as change batches into the app's inbox; every check happens here, the event router checks
/// only the rights of the use case (BR-05). A data point is written only in a use case assigned to the app
/// (<see cref="IAssignedUseCases"/>): its own, set automatically when only one fits, else chosen by the user; and
/// only with the properties that use case may write (<see cref="IDataPointRights"/>), the others wait until it may.
/// </summary>
public class DataPointService(
    IDataPointRepository points,
    IMeasurementRepository measurements,
    IProjectionRepository projection,
    IGraphWriter writer,
    GraphSync sync,
    GraphVocabulary vocabulary,
    DataPointLock dataPointLock,
    IAssignedUseCases assigned,
    IDataPointRights rights,
    IOptions<LastValueThrottleOptions> throttle,
    TimeProvider clock,
    ILogger<DataPointService> logger)
{
    /// <summary>Metric property with the graph node a data point is about (mock / pre-configured gateways, UC-12 2.6).</summary>
    public const string TargetProperty = "gaecoNodeId";

    /// <summary>
    /// The longest value (as text) that goes into the history and the graph. A sensor value is short; a longer
    /// one (a file or byte metric, a text dump) is not stored, so it cannot fill the database or the graph.
    /// </summary>
    public const int MaxValueLength = 1024;

    private readonly LastValuePolicy _policy = new(TimeSpan.FromSeconds(throttle.Value.IntervalSeconds), throttle.Value.Deadband);

    // ------------------------------------------------------------------ Sparkplug

    /// <summary>NBIRTH (deviceId null) or DBIRTH: one data point per metric, linked when the target is known.</summary>
    public async Task<int> BirthAsync(string groupId, string edgeNodeId, string? deviceId, SparkplugPayload payload,
        CancellationToken cancellationToken)
    {
        await dataPointLock.Gate.WaitAsync(cancellationToken);
        try
        {
            var now = clock.GetUtcNow();
            var device = deviceId ?? string.Empty;
            var metrics = payload.Metrics.Where(m => m.Name is not null && !m.IsControl && IsValidName(m.Name)).ToList();
            var ids = metrics.Select(m => IotVocabulary.NodeId(groupId, edgeNodeId, deviceId, m.Name!)).ToList();
            var existing = (await points.FindManyAsync(ids, cancellationToken)).ToDictionary(p => p.Id);
            var targets = (await projection.GetNodesAsync(
                    metrics.Select(m => ParseGuid(m.Property(TargetProperty))).OfType<Guid>(), cancellationToken))
                .ToDictionary(n => n.Id);

            var values = new List<Measurement>();
            var touched = new List<DataPoint>();
            for (var i = 0; i < metrics.Count; i++)
            {
                var metric = metrics[i];
                if (!existing.TryGetValue(ids[i], out var point))
                {
                    point = new DataPoint
                    {
                        Id = ids[i],
                        GroupId = groupId,
                        EdgeNodeId = edgeNodeId,
                        DeviceId = device,
                        MetricName = metric.Name!,
                        CreatedAt = now,
                    };
                    points.Add(point);
                }

                point.DataType = SparkplugBCodec.TypeName(metric.DataType);
                point.Unit = (metric.Property("engUnit") ?? metric.Property("unit")) is { } unit && IsValidName(unit) ? unit : null;
                point.Alias = metric.Alias is { } alias ? (long)alias : null;
                point.Online = true;
                point.OfflineSince = null;
                point.BirthAt = now;
                ResolveTarget(point, ParseGuid(metric.Property(TargetProperty)), targets);
                ChooseUseCase(point, null);

                if (Value(point, metric, payload, now) is { } measurement)
                    values.Add(measurement);
                point.UpdatedAt = now;
                touched.Add(point);
            }

            if (values.Count > 0)
                await measurements.AddAsync(values, cancellationToken);
            await points.SaveAsync(cancellationToken);

            var (sent, _, _) = await PublishAsync(touched, p => _policy.IsDue(p, now), now, null, cancellationToken);
            logger.LogInformation("{Kind} {Group}/{EdgeNode}/{Device}: {Count} data point(s), {Linked} linked, {Events} graph event(s).",
                deviceId is null ? "NBIRTH" : "DBIRTH", groupId, edgeNodeId, device, touched.Count,
                touched.Count(p => p.TargetId is not null), sent);
            return touched.Count;
        }
        finally
        {
            dataPointLock.Gate.Release();
        }
    }

    /// <summary>NDATA/DDATA: every value into the history; the graph gets the last value through <see cref="SyncAsync"/>.</summary>
    public async Task<DataResult> DataAsync(string groupId, string edgeNodeId, string? deviceId, SparkplugPayload payload,
        Func<SparkplugMetric, string?> resolveName, CancellationToken cancellationToken)
    {
        await dataPointLock.Gate.WaitAsync(cancellationToken);
        try
        {
            var now = clock.GetUtcNow();
            var needsRebirth = false;
            var byId = new Dictionary<Guid, SparkplugMetric>();
            foreach (var metric in payload.Metrics)
            {
                var name = resolveName(metric);
                if (name is null)
                {
                    needsRebirth = true; // alias without birth
                    continue;
                }

                if (SparkplugMetric.IsControlName(name) || !IsValidName(name))
                    continue;
                byId[IotVocabulary.NodeId(groupId, edgeNodeId, deviceId, name)] = metric;
            }

            var known = await points.FindManyAsync(byId.Keys, cancellationToken);
            if (known.Count < byId.Count)
                needsRebirth = true; // a metric the birth did not announce

            var values = new List<Measurement>();
            foreach (var point in known)
            {
                if (Value(point, byId[point.Id], payload, now) is { } measurement)
                    values.Add(measurement);
                if (!point.Online)
                {
                    // Data after a death without new birth: the device is evidently back.
                    point.Online = true;
                    point.OfflineSince = null;
                }

                point.UpdatedAt = now;
            }

            if (values.Count > 0)
                await measurements.AddAsync(values, cancellationToken);
            await points.SaveAsync(cancellationToken);
            if (values.Count > 0)
                sync.ValuesArrived();
            return new DataResult(values.Count, needsRebirth);
        }
        finally
        {
            dataPointLock.Gate.Release();
        }
    }

    /// <summary>NDEATH (deviceId null: the edge node and all its devices) or DDEATH: status offline, one event per data point.</summary>
    public async Task<int> DeathAsync(string groupId, string edgeNodeId, string? deviceId, CancellationToken cancellationToken)
    {
        await dataPointLock.Gate.WaitAsync(cancellationToken);
        try
        {
            var now = clock.GetUtcNow();
            var affected = (await points.OfEdgeNodeAsync(groupId, edgeNodeId, deviceId, cancellationToken))
                .Where(p => p.Online).ToList();
            foreach (var point in affected)
            {
                point.Online = false;
                point.OfflineSince = now;
                point.UpdatedAt = now;
            }

            await points.SaveAsync(cancellationToken);
            var (sent, _, _) = await PublishAsync(affected, _ => false, now, null, cancellationToken);
            logger.LogInformation("{Kind} {Group}/{EdgeNode}/{Device}: {Count} data point(s) offline, {Events} graph event(s).",
                deviceId is null ? "NDEATH" : "DDEATH", groupId, edgeNodeId, deviceId ?? "*", affected.Count, sent);
            return affected.Count;
        }
        finally
        {
            dataPointLock.Gate.Release();
        }
    }

    // ------------------------------------------------------------------ graph sync

    /// <summary>
    /// Writes the last values that are due (BR-04), one batch per use case. With <paramref name="reconcile"/> (the
    /// graph projection is complete) it first links the data points whose target appeared, unlinks those whose
    /// target was archived (E5) and confirms the nodes the graph shows. With <paramref name="full"/> every data
    /// point is planned, so a write that failed earlier is repeated; nothing is sent for what the graph has.
    /// </summary>
    public async Task<SyncResult> SyncAsync(bool reconcile, bool full, CancellationToken cancellationToken)
    {
        await dataPointLock.Gate.WaitAsync(cancellationToken);
        try
        {
            var now = clock.GetUtcNow();
            var changed = reconcile ? await ReconcileAsync(now, cancellationToken) : [];
            var pending = await points.WithPendingValueAsync(PendingBatch, cancellationToken);

            var plan = new Dictionary<Guid, DataPoint>();
            if (full)
            {
                foreach (var point in await points.AllAsync(cancellationToken))
                    plan[point.Id] = point;
            }
            foreach (var point in pending.Where(p => _policy.IsDue(p, now)).Concat(changed))
                plan[point.Id] = point;

            var (sent, failed, _) = plan.Count == 0
                ? (0, false, (string?)null)
                : await PublishAsync(plan.Values, p => _policy.IsDue(p, now), now, null, cancellationToken);

            // A full window only means more is due when this round wrote something; otherwise (values not due yet,
            // a failed write) the sync would run again at once and keep the lock in a loop.
            var nextDue = pending.Count >= PendingBatch && sent > 0 && !failed
                ? now // more pending values than one round takes
                : pending.Select(_policy.DueAt).Where(at => at > now).Min();
            if (sent > 0)
                logger.LogDebug("Graph sync: {Count} graph event(s) sent.", sent);
            return new SyncResult(sent, failed, nextDue);
        }
        finally
        {
            dataPointLock.Gate.Release();
        }
    }

    /// <summary>Data points per sync round that may carry a pending last value.</summary>
    private const int PendingBatch = 1000;

    /// <summary>Returns the data points whose link changed.</summary>
    private async Task<List<DataPoint>> ReconcileAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var changed = new List<DataPoint>();

        // Births that came before their target reached the graph.
        var waiting = await points.WaitingAsync(cancellationToken);
        if (waiting.Count > 0)
        {
            var targets = (await projection.GetNodesAsync(waiting.Select(p => p.RequestedTargetId!.Value), cancellationToken))
                .ToDictionary(n => n.Id);
            foreach (var point in waiting.Where(p => targets.ContainsKey(p.RequestedTargetId!.Value)))
            {
                ResolveTarget(point, point.RequestedTargetId, targets);
                if (point.TargetId is null)
                    continue;
                point.UpdatedAt = now;
                changed.Add(point);
                logger.LogInformation("Node {Node} appeared: data point {Point} linked.", point.TargetId, point.DisplayName);
            }
        }

        // Targets deleted in the real world (archived): the data points stay, not assigned; the link is withdrawn.
        var archived = await projection.GetArchivedAsync(await points.TargetIdsAsync(cancellationToken), cancellationToken);
        foreach (var targetId in archived)
        {
            foreach (var point in (await points.OfTargetAsync(targetId, cancellationToken)).Where(p => p.TargetId == targetId))
            {
                point.TargetId = null;
                point.TargetClassification = null;
                point.ManuallyAssigned = false;
                point.UpdatedAt = now;
                changed.Add(point);
            }

            logger.LogInformation("Target {Node} archived: its data points are not assigned any more.", targetId);
        }

        // The event router accepted the node: it shows in the graph.
        var unconfirmed = await points.UnconfirmedAsync(cancellationToken);
        if (unconfirmed.Count > 0)
        {
            var shown = (await projection.GetNodesAsync(unconfirmed.Select(p => p.Id), cancellationToken)).Select(n => n.Id).ToHashSet();
            foreach (var point in unconfirmed.Where(p => shown.Contains(p.Id)))
                point.ConfirmedAt = now;
        }

        await points.SaveAsync(cancellationToken);
        return changed;
    }

    // ------------------------------------------------------------------ assignment (UC-12 A1, E1, E5)

    /// <summary>Links the data point to a sensor, space, storey or building (null: removes the link).</summary>
    /// <param name="useCaseId">
    /// The assigned use case the data point is written to from now on; null keeps its own while it is assigned,
    /// or takes the only one that fits.
    /// </param>
    /// <param name="actor">The Keycloak <c>sub</c> of the user, written as the batch's <c>Actor</c>.</param>
    /// <param name="assignedBy">The user's name, kept with the data point.</param>
    /// <param name="denied">
    /// Why the user may not write data points in the use case the batch goes to (<see cref="AssignPermission"/>);
    /// null when the user may. A refusal is a 403 and changes nothing.
    /// </param>
    public async Task<AssignResult> AssignAsync(Guid dataPointId, Guid? targetId, Guid? useCaseId, string? actor, string? assignedBy,
        Func<Guid, CancellationToken, Task<string?>> denied, CancellationToken cancellationToken)
    {
        if (!assigned.Listed)
            throw new DataPointException(503, "Die Use Cases der App werden noch gelesen; bitte gleich noch einmal versuchen.");

        ProjectedNode? target = null;
        if (targetId is { } id)
        {
            target = await projection.GetNodeAsync(id, cancellationToken)
                     ?? throw new DataPointException(404, $"Node {id} is not in the graph of the app's use cases.");
            if (!vocabulary.IsTarget(target.ClassificationIdentifier))
                throw new DataPointException(422,
                    $"A data point can only be about a sensor, space, storey or building, not {NodeValues.LocalName(target.ClassificationIdentifier)}.");
        }

        await dataPointLock.Gate.WaitAsync(cancellationToken);
        try
        {
            var point = await points.FindAsync(dataPointId, cancellationToken)
                        ?? throw new DataPointException(404, $"Data point {dataPointId} not found.");

            // The batch goes to an assigned use case that sees the target: the user must be allowed to write there.
            var writeUseCase = useCaseId ?? OwnOrOnly(point, target)
                ?? throw new DataPointException(409, string.IsNullOrEmpty(point.UseCaseId)
                    ? "Bitte einen Use Case wählen, in den der Datenpunkt geschrieben wird."
                    : $"Der Use Case {point.UseCaseId} des Datenpunkts ist der App nicht mehr zugewiesen. Bitte einen der zugewiesenen wählen.");
            if (!assigned.Contains(writeUseCase))
                throw new DataPointException(409,
                    $"Der Use Case {writeUseCase} ist der App nicht zugewiesen. Ein Administrator weist Use Cases in PlatformConfig zu.");
            if (target is not null && !target.UseCaseIds.Contains(writeUseCase))
                throw new DataPointException(422,
                    $"{target.Name ?? target.Id.ToString()} ist im Use Case {writeUseCase} nicht sichtbar. Bitte einen Ort dieses Use Cases oder einen anderen Use Case wählen.");
            if (await denied(writeUseCase, cancellationToken) is { } reason)
                throw new DataPointException(403, reason);
            await WithdrawFromAsync(point, writeUseCase, actor, denied, cancellationToken);

            var now = clock.GetUtcNow();
            point.TargetId = target?.Id;
            point.TargetClassification = target?.ClassificationIdentifier;
            point.ManuallyAssigned = target is not null;
            point.AssignedBy = target is null ? null : assignedBy;
            point.UpdatedAt = now;
            MoveTo(point, writeUseCase);
            await points.SaveAsync(cancellationToken);
            var (_, failed, batchId) = await PublishAsync([point], _ => false, now, actor, cancellationToken);
            if (failed)
                throw new DataPointException(503, "The assignment is saved, but the graph could not be written; it is retried.");
            logger.LogInformation("Data point {Id} {Action} by {Actor}.", point.Id,
                target is null ? "unassigned" : $"assigned to {target.Id} ({NodeValues.LocalName(target.ClassificationIdentifier)})", actor);
            return new AssignResult(point, batchId, point.UseCaseId);
        }
        finally
        {
            dataPointLock.Gate.Release();
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// The target of a birth: the node named by gaecoNodeId when it exists and may be a target; a manual
    /// assignment wins. An unknown or wrong node leaves the point not assigned (E1); it is linked later when
    /// the node appears (<see cref="SyncAsync"/> after the projection caught up).
    /// </summary>
    private void ResolveTarget(DataPoint point, Guid? requested, IReadOnlyDictionary<Guid, ProjectedNode> targets)
    {
        point.RequestedTargetId = requested;
        if (point.ManuallyAssigned || requested is null)
            return;

        if (targets.TryGetValue(requested.Value, out var node) && vocabulary.IsTarget(node.ClassificationIdentifier))
        {
            point.TargetId = node.Id;
            point.TargetClassification = node.ClassificationIdentifier;
            ChooseUseCase(point, node);
            return;
        }

        if (node is not null)
            logger.LogWarning("gaecoNodeId {Node} of {Point} is a {Class}, which a data point cannot be about.",
                node.Id, point.DisplayName, NodeValues.LocalName(node.ClassificationIdentifier));
        // After a start the projection shows nothing until it lists its use cases: an existing link stays.
        else if (!assigned.Listed && point.TargetId == requested)
            return;
        point.TargetId = null;
        point.TargetClassification = null;
    }

    /// <summary>
    /// Sets the use case of a data point that has none when only one fits: the only assigned use case that sees
    /// its target, else the only one assigned. A use case once set stays; one no longer assigned is not replaced.
    /// </summary>
    private bool ChooseUseCase(DataPoint point, ProjectedNode? target)
    {
        if (!string.IsNullOrEmpty(point.UseCaseId) || OnlyFitting(target) is not { } useCaseId)
            return false;
        point.UseCaseId = useCaseId.ToString();
        return true;
    }

    /// <summary>The data point's use case while it is assigned; for one without, the only one that fits.</summary>
    private Guid? OwnOrOnly(DataPoint point, ProjectedNode? target) =>
        string.IsNullOrEmpty(point.UseCaseId) ? OnlyFitting(target) : WriteUseCase(point);

    /// <summary>The only assigned use case that sees the target, else the only one assigned.</summary>
    private Guid? OnlyFitting(ProjectedNode? target) =>
        (target is null ? null : assigned.Only(target.UseCaseIds)) ?? assigned.Only();

    /// <summary>The use case the data point is written to; null while none is chosen or its use case is not assigned.</summary>
    private Guid? WriteUseCase(DataPoint point) =>
        ParseGuid(point.UseCaseId) is { } id && assigned.Contains(id) ? id : null;

    /// <summary>
    /// Before a move to <paramref name="to"/>: takes the data point out of its use case while that is still assigned,
    /// so it is not left there as a stale copy. The user must be allowed to write there too; a failed send is a 503
    /// and changes nothing. A use case no longer assigned cannot be written: what the point left there stays.
    /// </summary>
    private async Task WithdrawFromAsync(DataPoint point, Guid to, string? actor,
        Func<Guid, CancellationToken, Task<string?>> denied, CancellationToken cancellationToken)
    {
        if (WriteUseCase(point) is not { } from || from == to || DataPointGraph.Withdraw(point, from) is not { Count: > 0 } events)
            return;
        if (await denied(from, cancellationToken) is { } reason)
            throw new DataPointException(403, reason);
        try
        {
            await writer.SendChangesAsync(from, events, actor, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Withdrawing data point {Id} from use case {UseCase} failed.", point.Id, from);
            sync.WriteFailed();
            throw new DataPointException(503, "Der Datenpunkt konnte nicht aus seinem bisherigen Use Case entfernt werden; nichts geändert, bitte noch einmal versuchen.");
        }
    }

    /// <summary>
    /// Writes the data point in <paramref name="useCaseId"/> from now on. Moved from another use case, the node is
    /// stated there in full with its link.
    /// </summary>
    private static void MoveTo(DataPoint point, Guid useCaseId)
    {
        var id = useCaseId.ToString();
        if (string.Equals(point.UseCaseId, id, StringComparison.OrdinalIgnoreCase))
            return;
        if (!string.IsNullOrEmpty(point.UseCaseId))
        {
            point.SentProperties = new Dictionary<string, string>(StringComparer.Ordinal);
            point.LastValueSentAt = null;
            point.LinkedTargetId = null;
        }

        point.UseCaseId = id;
    }

    /// <summary>A metric name or unit the host keeps: not longer than the ids of the topic.</summary>
    private static bool IsValidName(string name) => name.Length <= SparkplugTopic.MaxIdLength;

    private static Measurement? Value(DataPoint point, SparkplugMetric metric, SparkplugPayload payload, DateTimeOffset now)
    {
        if (metric.Value.IsNull || metric.Value.Text is not { Length: <= MaxValueLength } text)
            return null;
        var at = metric.Timestamp ?? payload.Timestamp ?? now;
        if (point.LastValueAt is null || at >= point.LastValueAt)
        {
            point.LastValue = text;
            point.LastNumber = metric.Value.Number;
            point.LastValueAt = at;
        }

        return new Measurement { DataPointId = point.Id, Timestamp = at, Number = metric.Value.Number, Text = text };
    }

    /// <summary>
    /// Plans and sends one change batch per use case; a point whose batch was not written keeps its old state, and
    /// the graph sync retries. A point without an assigned use case, or in one that may not write data points, is
    /// skipped; only the properties the use case may write are sent. Returns the events sent, whether a batch failed,
    /// and the id of the last batch.
    /// </summary>
    private async Task<(int Sent, bool Failed, string? BatchId)> PublishAsync(IEnumerable<DataPoint> batch,
        Func<DataPoint, bool> includeLastValue, DateTimeOffset now, string? actor, CancellationToken cancellationToken)
    {
        var sent = 0;
        var failed = false;
        string? batchId = null;
        var list = batch.ToList();
        var open = list.Where(p => string.IsNullOrEmpty(p.UseCaseId)).ToList();
        var targets = open.Count == 0
            ? new Dictionary<Guid, ProjectedNode>()
            : (await projection.GetNodesAsync(open.Select(p => p.TargetId).OfType<Guid>(), cancellationToken)).ToDictionary(n => n.Id);
        var chosen = open.Count(p => ChooseUseCase(p, p.TargetId is { } t ? targets.GetValueOrDefault(t) : null));
        var groups = list.GroupBy(WriteUseCase).ToList();
        var useCases = groups.Select(g => g.Key).OfType<Guid>().ToList();
        var writable = useCases.Count == 0 ? new Dictionary<Guid, IReadOnlySet<string>>() : await rights.WritableAsync(useCases, cancellationToken);
        foreach (var group in groups)
        {
            if (group.Key is not { } useCaseId)
            {
                // Shown in the app and counted in the status; the event router would refuse the batch.
                logger.LogDebug("{Count} data point(s) are not written: no use case assigned to the app is chosen for them.", group.Count());
                continue;
            }

            if (!writable.TryGetValue(useCaseId, out var properties))
            {
                // The event router would refuse the batch; sent once the rights change (AccessRightsChanged).
                logger.LogDebug("{Count} data point(s) are not written: use case {UseCase} may not write {Class}.",
                    group.Count(), useCaseId, IotVocabulary.DataPoint);
                continue;
            }

            var plans = group.Select(p => (Point: p, Plan: DataPointGraph.Plan(p, includeLastValue(p), useCaseId, properties)))
                .Where(x => !x.Plan.IsEmpty).ToList();
            if (plans.Count == 0)
                continue;
            var events = plans.SelectMany(x => x.Plan.Events).ToList();
            try
            {
                batchId = await writer.SendChangesAsync(useCaseId, events, actor, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Writing {Count} graph event(s) for use case {UseCase} failed; retried later.", events.Count, useCaseId);
                failed = true;
                sync.WriteFailed();
                continue;
            }

            sent += events.Count;
            foreach (var (point, plan) in plans)
                DataPointGraph.Applied(point, plan, now);
        }

        if (sent > 0 || chosen > 0)
            await points.SaveAsync(cancellationToken);
        return (sent, failed, batchId);
    }

    private static Guid? ParseGuid(string? value) => Guid.TryParse(value, out var id) ? id : null;
}
