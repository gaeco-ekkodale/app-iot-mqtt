// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Buffers;
using Gaeco.IotMqtt.Sparkplug;
using Gaeco.IotMqtt.Sparkplug.Protobuf;
using MQTTnet;
using MQTTnet.Protocol;

namespace Gaeco.IotMqtt.Simulator;

/// <summary>Broker connection of the simulator.</summary>
public sealed record BrokerSettings(string Host, int Port, string? Username, string? Password, bool UseTls);

/// <summary>
/// A Sparkplug B 3.0 edge node: NDEATH as will with bdSeq, NBIRTH (seq 0, bdSeq, Node Control/Rebirth),
/// DBIRTH per device with aliases and the metric properties engUnit / gaecoNodeId, DDATA by alias, DDEATH and
/// a new DBIRTH for simulated outages, a full rebirth on NCMD Rebirth and whenever the primary host comes
/// online (Sparkplug 3.0, 7).
/// </summary>
public sealed class EdgeNode(Scenario scenario, BrokerSettings broker, TextWriter log)
{
    private readonly SparkplugBCodec _codec = new();
    private readonly SemaphoreSlim _send = new(1, 1);
    private readonly Dictionary<string, DeviceState> _devices = [];
    private IMqttClient? _client;
    private ulong _bdSeq;
    private ulong _seq;
    private volatile bool _rebirth;
    private volatile bool _hostOnline;
    private DateTimeOffset? _hostTimestamp;
    private bool _born;

    private sealed class DeviceState(Device device, IReadOnlyList<(MetricSpec Spec, ulong Alias, ValueGenerator Generator)> metrics)
    {
        public Device Device { get; } = device;
        public IReadOnlyList<(MetricSpec Spec, ulong Alias, ValueGenerator Generator)> Metrics { get; } = metrics;
        public bool Online { get; set; }
        public DateTimeOffset NextData { get; set; }
        public DateTimeOffset? NextOutage { get; set; }
        public DateTimeOffset? BackAt { get; set; }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(scenario.TimeZone);
        ulong alias = 10; // 1-9: node metrics
        foreach (var device in scenario.Devices)
        {
            var metrics = device.Metrics
                .Select(m => (m, alias++, new ValueGenerator(m, $"{scenario.GroupId}/{scenario.EdgeNodeId}/{device.Id}/{m.Name}", zone)))
                .ToList();
            _devices[device.Id] = new DeviceState(device, metrics);
        }

        var factory = new MqttClientFactory();
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var client = factory.CreateMqttClient();
                _client = client;
                await ConnectAsync(factory, client, cancellationToken);
                await LoopAsync(client, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Log($"connection error: {ex.Message} - reconnecting in 5 s");
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            }
        }
    }

    private async Task ConnectAsync(MqttClientFactory factory, IMqttClient client, CancellationToken cancellationToken)
    {
        _bdSeq = (_bdSeq + 1) % 256;
        _born = false;
        _hostOnline = string.IsNullOrWhiteSpace(scenario.PrimaryHostId);
        var death = _codec.Encode(new SparkplugPayload(DateTimeOffset.UtcNow, null, [Metric("bdSeq", DataType.Uint64, _bdSeq)]));

        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(broker.Host, broker.Port)
            .WithClientId($"sim-{scenario.GroupId}-{scenario.EdgeNodeId}")
            .WithCleanSession(true)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
            .WithWillTopic(SparkplugTopic.Node(scenario.GroupId, SparkplugMessageType.NDEATH, scenario.EdgeNodeId))
            .WithWillPayload(death)
            .WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithWillRetain(false);
        if (!string.IsNullOrWhiteSpace(broker.Username))
            options = options.WithCredentials(broker.Username, broker.Password);
        if (broker.UseTls)
            options = options.WithTlsOptions(o => o.UseTls());

        client.ApplicationMessageReceivedAsync += e =>
        {
            OnMessage(e.ApplicationMessage.Topic, e.ApplicationMessage.Payload.ToArray());
            return Task.CompletedTask;
        };
        await client.ConnectAsync(options.Build(), cancellationToken);

        var subscribe = factory.CreateSubscribeOptionsBuilder()
            .WithTopicFilter(SparkplugTopic.Node(scenario.GroupId, SparkplugMessageType.NCMD, scenario.EdgeNodeId), MqttQualityOfServiceLevel.AtLeastOnce)
            .WithTopicFilter($"{SparkplugTopic.Namespace}/{scenario.GroupId}/DCMD/{scenario.EdgeNodeId}/+", MqttQualityOfServiceLevel.AtLeastOnce);
        if (!string.IsNullOrWhiteSpace(scenario.PrimaryHostId))
            subscribe = subscribe.WithTopicFilter(SparkplugTopic.State(scenario.PrimaryHostId), MqttQualityOfServiceLevel.AtLeastOnce);
        await client.SubscribeAsync(subscribe.Build(), cancellationToken);
        Log($"connected to {broker.Host}:{broker.Port} (bdSeq {_bdSeq}), {_devices.Count} device(s)"
            + (string.IsNullOrWhiteSpace(scenario.PrimaryHostId) ? string.Empty : $", waiting for host {scenario.PrimaryHostId}"));
    }

    private void OnMessage(string topic, byte[] payload)
    {
        if (!SparkplugTopic.TryParse(topic, out var parsed) || parsed is null)
            return;

        if (parsed.Type == SparkplugMessageType.STATE)
        {
            if (SparkplugBCodec.ReadHostState(payload) is not { } state)
                return;
            if (_hostTimestamp is { } seen && state.Timestamp < seen)
                return; // stale state (Sparkplug 3.0, 7.3: compare timestamps)
            _hostTimestamp = state.Timestamp;
            var wasOnline = _hostOnline;
            _hostOnline = state.Online;
            if (state.Online && (!wasOnline || _born))
            {
                Log($"host {parsed.HostId} online");
                _rebirth = true;
            }
            else if (!state.Online)
            {
                Log($"host {parsed.HostId} offline - holding births until it is back");
            }

            return;
        }

        if (parsed.Type is SparkplugMessageType.NCMD or SparkplugMessageType.DCMD)
        {
            try
            {
                var command = _codec.Decode(payload);
                if (command.Metrics.Any(m => m.Name == SparkplugMetric.RebirthName && m.Value.Raw is true))
                {
                    Log("rebirth requested by the host");
                    _rebirth = true;
                }
            }
            catch (SparkplugDecodeException ex)
            {
                Log($"undecodable command on {topic}: {ex.Message}");
            }
        }
    }

    private async Task LoopAsync(IMqttClient client, CancellationToken cancellationToken)
    {
        while (client.IsConnected && !cancellationToken.IsCancellationRequested)
        {
            var now = DateTimeOffset.UtcNow;
            if (_hostOnline && (!_born || _rebirth))
            {
                _rebirth = false;
                await BirthAsync(now, cancellationToken);
            }

            if (_born && _hostOnline)
            {
                foreach (var state in _devices.Values)
                    await TickAsync(state, now, cancellationToken);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
        }
    }

    private async Task BirthAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        _seq = 0;
        await PublishAsync(SparkplugTopic.Node(scenario.GroupId, SparkplugMessageType.NBIRTH, scenario.EdgeNodeId),
            new SparkplugPayload(now, _seq,
            [
                Metric("bdSeq", DataType.Uint64, _bdSeq),
                Metric(SparkplugMetric.RebirthName, DataType.Boolean, false, alias: 1),
                Metric("Properties/Scenario", DataType.String, scenario.Name, alias: 2),
            ]), cancellationToken, advance: false);

        foreach (var state in _devices.Values)
        {
            await DeviceBirthAsync(state, now, cancellationToken);
            state.NextOutage ??= state.Device.Outage is { } o ? now.AddSeconds(o.FirstAfterSeconds) : null;
        }

        _born = true;
        Log($"NBIRTH + {_devices.Count} DBIRTH");
    }

    private async Task DeviceBirthAsync(DeviceState state, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var metrics = state.Metrics.Select(m =>
        {
            var properties = new Dictionary<string, string>(StringComparer.Ordinal);
            if (m.Spec.Unit is { Length: > 0 } unit)
                properties["engUnit"] = unit;
            if (state.Device.GaecoNodeId is { Length: > 0 } target)
                properties["gaecoNodeId"] = target;
            if (state.Device.Description is { Length: > 0 } description)
                properties["description"] = description;
            return new SparkplugMetric(m.Spec.Name, m.Alias, ParseType(m.Spec.Type), new SparkplugValue(m.Generator.Next(now)), now, properties);
        }).ToList();

        await PublishAsync(SparkplugTopic.Device(scenario.GroupId, SparkplugMessageType.DBIRTH, scenario.EdgeNodeId, state.Device.Id),
            new SparkplugPayload(now, null, metrics), cancellationToken);
        state.Online = true;
        state.BackAt = null;
        state.NextData = now.AddSeconds(state.Device.IntervalSeconds ?? scenario.IntervalSeconds);
    }

    private async Task TickAsync(DeviceState state, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var outage = state.Device.Outage;
        if (state.Online && outage is not null && state.NextOutage is { } start && now >= start)
        {
            await PublishAsync(SparkplugTopic.Device(scenario.GroupId, SparkplugMessageType.DDEATH, scenario.EdgeNodeId, state.Device.Id),
                new SparkplugPayload(now, null, []), cancellationToken);
            state.Online = false;
            state.BackAt = now.AddSeconds(outage.ForSeconds);
            state.NextOutage = now.AddSeconds(outage.EverySeconds);
            Log($"DDEATH {state.Device.Id} (back in {outage.ForSeconds} s)");
            return;
        }

        if (!state.Online)
        {
            if (state.BackAt is { } back && now >= back)
            {
                await DeviceBirthAsync(state, now, cancellationToken);
                Log($"DBIRTH {state.Device.Id} (back online)");
            }

            return;
        }

        if (now < state.NextData)
            return;

        var metrics = state.Metrics
            .Select(m => new SparkplugMetric(null, m.Alias, ParseType(m.Spec.Type), new SparkplugValue(m.Generator.Next(now)), now,
                new Dictionary<string, string>()))
            .ToList();
        await PublishAsync(SparkplugTopic.Device(scenario.GroupId, SparkplugMessageType.DDATA, scenario.EdgeNodeId, state.Device.Id),
            new SparkplugPayload(now, null, metrics), cancellationToken);
        state.NextData = now.AddSeconds(state.Device.IntervalSeconds ?? scenario.IntervalSeconds);
    }

    /// <summary>Stamps the sequence number (0-255, shared by the node and its devices) and sends.</summary>
    private async Task PublishAsync(string topic, SparkplugPayload payload, CancellationToken cancellationToken, bool advance = true)
    {
        await _send.WaitAsync(cancellationToken);
        try
        {
            if (advance)
                _seq = (_seq + 1) % 256;
            var bytes = _codec.Encode(payload with { Seq = _seq });
            await _client!.PublishAsync(new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(bytes)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)
                .Build(), cancellationToken);
        }
        finally
        {
            _send.Release();
        }
    }

    private static SparkplugMetric Metric(string name, DataType type, object value, ulong? alias = null) =>
        new(name, alias, type, new SparkplugValue(value), DateTimeOffset.UtcNow, new Dictionary<string, string>());

    private static DataType ParseType(string type) => type switch
    {
        "Double" => DataType.Double,
        "Float" => DataType.Float,
        "Int8" => DataType.Int8,
        "Int16" => DataType.Int16,
        "Int32" => DataType.Int32,
        "Int64" => DataType.Int64,
        "UInt32" => DataType.Uint32,
        "UInt64" => DataType.Uint64,
        "Boolean" => DataType.Boolean,
        "String" => DataType.String,
        _ => throw new InvalidOperationException($"Unsupported metric type '{type}'."),
    };

    private void Log(string message) =>
        log.WriteLine($"[{DateTime.Now:HH:mm:ss}] {scenario.Name} {scenario.GroupId}/{scenario.EdgeNodeId}: {message}");
}
