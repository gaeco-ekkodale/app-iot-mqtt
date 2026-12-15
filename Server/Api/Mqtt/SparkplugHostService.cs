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
using System.Collections.Concurrent;
using System.Threading.Channels;
using Gaeco.IotMqtt.Api.Options;
using Gaeco.IotMqtt.Api.Services;
using Gaeco.IotMqtt.Sparkplug;
using Gaeco.IotMqtt.Sparkplug.Protobuf;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Protocol;

namespace Gaeco.IotMqtt.Api.Mqtt;

/// <summary>What the status endpoint shows about the broker connection.</summary>
public sealed class HostStatus
{
    public bool Connected { get; set; }

    public DateTimeOffset? ConnectedAt { get; set; }

    public DateTimeOffset? LastMessageAt { get; set; }

    public string? LastError { get; set; }

    public long Messages;

    public long DecodeErrors;

    public long RebirthRequests;

    public ConcurrentDictionary<string, EdgeNodeSession> Sessions { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// The Sparkplug B host application (UC-12 5.1, PBI 10019/10020): subscribes to <c>spBv1.0/#</c>, keeps its
/// STATE retained (online, with an offline will), decodes BIRTH/DATA/DEATH and hands them to
/// <see cref="DataPointService"/> one at a time. Reconnects with backoff (E3), asks for a rebirth on a
/// sequence gap or an unknown alias (A5), drops payloads that do not decode (E4). The receiving path is the
/// same for the simulator and a real edge node (BR-06).
/// </summary>
public sealed class SparkplugHostService(
    IServiceProvider services,
    IOptions<MqttOptions> options,
    ISparkplugDecoder decoder,
    HostStatus status,
    TimeProvider clock,
    ILogger<SparkplugHostService> logger) : BackgroundService
{
    private static readonly TimeSpan RebirthBackoff = TimeSpan.FromSeconds(30);

    private readonly MqttOptions _options = options.Value;
    private readonly Channel<(string Topic, byte[] Payload)> _inbox =
        Channel.CreateBounded<(string, byte[])>(new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.Wait });
    private readonly ConcurrentDictionary<string, DateTimeOffset> _rebirthRequested = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _connectionLost = new(0);
    private IMqttClient? _client;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var worker = Task.Run(() => ProcessAsync(stoppingToken), stoppingToken);
        var factory = new MqttClientFactory();
        using var client = factory.CreateMqttClient();
        _client = client;
        client.ApplicationMessageReceivedAsync += async e =>
        {
            var message = e.ApplicationMessage;
            if (message.Payload.Length > _options.MaxPayloadBytes)
            {
                Interlocked.Increment(ref status.DecodeErrors);
                logger.LogWarning("Dropped {Topic}: payload of {Bytes} bytes, more than {Max}.", message.Topic,
                    message.Payload.Length, _options.MaxPayloadBytes);
                return;
            }

            await _inbox.Writer.WriteAsync((message.Topic, message.Payload.ToArray()), stoppingToken);
        };
        client.DisconnectedAsync += e =>
        {
            if (status.Connected)
                logger.LogWarning("MQTT broker connection lost: {Reason}", e.Reason);
            status.Connected = false;
            _connectionLost.Release();
            return Task.CompletedTask;
        };

        var delay = TimeSpan.FromSeconds(2);
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!client.IsConnected)
            {
                try
                {
                    await ConnectAsync(factory, client, stoppingToken);
                    delay = TimeSpan.FromSeconds(2);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    status.LastError = ex.Message;
                    logger.LogWarning("MQTT broker {Host}:{Port} not reachable ({Error}), retrying in {Delay}s.",
                        _options.Host, _options.Port, ex.Message, delay.TotalSeconds);
                    await Task.Delay(delay, stoppingToken);
                    delay = TimeSpan.FromSeconds(Math.Min(60, delay.TotalSeconds * 2));
                    continue;
                }
            }

            // Connected: nothing to do until the client reports the connection lost.
            try
            {
                await _connectionLost.WaitAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        if (client.IsConnected)
        {
            // Orderly shutdown: state offline first (the will only fires on an unexpected loss).
            await client.PublishAsync(StateMessage(online: false, status.ConnectedAt ?? clock.GetUtcNow()), CancellationToken.None);
            await client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), CancellationToken.None);
        }

        _inbox.Writer.TryComplete();
        await worker;
    }

    private async Task ConnectAsync(MqttClientFactory factory, IMqttClient client, CancellationToken cancellationToken)
    {
        // Sparkplug 3.0, 7.3: the will and the birth of the host STATE carry the same timestamp.
        var connectedAt = clock.GetUtcNow();
        var builder = new MqttClientOptionsBuilder()
            .WithTcpServer(_options.Host, _options.Port)
            .WithClientId(string.IsNullOrWhiteSpace(_options.ClientId) ? _options.HostId : _options.ClientId)
            .WithCleanSession(true)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
            .WithWillTopic(SparkplugTopic.State(_options.HostId))
            .WithWillPayload(SparkplugBCodec.HostState(false, connectedAt))
            .WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithWillRetain(true);
        if (!string.IsNullOrWhiteSpace(_options.Username))
            builder = builder.WithCredentials(_options.Username, _options.Password);
        if (_options.UseTls)
            builder = builder.WithTlsOptions(o => o.UseTls());

        await client.ConnectAsync(builder.Build(), cancellationToken);
        await client.SubscribeAsync(factory.CreateSubscribeOptionsBuilder()
            .WithTopicFilter(_options.Subscription, MqttQualityOfServiceLevel.AtLeastOnce)
            .Build(), cancellationToken);
        await client.PublishAsync(StateMessage(online: true, connectedAt), cancellationToken);

        status.Connected = true;
        status.ConnectedAt = connectedAt;
        status.LastError = null;
        logger.LogInformation("Sparkplug host {HostId} online at {Host}:{Port}, subscribed to {Subscription}.",
            _options.HostId, _options.Host, _options.Port, _options.Subscription);
    }

    private MqttApplicationMessage StateMessage(bool online, DateTimeOffset at) =>
        new MqttApplicationMessageBuilder()
            .WithTopic(SparkplugTopic.State(_options.HostId))
            .WithPayload(SparkplugBCodec.HostState(online, at))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithRetainFlag(true)
            .Build();

    private async Task ProcessAsync(CancellationToken stoppingToken)
    {
        await foreach (var (topic, payload) in _inbox.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await HandleAsync(topic, payload, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Handling {Topic} failed.", topic);
            }
        }
    }

    /// <summary>One Sparkplug message. Internal for the integration tests.</summary>
    internal async Task HandleAsync(string topic, byte[] bytes, CancellationToken cancellationToken)
    {
        if (!SparkplugTopic.TryParse(topic, out var parsed) || parsed is null)
            return;
        if (parsed.Type is SparkplugMessageType.STATE or SparkplugMessageType.NCMD or SparkplugMessageType.DCMD)
            return;

        Interlocked.Increment(ref status.Messages);
        status.LastMessageAt = clock.GetUtcNow();

        SparkplugPayload payload;
        try
        {
            payload = decoder.Decode(bytes);
        }
        catch (SparkplugDecodeException ex)
        {
            Interlocked.Increment(ref status.DecodeErrors);
            logger.LogWarning("Dropped {Topic}: {Error}", topic, ex.Message);
            return;
        }

        var key = $"{parsed.GroupId}/{parsed.EdgeNodeId}";
        var session = status.Sessions.GetOrAdd(key, _ => new EdgeNodeSession(parsed.GroupId, parsed.EdgeNodeId));
        using var scope = services.CreateScope();
        var dataPoints = scope.ServiceProvider.GetRequiredService<DataPointService>();

        switch (parsed.Type)
        {
            case SparkplugMessageType.NBIRTH:
                session.Birth(payload);
                _rebirthRequested.TryRemove(key, out _);
                await dataPoints.BirthAsync(parsed.GroupId, parsed.EdgeNodeId, null, payload, cancellationToken);
                break;

            case SparkplugMessageType.DBIRTH:
                if (!session.Advance(payload.Seq))
                    await RequestRebirthAsync(session, "sequence gap before DBIRTH", cancellationToken);
                session.DeviceBirth(parsed.DeviceId!, payload);
                await dataPoints.BirthAsync(parsed.GroupId, parsed.EdgeNodeId, parsed.DeviceId, payload, cancellationToken);
                break;

            case SparkplugMessageType.NDATA:
            case SparkplugMessageType.DDATA:
            {
                var inSequence = session.Advance(payload.Seq);
                var result = await dataPoints.DataAsync(parsed.GroupId, parsed.EdgeNodeId, parsed.DeviceId, payload,
                    m => session.Resolve(parsed.DeviceId, m), cancellationToken);
                if (!inSequence)
                    await RequestRebirthAsync(session, "sequence gap", cancellationToken);
                else if (result.NeedsRebirth)
                    await RequestRebirthAsync(session, "unknown metric or alias", cancellationToken);
                break;
            }

            case SparkplugMessageType.DDEATH:
                if (!session.Advance(payload.Seq))
                    await RequestRebirthAsync(session, "sequence gap before DDEATH", cancellationToken);
                await dataPoints.DeathAsync(parsed.GroupId, parsed.EdgeNodeId, parsed.DeviceId, cancellationToken);
                break;

            case SparkplugMessageType.NDEATH:
                if (!session.Death(payload))
                {
                    logger.LogInformation("Stale NDEATH of {Node} (bdSeq {BdSeq}, current {Current}) ignored.", key, payload.BdSeq, session.BdSeq);
                    break;
                }

                await dataPoints.DeathAsync(parsed.GroupId, parsed.EdgeNodeId, null, cancellationToken);
                break;
        }
    }

    /// <summary>NCMD <c>Node Control/Rebirth = true</c>, at most every 30 s per edge node (UC-12 A5).</summary>
    private async Task RequestRebirthAsync(EdgeNodeSession session, string reason, CancellationToken cancellationToken)
    {
        var key = $"{session.GroupId}/{session.EdgeNodeId}";
        var now = clock.GetUtcNow();
        if (!_options.RequestRebirth || _client is not { IsConnected: true } client
            || (_rebirthRequested.TryGetValue(key, out var last) && now - last < RebirthBackoff))
            return;

        _rebirthRequested[key] = now;
        Interlocked.Increment(ref status.RebirthRequests);
        var command = new SparkplugBCodec().Encode(new SparkplugPayload(now, null,
        [
            new SparkplugMetric(SparkplugMetric.RebirthName, null, DataType.Boolean, new SparkplugValue(true), now,
                new Dictionary<string, string>()),
        ]));
        await client.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(SparkplugTopic.Node(session.GroupId, SparkplugMessageType.NCMD, session.EdgeNodeId))
            .WithPayload(command)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)
            .Build(), cancellationToken);
        logger.LogInformation("Requested a rebirth of {Node}: {Reason}.", key, reason);
    }
}
