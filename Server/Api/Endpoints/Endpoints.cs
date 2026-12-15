// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Security.Claims;
using Gaeco.IotMqtt.Api.Mqtt;
using Gaeco.IotMqtt.Api.Options;
using Gaeco.IotMqtt.Api.Services;
using Gaeco.IotMqtt.Domain.Graph;
using Gaeco.IotMqtt.Domain.Repositories;
using FastEndpoints;
using Gaeco.Graph.Projection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Gaeco.IotMqtt.Api.Endpoints;

internal static class Http
{
    /// <summary>The Keycloak <c>sub</c> of the user: the <c>Actor</c> of the batches written for them.</summary>
    public static string? Actor(ClaimsPrincipal user) =>
        user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    /// <summary>The user's name, shown with what they did.</summary>
    public static string? Name(ClaimsPrincipal user) => user.FindFirst("preferred_username")?.Value ?? Actor(user);
}

// ---------------------------------------------------------------- data points

public sealed class ListDataPointsRequest
{
    /// <summary>online | offline | not assigned | needs attention (not assigned, or without an assigned use case)</summary>
    [QueryParam]
    public string? Status { get; set; }

    /// <summary>Search over group, edge node, device and metric.</summary>
    [QueryParam]
    public string? Q { get; set; }

    [QueryParam]
    public int Limit { get; set; } = 1000;
}

/// <summary>GET /api/datapoints - every data point with its current value and status.</summary>
public sealed class ListDataPointsEndpoint(ViewService views) : Endpoint<ListDataPointsRequest, IReadOnlyList<DataPointView>>
{
    public override void Configure()
    {
        Get("datapoints");
        Summary(s => s.Summary = "Data points (one per Sparkplug metric), filtered by status (online, offline, not assigned, needs attention) and text.");
    }

    public override async Task HandleAsync(ListDataPointsRequest req, CancellationToken ct) =>
        await Send.OkAsync(await views.ListAsync(req.Status, req.Q, req.Limit, ct), ct);
}

public sealed class DataPointRequest
{
    public Guid Id { get; set; }
}

/// <summary>GET /api/datapoints/{id} - one data point with its place.</summary>
public sealed class GetDataPointEndpoint(ViewService views) : Endpoint<DataPointRequest, DataPointView>
{
    public override void Configure()
    {
        Get("datapoints/{id}");
        Summary(s => s.Summary = "One data point with current value, status, target and location chain.");
    }

    public override async Task HandleAsync(DataPointRequest req, CancellationToken ct)
    {
        if (await views.GetAsync(req.Id, ct) is { } view)
            await Send.OkAsync(view, ct);
        else
            await Send.NotFoundAsync(ct);
    }
}

public sealed class HistoryRequest
{
    public Guid Id { get; set; }

    [QueryParam]
    public DateTimeOffset? From { get; set; }

    [QueryParam]
    public DateTimeOffset? To { get; set; }

    [QueryParam]
    public int Limit { get; set; } = 5000;
}

/// <summary>GET /api/datapoints/{id}/history - stored values (UC-12 BR-03), default the last 24 h.</summary>
public sealed class GetHistoryEndpoint(ViewService views) : Endpoint<HistoryRequest, History>
{
    public override void Configure()
    {
        Get("datapoints/{id}/history");
        Summary(s => s.Summary = "Values of a data point in [from, to] (default: last 24 h), oldest first, at most limit (the newest).");
    }

    public override async Task HandleAsync(HistoryRequest req, CancellationToken ct)
    {
        if (await views.HistoryAsync(req.Id, req.From, req.To, req.Limit, ct) is { } history)
            await Send.OkAsync(history, ct);
        else
            await Send.NotFoundAsync(ct);
    }
}

public sealed class AssignRequest
{
    public Guid Id { get; set; }

    /// <summary>The sensor, space, storey or building; null removes the link.</summary>
    public Guid? TargetId { get; set; }

    /// <summary>
    /// The use case (assigned to the app) the data point is written to from now on; null keeps its own while it is
    /// assigned, or takes the only one that fits.
    /// </summary>
    public Guid? UseCaseId { get; set; }
}

/// <summary>PUT /api/datapoints/{id}/target - assigns a data point (UC-12 A1, PBI 10021).</summary>
/// <param name="BatchId">The change batch that carries the assignment to the graph (GET /api/batches/{batchId}); null when the graph had it already.</param>
public sealed record AssignResponse(DataPointView DataPoint, string? BatchId, string UseCaseId);

public sealed class AssignDataPointEndpoint(DataPointService dataPoints, ViewService views, AssignPermission permission)
    : Endpoint<AssignRequest, AssignResponse>
{
    public override void Configure()
    {
        Put("datapoints/{id}/target");
        Summary(s =>
        {
            s.Summary = "Link the data point to a sensor, space, storey or building (mont:isAbout), or unlink it (targetId null).";
            s.Description = "Written as one change batch into the app's inbox, in the chosen use case (useCaseId), else the data point's. 403: none of the user's groups may write IoT data points in the use case; 404: unknown data point or node; 409: no use case chosen, or the use case is not assigned to the app; 422: the node is not a sensor, space, storey or building, or not in the use case; 503: the assigned use cases are not read yet, or saved but the graph could not be written yet (retried).";
        });
    }

    public override async Task HandleAsync(AssignRequest req, CancellationToken ct)
    {
        try
        {
            var result = await dataPoints.AssignAsync(req.Id, req.TargetId, req.UseCaseId, Http.Actor(User), Http.Name(User),
                (useCaseId, cancellationToken) => permission.DeniedAsync(User, useCaseId, cancellationToken), ct);
            await Send.OkAsync(new AssignResponse((await views.GetAsync(req.Id, ct))!, result.BatchId, result.UseCaseId), ct);
        }
        catch (DataPointException ex)
        {
            await Send.ResultAsync(Results.Problem(detail: ex.Message, statusCode: ex.StatusCode));
        }
    }
}

public sealed class BatchRequest
{
    public string BatchId { get; set; } = string.Empty;
}

/// <param name="Nodes">Nodes the batch changed.</param>
/// <param name="Conflicts">Open conflicts it left (resolved in the Event Router).</param>
public sealed record BatchResponse(string BatchId, Guid UseCaseId, int Nodes, int Relations, int Conflicts);

/// <summary>GET /api/batches/{batchId} - whether a batch of this app is applied in the graph; 404 while it is not.</summary>
public sealed class GetBatchEndpoint(IGraphQueries graph, IAssignedUseCases assigned) : Endpoint<BatchRequest, BatchResponse>
{
    public override void Configure()
    {
        Get("batches/{batchId}");
        Summary(s =>
        {
            s.Summary = "The applied batch with its counts, once the graph projection holds it.";
            s.Description = "404 while the event router has not applied it. A rejected batch stays 404; its reasons are in the Event Router.";
        });
    }

    public override async Task HandleAsync(BatchRequest req, CancellationToken ct)
    {
        var useCases = assigned.UseCaseIds.ToList();
        var batch = await graph.Batches
            .Where(b => b.BatchId == req.BatchId && useCases.Contains(b.UseCaseId))
            .Select(b => new BatchResponse(b.BatchId, b.UseCaseId, b.Nodes, b.Relations, b.Conflicts))
            .FirstOrDefaultAsync(ct);
        if (batch is null)
            await Send.NotFoundAsync(ct);
        else
            await Send.OkAsync(batch, ct);
    }
}

// ---------------------------------------------------------------- nodes (viewer)

public sealed class NodeRequest
{
    public Guid Id { get; set; }

    /// <summary>Include the data points of every node below (default true).</summary>
    [QueryParam]
    public bool Descendants { get; set; } = true;
}

/// <summary>GET /api/nodes/{id}/datapoints - what the node viewer shows (UC-12 5.1 step 7, A2; PBI 10022).</summary>
public sealed class NodeDataPointsEndpoint(ViewService views) : Endpoint<NodeRequest, NodeDataPoints>
{
    public override void Configure()
    {
        Get("nodes/{id}/datapoints");
        Summary(s => s.Summary = "The node, its location chain and the data points about it and (descendants=true) about every node below it.");
    }

    public override async Task HandleAsync(NodeRequest req, CancellationToken ct) =>
        await Send.OkAsync(await views.ForNodeAsync(req.Id, req.Descendants, ct), ct);
}

public sealed class SearchTargetsRequest
{
    [QueryParam]
    public string? Q { get; set; }

    [QueryParam]
    public int Limit { get; set; } = 50;

    /// <summary>Only the places of this use case (the one the data point is written to).</summary>
    [QueryParam]
    public Guid? UseCaseId { get; set; }
}

/// <summary>GET /api/targets/search - the nodes a data point may be assigned to.</summary>
public sealed class SearchTargetsEndpoint(ViewService views) : Endpoint<SearchTargetsRequest, IReadOnlyList<PlaceView>>
{
    public override void Configure()
    {
        Get("targets/search");
        Summary(s => s.Summary = "Sensors, spaces, storeys and buildings by name, class or id; with useCaseId only those of that assigned use case.");
    }

    public override async Task HandleAsync(SearchTargetsRequest req, CancellationToken ct) =>
        await Send.OkAsync(await views.SearchTargetsAsync(req.Q, req.Limit, req.UseCaseId, ct), ct);
}

/// <summary>GET /api/devices - Sparkplug devices with their data points.</summary>
public sealed class DevicesEndpoint(ViewService views) : EndpointWithoutRequest<IReadOnlyList<DeviceView>>
{
    public override void Configure()
    {
        Get("devices");
        Summary(s => s.Summary = "Sparkplug devices (group / edge node / device) with online state and data point counts.");
    }

    public override async Task HandleAsync(CancellationToken ct) => await Send.OkAsync(await views.DevicesAsync(ct), ct);
}

// ---------------------------------------------------------------- use cases

/// <summary>GET /api/usecases - the use cases assigned to the app, by name: the choice for writing a data point.</summary>
public sealed class UseCasesEndpoint(UseCaseCatalog catalog) : EndpointWithoutRequest<AssignedUseCasesView>
{
    public override void Configure()
    {
        Get("usecases");
        Summary(s => s.Summary = "The use cases the admin assigned to the app in PlatformConfig; listed is false while they are still read.");
    }

    public override async Task HandleAsync(CancellationToken ct) => await Send.OkAsync(await catalog.ListAsync(ct), ct);
}

// ---------------------------------------------------------------- operations

/// <param name="UseCases">The use cases assigned to the app.</param>
/// <param name="WithoutUseCase">Data points not written to the graph: no assigned use case is chosen for them.</param>
public sealed record StatusResponse(
    AssignedUseCasesView UseCases,
    int WithoutUseCase,
    int ProjectedNodes,
    int ProjectedEdges,
    bool GraphCaughtUp,
    long GraphPending,
    string? GraphError,
    int DataPoints,
    int Assigned,
    int Online,
    long Measurements,
    bool MqttConnected,
    string MqttHostId,
    DateTimeOffset? LastMessageAt,
    long Messages,
    long DecodeErrors,
    long RebirthRequests,
    string? MqttError,
    IReadOnlyList<string> EdgeNodes,
    int ThrottleIntervalSeconds,
    double Deadband,
    IReadOnlyDictionary<string, string> Topics);

/// <summary>
/// GET /api/status - projection, broker connection, counters. Needs the role <c>user</c> like the other endpoints:
/// it names use cases, edge nodes and error texts of the broker and the graph. <c>/health</c> stays anonymous.
/// </summary>
public sealed class StatusEndpoint(
    IProjectionRepository projection,
    IDataPointRepository points,
    IMeasurementRepository measurements,
    HostStatus host,
    IGraphProjectionProgress graph,
    IAssignedUseCases assigned,
    UseCaseCatalog useCases,
    IOptions<MqttOptions> mqtt,
    IOptions<LastValueThrottleOptions> throttle) : EndpointWithoutRequest<StatusResponse>
{
    public override void Configure() => Get("status");

    public override async Task HandleAsync(CancellationToken ct)
    {
        var (nodes, edges) = await projection.CountAsync(ct);
        var counts = await points.CountAsync(assigned.UseCaseIds, ct);
        var progress = graph.Current;
        await Send.OkAsync(new StatusResponse(
            await useCases.ListAsync(ct), counts.WithoutUseCase, nodes, edges,
            progress.CaughtUp, progress.Pending, progress.LastError,
            counts.Total, counts.Assigned, counts.Online, await measurements.CountAsync(null, ct),
            host.Connected, mqtt.Value.HostId, host.LastMessageAt, host.Messages, host.DecodeErrors, host.RebirthRequests, host.LastError,
            [.. host.Sessions.Values.Select(s => $"{s.GroupId}/{s.EdgeNodeId} {(s.Online ? "online" : "offline")} bdSeq={s.BdSeq} seq={s.LastSeq}")],
            throttle.Value.IntervalSeconds, throttle.Value.Deadband,
            progress.Topics.ToDictionary(t => t.Key,
                t => $"{(t.Value.Rebuilding ? "rebuilding" : t.Value.CaughtUp ? "caught up" : "reading")}@{t.Value.Position}, pending {t.Value.Pending}")), ct);
    }
}
