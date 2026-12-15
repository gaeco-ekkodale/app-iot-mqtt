// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text;
using System.Text.RegularExpressions;
using Confluent.Kafka;
using Gaeco.Graph.Contracts;
using Gaeco.IotMqtt.Api.Options;
using Microsoft.Extensions.Options;

namespace Gaeco.IotMqtt.Api.Messaging;

public interface IGraphWriter
{
    /// <summary>
    /// Writes the events into the app's inbox as one change batch (<c>Mode: Changes</c>) in one Kafka transaction
    /// and returns its batch id; null when there is nothing to write. Throws when the batch is not committed.
    /// </summary>
    /// <param name="actor">The Keycloak <c>sub</c> of the user whose action this is; null for the app itself.</param>
    Task<string?> SendChangesAsync(Guid useCaseId, IReadOnlyCollection<InboxEvent> events, string? actor = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The app's writer into <c>ekkodale.gaeco.graph.inbox.{clientId}</c>: a transactional producer with the fixed id
/// <c>{clientId}.writer</c>, one transaction per batch and one batch at a time. The producer is created on the
/// first batch, so the service starts without a broker; a fatal error replaces it on the next batch.
/// </summary>
public sealed partial class GraphWriter : IGraphWriter, IDisposable
{
    private static readonly TimeSpan InitTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CommitTimeout = TimeSpan.FromSeconds(60);

    private readonly KafkaOptions _options;
    private readonly ILogger<GraphWriter> _logger;
    private readonly string _clientId;
    private readonly string _inbox;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IProducer<string, byte[]>? _producer;
    private string? _lastProblem;

    public GraphWriter(IOptions<KafkaOptions> options, ILogger<GraphWriter> logger)
    {
        _options = options.Value;
        _logger = logger;
        _clientId = _options.ClientId ?? "app-iot-mqtt";
        _inbox = GraphTopics.Inbox(_clientId);
    }

    public async Task<string?> SendChangesAsync(Guid useCaseId, IReadOnlyCollection<InboxEvent> events, string? actor = null,
        CancellationToken cancellationToken = default)
    {
        if (events.Count == 0)
            return null;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            // The client's calls block (InitTransactions, CommitTransaction): off the caller's thread.
            return await Task.Run(() => Send(useCaseId, events, actor), cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private string Send(Guid useCaseId, IReadOnlyCollection<InboxEvent> events, string? actor)
    {
        var producer = _producer ??= Create();
        var batchId = Guid.NewGuid().ToString();
        producer.BeginTransaction();
        try
        {
            // Nodes before the relations that use them, withdrawn relations before withdrawn nodes.
            foreach (var body in events.OrderBy(Rank))
                Produce(producer, body with { UseCaseId = useCaseId, BatchId = batchId, Actor = actor ?? body.Actor });
            Produce(producer, new BatchCompleted { UseCaseId = useCaseId, BatchId = batchId, Actor = actor, Mode = BatchMode.Changes });
        }
        catch (Exception ex) when (ex is not KafkaException { Error.IsFatal: true })
        {
            producer.AbortTransaction(CommitTimeout);
            throw;
        }
        catch
        {
            Replace();
            throw;
        }

        Commit(producer);
        _logger.LogDebug("Batch {BatchId}: {Count} event(s) into {Inbox} for use case {UseCase}.", batchId, events.Count, _inbox, useCaseId);
        return batchId;
    }

    private void Commit(IProducer<string, byte[]> producer)
    {
        while (true)
        {
            try
            {
                producer.CommitTransaction(CommitTimeout);
                return;
            }
            catch (KafkaRetriableException)
            {
                // The commit may be under way: ask again.
            }
            catch (KafkaTxnRequiresAbortException)
            {
                producer.AbortTransaction(CommitTimeout); // nothing is visible; the caller sends again with a new batch id
                throw;
            }
            catch (KafkaException)
            {
                // Fatal (e.g. fenced): the outcome is unknown; the next batch gets a new producer.
                Replace();
                throw;
            }
        }
    }

    private void Produce(IProducer<string, byte[]> producer, InboxEvent body)
    {
        var headers = new Headers();
        foreach (var (name, value) in GraphHeaders.Create(GraphEventTypes.Of(body), _clientId))
            headers.Add(name, Encoding.UTF8.GetBytes(value));
        producer.Produce(_inbox, new Message<string, byte[]>
        {
            Key = GraphKeys.ForInbox(_clientId, body),
            Value = GraphJson.SerializeToUtf8Bytes(body),
            Headers = headers,
        });
    }

    private static int Rank(InboxEvent body) => body switch
    {
        NodeUpserted => 0,
        RelationDeleted => 1,
        RelationUpserted => 2,
        NodeDeleted => 3,
        _ => 4,
    };

    private IProducer<string, byte[]> Create()
    {
        var config = new ProducerConfig
        {
            BootstrapServers = _options.Address,
            ClientId = _options.IdFor("writer"),
            TransactionalId = _options.IdFor("writer"),
            TransactionTimeoutMs = 900_000,
            AllowAutoCreateTopics = false,
            CompressionType = CompressionType.Zstd,
            Acks = Acks.All,
            EnableIdempotence = true,
        };
        _options.ApplyLogin(config);
        var producer = new ProducerBuilder<string, byte[]>(config)
            .SetErrorHandler((_, error) => Log(error.IsFatal ? LogLevel.Error : LogLevel.Warning, error.Reason))
            .SetLogHandler((_, message) => Log(message.Level <= SyslogLevel.Error ? LogLevel.Warning : LogLevel.Debug, message.Message))
            .Build();
        try
        {
            // Aborts what a crashed instance left open and fences it.
            producer.InitTransactions(InitTimeout);
        }
        catch
        {
            producer.Dispose();
            throw;
        }

        _lastProblem = null;
        _logger.LogInformation("Graph writer ready: {Inbox} as {TransactionalId}.", _inbox, config.TransactionalId);
        return producer;
    }

    private void Replace()
    {
        _producer?.Dispose();
        _producer = null;
    }

    /// <summary>Logs a problem of the client once until its text (without digits) changes.</summary>
    private void Log(LogLevel level, string message)
    {
        var withoutDigits = Digits().Replace(message, "#");
        if (level < LogLevel.Warning || withoutDigits == _lastProblem)
        {
            _logger.Log(LogLevel.Debug, "Kafka writer: {Message}", message);
            return;
        }

        _lastProblem = withoutDigits;
        _logger.Log(level, "Kafka writer: {Message}", message);
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    public void Dispose()
    {
        _producer?.Dispose();
        _gate.Dispose();
    }
}
