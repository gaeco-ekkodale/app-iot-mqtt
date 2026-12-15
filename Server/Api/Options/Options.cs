// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel.DataAnnotations;
using Confluent.Kafka;

namespace Gaeco.IotMqtt.Api.Options;

/// <summary>
/// The broker and the login. Topics, consumer groups and transactional ids are fixed in code: the graph
/// projections read as <c>{ClientId}.graph</c> and <c>{ClientId}.usecase</c>, the graph writer writes the
/// inbox <c>ekkodale.gaeco.graph.inbox.{ClientId}</c> as <c>{ClientId}.writer</c>.
/// </summary>
public class KafkaOptions
{
    public const string SectionName = "Kafka";

    /// <summary>Bootstrap servers (<c>KAFKA_ADDRESS</c>; locally <c>gaeco-broker:29092</c> in Docker, <c>localhost:9092</c> from the host).</summary>
    [Required]
    public string Address { get; set; } = string.Empty;

    /// <summary>The Keycloak token endpoint: <c>&lt;keycloak&gt;/realms/&lt;realm&gt;/protocol/openid-connect/token</c>.</summary>
    public string? TokenEndpoint { get; set; }

    /// <summary>The service's client (<see cref="AppClient.IdKey"/>); the broker lets it use only groups and ids starting with it.</summary>
    public string? ClientId { get; set; }

    /// <summary>The secret of <see cref="ClientId"/> (<see cref="AppClient.SecretKey"/>).</summary>
    public string? ClientSecret { get; set; }

    /// <summary>A consumer group or transactional id of the service: the client id, a dot and the purpose.</summary>
    public string IdFor(string purpose) => $"{ClientId}.{purpose}";

    /// <summary>
    /// Adds the login to the broker: an access token of the client's service account with the scope
    /// <c>kafka</c>. Without a client id nothing is added (a test broker without login).
    /// </summary>
    public void ApplyLogin(ClientConfig config)
    {
        if (string.IsNullOrEmpty(ClientId))
            return;

        config.SecurityProtocol = SecurityProtocol.SaslPlaintext;
        config.SaslMechanism = SaslMechanism.OAuthBearer;
        config.SaslOauthbearerMethod = SaslOauthbearerMethod.Oidc;
        config.SaslOauthbearerTokenEndpointUrl = TokenEndpoint;
        config.SaslOauthbearerClientId = ClientId;
        config.SaslOauthbearerClientSecret = ClientSecret;
        config.SaslOauthbearerScope = "kafka";
    }
}

/// <summary>The MQTT broker and the Sparkplug host application identity.</summary>
public class MqttOptions
{
    public const string SectionName = "Mqtt";

    /// <summary>False runs the API without broker connection (tests).</summary>
    public bool Enabled { get; set; } = true;

    [Required]
    public string Host { get; set; } = "iot-mqtt-mosquitto";

    [Range(1, 65535)]
    public int Port { get; set; } = 1883;

    public bool UseTls { get; set; }

    /// <summary>Empty: anonymous (mock broker only, UC-12 NFR security).</summary>
    public string? Username { get; set; }

    public string? Password { get; set; }

    /// <summary>The Sparkplug host id: STATE topic <c>spBv1.0/STATE/{HostId}</c>. Edge nodes wait for it (primary host).</summary>
    [Required]
    public string HostId { get; set; } = "gaeco-iotmqtt";

    /// <summary>The MQTT client id; empty = host id.</summary>
    public string? ClientId { get; set; }

    /// <summary>The subscription, by default every group (UC-12 BR-07: only spBv1.0).</summary>
    [Required]
    public string Subscription { get; set; } = "spBv1.0/#";

    /// <summary>Request a rebirth (NCMD Node Control/Rebirth) on a sequence gap or an unknown alias (UC-12 A5).</summary>
    public bool RequestRebirth { get; set; } = true;

    /// <summary>
    /// Messages with a larger payload are dropped unread and counted as decode errors (UC-12 E4), so a faulty or
    /// hostile edge node cannot fill the queue of the host with large messages.
    /// </summary>
    [Range(1024, 16 * 1024 * 1024)]
    public int MaxPayloadBytes { get; set; } = 256 * 1024;
}

/// <summary>When the last value goes to the graph (UC-12 BR-04).</summary>
public class LastValueThrottleOptions
{
    public const string SectionName = "Throttle";

    /// <summary>At most one lastValue event per data point within this many seconds (default 60).</summary>
    [Range(1, 86400)]
    public int IntervalSeconds { get; set; } = 60;

    /// <summary>Numeric changes up to this amount are not written (0 = every change).</summary>
    [Range(0, double.MaxValue)]
    public double Deadband { get; set; }

    /// <summary>
    /// How long values are collected before the due ones go to the graph together, as one batch per use case.
    /// Nothing is scheduled while no value is pending.
    /// </summary>
    [Range(1, 3600)]
    public int FlushPeriodSeconds { get; set; } = 5;
}

/// <summary>How long the value history is kept (UC-12 BR-03; the period is open in UC-12 9.4).</summary>
public class HistoryOptions
{
    public const string SectionName = "History";

    /// <summary>Values older than this many days are deleted once an hour; 0 keeps every value.</summary>
    [Range(0, 36500)]
    public int RetentionDays { get; set; }
}

/// <summary>Keycloak. Issuer and metadata URL are kept apart (local-e2e FINDINGS F1).</summary>
public class KeycloakOptions
{
    public const string SectionName = "Keycloak";

    [Required]
    public string ServerUrl { get; set; } = string.Empty;

    [Required]
    public string Realm { get; set; } = "gaeco";

    /// <summary>The expected token issuer. Empty: <see cref="RealmUrl"/>.</summary>
    public string? Authority { get; set; }

    /// <summary>Additional accepted issuers (comma separated).</summary>
    public string? AdditionalIssuers { get; set; }

    /// <summary>False only for tests and local experiments: every endpoint becomes anonymous.</summary>
    public bool RequireAuthentication { get; set; } = true;

    /// <summary>
    /// The service's client (<see cref="AppClient.IdKey"/>): a user token must name it in <c>aud</c> and carry
    /// its role <c>user</c>.
    /// </summary>
    public string ClientId { get; set; } = string.Empty;

    public string RealmUrl => $"{ServerUrl.TrimEnd('/')}/realms/{Realm}";

    public IEnumerable<string> ValidIssuers()
    {
        if (!string.IsNullOrWhiteSpace(Authority))
            yield return Authority.TrimEnd('/');
        yield return RealmUrl;
        foreach (var issuer in (AdditionalIssuers ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            yield return issuer.TrimEnd('/');
    }
}

public class PostgresOptions
{
    public const string SectionName = "Database";

    public string Host { get; set; } = "localhost";

    [Range(1, 65535)]
    public int Port { get; set; } = 5432;

    [Required]
    public string Name { get; set; } = "iotmqtt";

    [Required]
    public string User { get; set; } = string.Empty;

    [Required]
    public string Password { get; set; } = string.Empty;

    public string ConnectionString =>
        $"Host={Host};Port={Port};Database={Name};Username={User};Password={Password}";
}
