// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.IotMqtt.Simulator;

namespace Gaeco.IotMqtt.Api.Tests.Unit;

/// <summary>Scenario files and value generation of the simulator (PBI 10017, 10023).</summary>
public class SimulatorTests
{
    private static string Scenario(string name) => Path.Combine(AppContext.BaseDirectory, "Scenarios", name);

    [Fact]
    public void Scenario_A_has_the_16_hq_sensors()
    {
        var scenario = Gaeco.IotMqtt.Simulator.Scenario.Load(Scenario("ekkodale-hq.json"));
        scenario.Devices.Count.ShouldBe(16);
        scenario.Devices.Count(d => Guid.TryParse(d.GaecoNodeId, out var _)).ShouldBe(16);
        scenario.Devices.Count(d => d.Metrics.Any(m => m.Kind == ValueKind.Presence)).ShouldBe(1);
        scenario.Devices.Where(d => d.Template == "climate").ShouldAllBe(d => d.Metrics.Select(m => m.Name).SequenceEqual(new[] { "Temperature", "Humidity", "CO2" }));
        scenario.Devices.Count(d => d.Outage is not null).ShouldBe(1);
    }

    [Fact]
    public void Every_shipped_scenario_loads()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Scenarios"), "*.json"))
            Gaeco.IotMqtt.Simulator.Scenario.Load(file).Devices.ShouldNotBeEmpty();
    }

    [Fact]
    public void Daily_curve_stays_in_range_and_peaks_in_the_afternoon()
    {
        var spec = new MetricSpec { Name = "T", Min = 19, Max = 25, PeakHour = 15, Noise = 0, Decimals = 2 };
        var gen = new ValueGenerator(spec, "x", TimeZoneInfo.Utc);
        var day = new DateTimeOffset(2026, 11, 9, 0, 0, 0, TimeSpan.Zero);
        var values = Enumerable.Range(0, 24).Select(h => (double)gen.Next(day.AddHours(h))).ToList();
        values.ShouldAllBe(v => v >= 19 && v <= 25);
        values.IndexOf(values.Max()).ShouldBeInRange(13, 17);
    }

    [Fact]
    public void Counter_never_decreases()
    {
        var gen = new ValueGenerator(new MetricSpec { Name = "kWh", Kind = ValueKind.Counter, Min = 1000, RatePerHour = 10 }, "m", TimeZoneInfo.Utc);
        var t = new DateTimeOffset(2026, 11, 9, 0, 0, 0, TimeSpan.Zero);
        var last = 0.0;
        for (var i = 0; i < 100; i++)
        {
            var v = (double)gen.Next(t.AddMinutes(i * 15));
            v.ShouldBeGreaterThanOrEqualTo(last);
            last = v;
        }

        last.ShouldBeGreaterThan(1000);
    }
}
