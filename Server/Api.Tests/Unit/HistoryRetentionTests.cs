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
using Gaeco.IotMqtt.Api.Services;
using Gaeco.IotMqtt.Api.Tests.Fakes;
using Gaeco.IotMqtt.Domain.Models;
using Gaeco.IotMqtt.Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gaeco.IotMqtt.Api.Tests.Unit;

/// <summary>The history retention: values older than the retention go, once an hour; 0 keeps everything.</summary>
public class HistoryRetentionTests
{
    private readonly Harness _h = new();

    private HistoryRetentionService Service(int retentionDays)
    {
        var services = new ServiceCollection().AddSingleton<IMeasurementRepository>(_h.Measurements).BuildServiceProvider();
        return new HistoryRetentionService(services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new HistoryOptions { RetentionDays = retentionDays }), _h.Clock,
            NullLogger<HistoryRetentionService>.Instance);
    }

    private void Values(params int[] daysAgo) =>
        _h.Measurements.Items.AddRange(daysAgo.Select(d =>
            new Measurement { DataPointId = Guid.Empty, Timestamp = _h.Clock.GetUtcNow().AddDays(-d), Number = d, Text = $"{d}" }));

    [Fact]
    public async Task Deletes_values_older_than_the_retention_every_hour()
    {
        Values(40, 31, 29, 0);
        var service = Service(30);

        await service.StartAsync(default);
        await WaitUntil(() => _h.Measurements.Items.Count == 2);
        _h.Measurements.Items.Select(m => m.Text).ShouldBe(["29", "0"]);

        // Hour by hour (the next run waits one hour): about a day later the value of 29 days is older than 30 days.
        for (var hours = 0; hours < 48 && _h.Measurements.Items.Count > 1; hours++)
        {
            _h.Clock.Advance(TimeSpan.FromHours(1));
            await Task.Delay(20);
        }

        await WaitUntil(() => _h.Measurements.Items.Count == 1);
        _h.Measurements.Items.Single().Text.ShouldBe("0");
        await service.StopAsync(default);
    }

    [Fact]
    public async Task Keeps_everything_without_a_retention()
    {
        Values(4000, 1);
        var service = Service(0);

        await service.StartAsync(default);
        await (service.ExecuteTask ?? Task.CompletedTask);

        _h.Measurements.Items.Count.ShouldBe(2);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(10);
        condition().ShouldBeTrue();
    }
}
