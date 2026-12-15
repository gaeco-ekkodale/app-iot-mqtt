// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.IotMqtt.Api.Options;
using Gaeco.IotMqtt.Domain.Repositories;
using Microsoft.Extensions.Options;

namespace Gaeco.IotMqtt.Api.Services;

/// <summary>
/// Deletes values older than <see cref="HistoryOptions.RetentionDays"/> once an hour, so the history does not grow
/// without bound. Does nothing while the retention is 0.
/// </summary>
public sealed class HistoryRetentionService(
    IServiceScopeFactory scopes,
    IOptions<HistoryOptions> options,
    TimeProvider clock,
    ILogger<HistoryRetentionService> logger) : BackgroundService
{
    private static readonly TimeSpan Period = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retention = TimeSpan.FromDays(options.Value.RetentionDays);
        if (retention == TimeSpan.Zero)
            return;

        try
        {
            while (true)
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var deleted = await scope.ServiceProvider.GetRequiredService<IMeasurementRepository>()
                        .DeleteOlderThanAsync(clock.GetUtcNow() - retention, stoppingToken);
                    if (deleted > 0)
                        logger.LogInformation("History retention: {Count} value(s) older than {Days} days deleted.", deleted, options.Value.RetentionDays);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Deleting old values failed; tried again in {Period}.", Period);
                }

                await Task.Delay(Period, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }
}
