// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

// Sparkplug B edge node simulator of the IoT-MQTT app (UC-12 2.7, PBI 10017/10023).
//
//   Gaeco.IotMqtt.Simulator [--check] [scenario.json ...]
//
// Scenarios: the arguments, else SIMULATOR_SCENARIOS (comma separated paths), else scenarios/ekkodale-hq.json.
// SIMULATOR_SCENARIOS set but empty switches the simulator off: it publishes nothing and idles until stopped
// (a container that exited would be restarted over and over).
// Each scenario is one edge node with its own connection. Broker: MQTT_HOST (localhost), MQTT_PORT (1883),
// MQTT_USERNAME, MQTT_PASSWORD, MQTT_TLS (true/false). --check validates the scenarios and exits.
using Gaeco.IotMqtt.Simulator;

var check = args.Contains("--check");
var paths = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
if (paths.Count == 0)
    paths = [.. (Environment.GetEnvironmentVariable("SIMULATOR_SCENARIOS") ?? Path.Combine(AppContext.BaseDirectory, "scenarios", "ekkodale-hq.json"))
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

var scenarios = new List<Scenario>();
foreach (var path in paths)
{
    if (!File.Exists(path))
    {
        Console.Error.WriteLine($"Scenario {path} not found.");
        return 2;
    }

    try
    {
        var scenario = Scenario.Load(path);
        scenarios.Add(scenario);
        Console.WriteLine($"{path}: {scenario.Name}, group {scenario.GroupId}, edge node {scenario.EdgeNodeId}, " +
                          $"{scenario.Devices.Count} device(s), {scenario.Devices.Sum(d => d.Metrics.Count)} metric(s), " +
                          $"{scenario.Devices.Count(d => d.GaecoNodeId is not null)} with gaecoNodeId");
    }
    catch (Exception ex) when (ex is InvalidOperationException or System.Text.Json.JsonException)
    {
        Console.Error.WriteLine($"{path}: {ex.Message}");
        return 2;
    }
}

if (scenarios.Select(s => (s.GroupId, s.EdgeNodeId)).Distinct().Count() != scenarios.Count)
{
    Console.Error.WriteLine("Two scenarios use the same group and edge node.");
    return 2;
}

if (check)
    return 0;

var broker = new BrokerSettings(
    Environment.GetEnvironmentVariable("MQTT_HOST") ?? "localhost",
    int.TryParse(Environment.GetEnvironmentVariable("MQTT_PORT"), out var port) ? port : 1883,
    Environment.GetEnvironmentVariable("MQTT_USERNAME"),
    Environment.GetEnvironmentVariable("MQTT_PASSWORD"),
    string.Equals(Environment.GetEnvironmentVariable("MQTT_TLS"), "true", StringComparison.OrdinalIgnoreCase));

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};
AppDomain.CurrentDomain.ProcessExit += (_, _) => cancellation.Cancel();

if (scenarios.Count == 0)
{
    Console.WriteLine("No scenario configured (SIMULATOR_SCENARIOS is empty): the simulator is off and publishes nothing.");
    try
    {
        await Task.Delay(Timeout.Infinite, cancellation.Token);
    }
    catch (OperationCanceledException)
    {
        // Stopped.
    }

    return 0;
}

var log = TextWriter.Synchronized(Console.Out);
await Task.WhenAll(scenarios.Select(s => new EdgeNode(s, broker, log).RunAsync(cancellation.Token)));
return 0;
