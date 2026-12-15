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
using System.Text.Json.Serialization;

namespace Gaeco.IotMqtt.Simulator;

/// <summary>
/// One simulated edge node (gateway) with its devices, read from a scenario file (scenarios/*.json). A new
/// scenario is a new file, no code change (UC-12 NFR maintainability).
/// </summary>
public sealed class Scenario
{
    /// <summary>Shown in the log.</summary>
    public string Name { get; set; } = "scenario";

    /// <summary>Sparkplug group_id (UC-12 2.6: property/building, e.g. <c>hq</c>).</summary>
    public string GroupId { get; set; } = "hq";

    /// <summary>Sparkplug edge_node_id (the gateway, e.g. <c>gw01</c>).</summary>
    public string EdgeNodeId { get; set; } = "gw01";

    /// <summary>
    /// The host application whose STATE the edge node follows (Sparkplug 3.0 primary host): no birth before
    /// it is online, a new birth whenever it comes online again. Empty: birth right after connecting.
    /// </summary>
    public string? PrimaryHostId { get; set; } = "gaeco-iotmqtt";

    /// <summary>Default seconds between two DDATA of a device.</summary>
    public double IntervalSeconds { get; set; } = 10;

    /// <summary>Time zone of the daily curves.</summary>
    public string TimeZone { get; set; } = "Europe/Berlin";

    /// <summary>Metric sets by name, referenced by <see cref="Device.Template"/>.</summary>
    public Dictionary<string, List<MetricSpec>> Templates { get; set; } = [];

    public List<Device> Devices { get; set; } = [];

    public static Scenario Load(string path)
    {
        var scenario = JsonSerializer.Deserialize<Scenario>(File.ReadAllText(path), JsonOptions)
                       ?? throw new InvalidOperationException($"{path} is empty.");
        foreach (var device in scenario.Devices)
        {
            if (device.Metrics.Count == 0 && device.Template is { } template)
            {
                if (!scenario.Templates.TryGetValue(template, out var metrics))
                    throw new InvalidOperationException($"{path}: device {device.Id} uses unknown template '{template}'.");
                device.Metrics = metrics;
            }

            if (device.Metrics.Count == 0)
                throw new InvalidOperationException($"{path}: device {device.Id} has no metrics.");
        }

        if (scenario.Devices.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count() != scenario.Devices.Count)
            throw new InvalidOperationException($"{path}: device ids must be unique.");
        return scenario;
    }

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };
}

/// <summary>A Sparkplug device (= one sensor).</summary>
public sealed class Device
{
    /// <summary>Sparkplug device_id.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Human readable, sent as metric property <c>description</c>.</summary>
    public string? Description { get; set; }

    /// <summary>
    /// The graph node the data points are about (metric property <c>gaecoNodeId</c>, UC-12 2.6). Mock only;
    /// a real gateway does not know it and its data points are assigned in the app (A1).
    /// </summary>
    public string? GaecoNodeId { get; set; }

    public string? Template { get; set; }

    public List<MetricSpec> Metrics { get; set; } = [];

    /// <summary>Seconds between DDATA; null = scenario default.</summary>
    public double? IntervalSeconds { get; set; }

    /// <summary>Simulated outages: DDEATH, then a new DBIRTH (UC-12 A3).</summary>
    public Outage? Outage { get; set; }
}

/// <summary>Repeating outage: every <see cref="EverySeconds"/> the device is offline for <see cref="ForSeconds"/>.</summary>
public sealed class Outage
{
    public double EverySeconds { get; set; } = 900;

    public double ForSeconds { get; set; } = 60;

    /// <summary>Delay of the first outage after start.</summary>
    public double FirstAfterSeconds { get; set; } = 300;
}

public enum ValueKind
{
    /// <summary>Daily curve (peak at <see cref="MetricSpec.PeakHour"/>) plus noise, within min/max.</summary>
    Daily,

    /// <summary>Meter reading: grows by <see cref="MetricSpec.RatePerHour"/> (daily shape, noise), never decreases.</summary>
    Counter,

    /// <summary>Boolean presence: true with <see cref="MetricSpec.Probability"/> during office hours, rarely otherwise.</summary>
    Presence,

    /// <summary>Constant <see cref="MetricSpec.Min"/>.</summary>
    Constant,
}

/// <summary>One metric of a device.</summary>
public sealed class MetricSpec
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Sparkplug data type: Double, Float, Int32, Int64, Boolean, String.</summary>
    public string Type { get; set; } = "Double";

    /// <summary>Metric property <c>engUnit</c>.</summary>
    public string? Unit { get; set; }

    public ValueKind Kind { get; set; } = ValueKind.Daily;

    public double Min { get; set; }

    public double Max { get; set; } = 100;

    /// <summary>Hour of the day with the highest value (daily curve).</summary>
    public double PeakHour { get; set; } = 15;

    /// <summary>Standard deviation of the noise, in the metric's unit.</summary>
    public double Noise { get; set; } = 0.2;

    /// <summary>Counter growth per hour (average).</summary>
    public double RatePerHour { get; set; } = 1;

    /// <summary>Presence probability during office hours (7-19 h, Mon-Fri).</summary>
    public double Probability { get; set; } = 0.6;

    /// <summary>Decimal places of the sent value.</summary>
    public int Decimals { get; set; } = 1;
}
