// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Threading.Channels;
using Gaeco.Graph.Projection;
using Gaeco.IotMqtt.Api.Options;
using Microsoft.Extensions.Options;

namespace Gaeco.IotMqtt.Api.Services;

/// <summary>
/// What the graph sync has to do, raised by events: values arrived, the graph projection caught up, a write
/// failed, the assigned use cases or their rights on data points changed. The <see cref="GraphSyncService"/> waits for it; nothing runs on a timer
/// while nothing is pending.
/// </summary>
public sealed class GraphSync
{
    [Flags]
    public enum Work
    {
        None = 0,

        /// <summary>New values are stored: the due last values go to the graph.</summary>
        Values = 1,

        /// <summary>The projection is complete: link waiting data points, unlink archived targets, confirm nodes.</summary>
        Reconcile = 2,

        /// <summary>A write failed: plan every data point again after a delay.</summary>
        Retry = 4,

        /// <summary>
        /// The assigned use cases or their rights on data points changed: plan every data point again once the
        /// projection is complete.
        /// </summary>
        UseCases = 8,
    }

    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    private int _work;
    private int _rightsChanging;

    public void ValuesArrived() => Request(Work.Values);

    public void ProjectionCaughtUp() => Request(Work.Reconcile);

    public void WriteFailed() => Request(Work.Retry);

    public void UseCasesChanged() => Request(Work.UseCases);

    /// <summary>The access projection applies a change of the rights on data points; not saved yet.</summary>
    public void RightsChanging() => Interlocked.Exchange(ref _rightsChanging, 1);

    /// <summary>The access projection saved what it read: plans every data point again if the rights changed.</summary>
    public void RightsSaved()
    {
        if (Interlocked.Exchange(ref _rightsChanging, 0) == 1)
            Request(Work.UseCases);
    }

    internal ChannelReader<bool> Wake => _wake.Reader;

    internal Work Take() => (Work)Interlocked.Exchange(ref _work, 0);

    private void Request(Work work)
    {
        int current, next;
        do
        {
            current = _work;
            next = current | (int)work;
        }
        while (Interlocked.CompareExchange(ref _work, next, current) != current);

        _wake.Writer.TryWrite(true);
    }
}

/// <summary>
/// Brings the graph to what the data points say, driven by <see cref="GraphSync"/>:
/// <list type="bullet">
/// <item>new values are collected for <see cref="LastValueThrottleOptions.FlushPeriodSeconds"/>, then the due last
/// values are written, one batch per use case; it wakes again only when the next pending value becomes due;</item>
/// <item>each time the graph projection is caught up, it reconciles (the first time after a start, and after a
/// failed write, every data point is planned again);</item>
/// <item>a failed write is retried after 30 s, growing up to 5 minutes;</item>
/// <item>when the assigned use cases or their rights on data points change, every data point is planned again, at
/// once when the projection is complete, else once it caught up, so the data points of a use case assigned again, of
/// the only one left, or of one that may now write them, reach the graph.</item>
/// </list>
/// </summary>
public sealed class GraphSyncService(
    GraphSync sync,
    IGraphProjectionProgress progress,
    IServiceScopeFactory scopes,
    IOptions<LastValueThrottleOptions> throttle,
    TimeProvider clock,
    ILogger<GraphSyncService> logger) : BackgroundService
{
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LastRetry = TimeSpan.FromMinutes(5);

    private IReadOnlyCollection<Guid> _useCases = [];

    /// <summary>Raised on the reader's thread: compares the assigned use cases and returns.</summary>
    private void OnProgressChanged(object? sender, EventArgs e)
    {
        var current = progress.Current.UseCases;
        var previous = Interlocked.Exchange(ref _useCases, current);
        if (current.Count != previous.Count || current.Except(previous).Any())
            sync.UseCasesChanged();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        progress.Changed += OnProgressChanged;
        try
        {
            await RunAsync(stoppingToken);
        }
        finally
        {
            progress.Changed -= OnProgressChanged;
        }
    }

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        var bundle = TimeSpan.FromSeconds(throttle.Value.FlushPeriodSeconds);
        var full = true; // every data point once after the start, when the projection is complete
        DateTimeOffset? dueAt = null;
        DateTimeOffset? retryAt = null;
        var retryDelay = FirstRetry;

        try
        {
            while (true)
            {
                await WaitAsync(Earliest(dueAt, retryAt), stoppingToken);
                var work = sync.Take();
                var now = clock.GetUtcNow();
                if (work.HasFlag(GraphSync.Work.Retry))
                {
                    full = true;
                    retryAt ??= now + retryDelay;
                }

                if (work.HasFlag(GraphSync.Work.UseCases))
                {
                    full = true;
                    // A use case withdrawn: the projection is complete already, no catch-up follows.
                    if (progress.Current.CaughtUp)
                        work |= GraphSync.Work.Reconcile;
                }

                var timeReached = dueAt <= now || retryAt <= now;
                if (!timeReached && (work & (GraphSync.Work.Values | GraphSync.Work.Reconcile)) == 0)
                    continue; // only a retry was armed

                if (work == GraphSync.Work.Values && !timeReached)
                {
                    // Collect what else arrives, so many values become one batch.
                    await Task.Delay(bundle, clock, stoppingToken);
                    work |= sync.Take();
                }

                var runFull = full && (work.HasFlag(GraphSync.Work.Reconcile) || retryAt <= clock.GetUtcNow());
                SyncResult result;
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    result = await scope.ServiceProvider.GetRequiredService<DataPointService>()
                        .SyncAsync(reconcile: work.HasFlag(GraphSync.Work.Reconcile) || runFull, full: runFull, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Bringing the graph up to date failed.");
                    result = new SyncResult(0, Failed: true, NextDue: null);
                }

                now = clock.GetUtcNow();
                if (result.Failed)
                {
                    full = true;
                    retryAt = now + retryDelay;
                    retryDelay = TimeSpan.FromTicks(Math.Min(LastRetry.Ticks, retryDelay.Ticks * 2));
                }
                else if (runFull)
                {
                    full = false;
                    retryAt = null;
                    retryDelay = FirstRetry;
                }

                dueAt = result.NextDue;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private async Task WaitAsync(DateTimeOffset? until, CancellationToken stoppingToken)
    {
        if (until is null)
        {
            await sync.Wake.ReadAsync(stoppingToken);
            return;
        }

        var delay = until.Value - clock.GetUtcNow();
        if (delay <= TimeSpan.Zero)
        {
            sync.Wake.TryRead(out _);
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(delay);
        try
        {
            await sync.Wake.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // The time came.
        }
    }

    private static DateTimeOffset? Earliest(DateTimeOffset? a, DateTimeOffset? b) =>
        a is null ? b : b is null ? a : a < b ? a : b;
}
