// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Globalization;
using System.Text.Json;
using Google.Protobuf;
using Gaeco.IotMqtt.Sparkplug.Protobuf;
using ProtoMetric = Gaeco.IotMqtt.Sparkplug.Protobuf.Payload.Types.Metric;
using ProtoPropertySet = Gaeco.IotMqtt.Sparkplug.Protobuf.Payload.Types.PropertySet;
using ProtoPropertyValue = Gaeco.IotMqtt.Sparkplug.Protobuf.Payload.Types.PropertyValue;

namespace Gaeco.IotMqtt.Sparkplug;

/// <summary>Turns the bytes of a message into a <see cref="SparkplugPayload"/> (UC-12 BR-08: exchangeable).</summary>
public interface ISparkplugDecoder
{
    /// <exception cref="SparkplugDecodeException">The payload is not a valid message of this convention.</exception>
    SparkplugPayload Decode(ReadOnlySpan<byte> payload);
}

/// <summary>A payload that could not be decoded (UC-12 E4: discarded and logged).</summary>
public sealed class SparkplugDecodeException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Sparkplug B (Eclipse Tahu <c>sparkplug_b.proto</c>, Sparkplug 3.0). Scalar types only; DataSet,
/// Template and array metrics decode with a null value (the data point keeps its type, no history).
/// </summary>
public sealed class SparkplugBCodec : ISparkplugDecoder
{
    public SparkplugPayload Decode(ReadOnlySpan<byte> payload)
    {
        Payload proto;
        try
        {
            proto = Payload.Parser.ParseFrom(payload);
        }
        catch (InvalidProtocolBufferException ex)
        {
            throw new SparkplugDecodeException($"Not a Sparkplug B payload: {ex.Message}", ex);
        }

        var metrics = proto.Metrics.Select(ToMetric).ToList();
        return new SparkplugPayload(
            proto.HasTimestamp ? FromMillis(proto.Timestamp) : null,
            proto.HasSeq ? proto.Seq : null,
            metrics);
    }

    public byte[] Encode(SparkplugPayload payload)
    {
        var proto = new Payload();
        if (payload.Timestamp is { } ts)
            proto.Timestamp = ToMillis(ts);
        if (payload.Seq is { } seq)
            proto.Seq = seq;
        foreach (var metric in payload.Metrics)
            proto.Metrics.Add(ToProto(metric));
        return proto.ToByteArray();
    }

    /// <summary>The host application STATE payload (Sparkplug 3.0, 7.3): JSON, not protobuf.</summary>
    public static byte[] HostState(bool online, DateTimeOffset timestamp) =>
        JsonSerializer.SerializeToUtf8Bytes(new { online, timestamp = ToMillis(timestamp) });

    /// <summary>Reads a host STATE payload; null when it is not one.</summary>
    public static (bool Online, DateTimeOffset Timestamp)? ReadHostState(ReadOnlySpan<byte> payload)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload.ToArray());
            var root = doc.RootElement;
            return (root.GetProperty("online").GetBoolean(), FromMillis(root.GetProperty("timestamp").GetUInt64()));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The data type as the specification spells it (<c>UInt32</c>, <c>UUID</c>), not the C# enum name.</summary>
    public static string TypeName(DataType type) =>
        type.ToString().Replace("Uint", "UInt", StringComparison.Ordinal).Replace("Uuid", "UUID", StringComparison.Ordinal);

    public static ulong ToMillis(DateTimeOffset t) => (ulong)t.ToUnixTimeMilliseconds();

    public static DateTimeOffset FromMillis(ulong ms) => DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Min(ms, (ulong)long.MaxValue));

    // ------------------------------------------------------------------ decode

    private static SparkplugMetric ToMetric(ProtoMetric m)
    {
        var type = m.HasDatatype ? (DataType)m.Datatype : DataType.Unknown;
        var value = m.HasIsNull && m.IsNull ? SparkplugValue.Null : ReadValue(m, type);
        return new SparkplugMetric(
            m.HasName ? m.Name : null,
            m.HasAlias ? m.Alias : null,
            type,
            value,
            m.HasTimestamp ? FromMillis(m.Timestamp) : null,
            ReadProperties(m.Properties));
    }

    private static SparkplugValue ReadValue(ProtoMetric m, DataType type) => m.ValueCase switch
    {
        // Signed types are carried as two's complement in the unsigned field (Sparkplug 3.0, 6.4.16).
        ProtoMetric.ValueOneofCase.IntValue => new(type switch
        {
            DataType.Int8 => (long)(sbyte)m.IntValue,
            DataType.Int16 => (long)(short)m.IntValue,
            DataType.Int32 => (long)(int)m.IntValue,
            DataType.Boolean => m.IntValue != 0,
            _ => (long)m.IntValue,
        }),
        ProtoMetric.ValueOneofCase.LongValue => new(type switch
        {
            DataType.Int64 => (long)m.LongValue,
            DataType.DateTime => FromMillis(m.LongValue),
            DataType.Uint64 => m.LongValue,
            _ => m.LongValue <= long.MaxValue ? (long)m.LongValue : m.LongValue,
        }),
        ProtoMetric.ValueOneofCase.FloatValue => new((double)m.FloatValue),
        ProtoMetric.ValueOneofCase.DoubleValue => new(m.DoubleValue),
        ProtoMetric.ValueOneofCase.BooleanValue => new(m.BooleanValue),
        ProtoMetric.ValueOneofCase.StringValue => new(m.StringValue),
        ProtoMetric.ValueOneofCase.BytesValue => new(m.BytesValue.ToByteArray()),
        _ => SparkplugValue.Null,
    };

    private static IReadOnlyDictionary<string, string> ReadProperties(ProtoPropertySet? set)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (set is null)
            return result;
        for (var i = 0; i < set.Keys.Count && i < set.Values.Count; i++)
        {
            var v = set.Values[i];
            if (v.HasIsNull && v.IsNull)
                continue;
            var text = v.ValueCase switch
            {
                ProtoPropertyValue.ValueOneofCase.IntValue => v.IntValue.ToString(CultureInfo.InvariantCulture),
                ProtoPropertyValue.ValueOneofCase.LongValue => v.LongValue.ToString(CultureInfo.InvariantCulture),
                ProtoPropertyValue.ValueOneofCase.FloatValue => v.FloatValue.ToString("R", CultureInfo.InvariantCulture),
                ProtoPropertyValue.ValueOneofCase.DoubleValue => v.DoubleValue.ToString("R", CultureInfo.InvariantCulture),
                ProtoPropertyValue.ValueOneofCase.BooleanValue => v.BooleanValue ? "true" : "false",
                ProtoPropertyValue.ValueOneofCase.StringValue => v.StringValue,
                _ => null,
            };
            if (text is not null)
                result[set.Keys[i]] = text;
        }

        return result;
    }

    // ------------------------------------------------------------------ encode

    private static ProtoMetric ToProto(SparkplugMetric metric)
    {
        var m = new ProtoMetric { Datatype = (uint)metric.DataType };
        if (metric.Name is not null)
            m.Name = metric.Name;
        if (metric.Alias is { } alias)
            m.Alias = alias;
        if (metric.Timestamp is { } ts)
            m.Timestamp = ToMillis(ts);

        if (metric.Properties.Count > 0)
        {
            var set = new ProtoPropertySet();
            foreach (var (key, value) in metric.Properties)
            {
                set.Keys.Add(key);
                set.Values.Add(new ProtoPropertyValue { Type = (uint)DataType.String, StringValue = value });
            }
            m.Properties = set;
        }

        if (metric.Value.IsNull)
        {
            m.IsNull = true;
            return m;
        }

        var raw = metric.Value.Raw!;
        switch (metric.DataType)
        {
            case DataType.Int8 or DataType.Int16 or DataType.Int32:
                m.IntValue = unchecked((uint)Convert.ToInt32(raw, CultureInfo.InvariantCulture));
                break;
            case DataType.Uint8 or DataType.Uint16 or DataType.Uint32:
                m.IntValue = Convert.ToUInt32(raw, CultureInfo.InvariantCulture);
                break;
            case DataType.Int64:
                m.LongValue = unchecked((ulong)Convert.ToInt64(raw, CultureInfo.InvariantCulture));
                break;
            case DataType.Uint64:
                m.LongValue = Convert.ToUInt64(raw, CultureInfo.InvariantCulture);
                break;
            case DataType.DateTime:
                m.LongValue = raw is DateTimeOffset t ? ToMillis(t) : Convert.ToUInt64(raw, CultureInfo.InvariantCulture);
                break;
            case DataType.Float:
                m.FloatValue = Convert.ToSingle(raw, CultureInfo.InvariantCulture);
                break;
            case DataType.Double:
                m.DoubleValue = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                break;
            case DataType.Boolean:
                m.BooleanValue = Convert.ToBoolean(raw, CultureInfo.InvariantCulture);
                break;
            case DataType.String or DataType.Text or DataType.Uuid:
                m.StringValue = Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty;
                break;
            case DataType.Bytes or DataType.File:
                m.BytesValue = ByteString.CopyFrom((byte[])raw);
                break;
            default:
                throw new NotSupportedException($"Encoding {metric.DataType} metrics is not supported.");
        }

        return m;
    }
}
