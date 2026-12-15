// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.IotMqtt.Sparkplug;
using Gaeco.IotMqtt.Sparkplug.Protobuf;

namespace Gaeco.IotMqtt.Api.Tests.Unit;

/// <summary>The Sparkplug B codec, topics and the edge node session (PBI 10015 spike, UC-12 A5).</summary>
public class SparkplugTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);

    private static SparkplugMetric M(string? name, ulong? alias, DataType type, object? value, Dictionary<string, string>? props = null) =>
        new(name, alias, type, new SparkplugValue(value), T, props ?? []);

    [Theory]
    [InlineData("spBv1.0/hq/DBIRTH/gw01/sensor-01", SparkplugMessageType.DBIRTH, "hq", "gw01", "sensor-01")]
    [InlineData("spBv1.0/hq/NDATA/gw01", SparkplugMessageType.NDATA, "hq", "gw01", null)]
    [InlineData("spBv1.0/STATE/gaeco-iotmqtt", SparkplugMessageType.STATE, "", "gaeco-iotmqtt", null)]
    public void Parses_topics(string topic, SparkplugMessageType type, string group, string node, string? device)
    {
        SparkplugTopic.TryParse(topic, out var parsed).ShouldBeTrue();
        parsed!.ShouldBe(new SparkplugTopic(type, group, node, device));
        parsed.ToString().ShouldBe(topic);
    }

    [Theory]
    [InlineData("spAv1.0/hq/DBIRTH/gw01/x")]
    [InlineData("spBv1.0/hq/DBIRTH/gw01")]
    [InlineData("spBv1.0/hq/NBIRTH/gw01/x")]
    [InlineData("spBv1.0/hq/FOO/gw01")]
    [InlineData("spBv1.0/hq")]
    public void Rejects_other_topics(string topic) => SparkplugTopic.TryParse(topic, out _).ShouldBeFalse();

    [Fact]
    public void Rejects_ids_longer_than_the_limit()
    {
        var longest = new string('d', SparkplugTopic.MaxIdLength);
        SparkplugTopic.TryParse($"spBv1.0/hq/DDATA/gw01/{longest}", out _).ShouldBeTrue();
        SparkplugTopic.TryParse($"spBv1.0/hq/DDATA/gw01/{longest}x", out _).ShouldBeFalse();
        SparkplugTopic.TryParse($"spBv1.0/{longest}x/NDATA/gw01", out _).ShouldBeFalse();
    }

    [Fact]
    public void Round_trips_every_scalar_type_and_properties()
    {
        var codec = new SparkplugBCodec();
        var payload = new SparkplugPayload(T, 7,
        [
            M("Temperature", 10, DataType.Double, 21.5, new() { ["engUnit"] = "°C", ["gaecoNodeId"] = "2e15d737-d18a-4e65-98d9-8663f44ca17d" }),
            M("Offset", 11, DataType.Int16, -12),
            M("CO2", 12, DataType.Int32, 812),
            M("Energy", 13, DataType.Int64, -5_000_000_000L),
            M("Count", 14, DataType.Uint32, 4_000_000_000L),
            M("Presence", 15, DataType.Boolean, true),
            M("Label", 16, DataType.String, "OK"),
            M("Ratio", 17, DataType.Float, 0.5f),
            M("Empty", 18, DataType.Double, null),
        ]);

        var decoded = codec.Decode(codec.Encode(payload));

        decoded.Seq.ShouldBe(7UL);
        decoded.Timestamp.ShouldBe(T);
        decoded.Metrics.Select(m => m.Value.Text).ShouldBe(["21.5", "-12", "812", "-5000000000", "4000000000", "true", "OK", "0.5", null]);
        decoded.Metrics[0].Property("engUnit").ShouldBe("°C");
        decoded.Metrics[0].Property("gaecoNodeId").ShouldBe("2e15d737-d18a-4e65-98d9-8663f44ca17d");
        decoded.Metrics[0].Alias.ShouldBe(10UL);
        decoded.Metrics[5].Value.Number.ShouldBe(1);
        decoded.Metrics[8].Value.IsNull.ShouldBeTrue();
        SparkplugBCodec.TypeName(decoded.Metrics[4].DataType).ShouldBe("UInt32");
    }

    [Fact]
    public void Garbage_is_a_decode_error() =>
        Should.Throw<SparkplugDecodeException>(() => new SparkplugBCodec().Decode(new byte[] { 0xFF, 0xFF, 0xFF, 0x01 }));

    [Fact]
    public void Host_state_is_json()
    {
        var bytes = SparkplugBCodec.HostState(true, T);
        System.Text.Encoding.UTF8.GetString(bytes).ShouldBe($"{{\"online\":true,\"timestamp\":{T.ToUnixTimeMilliseconds()}}}");
        SparkplugBCodec.ReadHostState(bytes).ShouldBe((true, T));
    }

    [Fact]
    public void Session_tracks_sequence_aliases_and_bdseq()
    {
        var session = new EdgeNodeSession("hq", "gw01");
        session.Advance(5).ShouldBeFalse(); // data before any birth: rebirth

        session.Birth(new SparkplugPayload(T, 0, [M("bdSeq", null, DataType.Uint64, 3UL)]));
        session.DeviceBirth("s1", new SparkplugPayload(T, null, [M("Temperature", 10, DataType.Double, 20.0)]));
        session.Advance(1).ShouldBeTrue();
        session.Advance(2).ShouldBeTrue();
        session.Advance(4).ShouldBeFalse(); // gap

        session.Resolve("s1", M(null, 10, DataType.Double, 1.0)).ShouldBe("Temperature");
        session.Resolve("s1", M(null, 99, DataType.Double, 1.0)).ShouldBeNull();
        session.Resolve("s2", M(null, 10, DataType.Double, 1.0)).ShouldBeNull();

        session.Death(new SparkplugPayload(T, null, [M("bdSeq", null, DataType.Uint64, 2UL)])).ShouldBeFalse(); // stale
        session.Online.ShouldBeTrue();
        session.Death(new SparkplugPayload(T, null, [M("bdSeq", null, DataType.Uint64, 3UL)])).ShouldBeTrue();
        session.Online.ShouldBeFalse();
    }

    [Fact]
    public void Sequence_wraps_at_256()
    {
        var session = new EdgeNodeSession("hq", "gw01");
        session.Birth(new SparkplugPayload(T, 255, []));
        session.Advance(0).ShouldBeTrue();
    }
}
