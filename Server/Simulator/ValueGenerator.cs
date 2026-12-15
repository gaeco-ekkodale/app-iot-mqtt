// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.IotMqtt.Simulator;

/// <summary>
/// Produces plausible values for one metric: a daily curve plus noise (UC-12 2.7). Every device/metric gets its
/// own phase and random stream, seeded from its name, so runs are comparable and devices differ.
/// </summary>
public sealed class ValueGenerator
{
    private readonly MetricSpec _spec;
    private readonly Random _random;
    private readonly double _phaseHours;
    private readonly TimeZoneInfo _zone;
    private double _counter;
    private DateTimeOffset? _last;

    public ValueGenerator(MetricSpec spec, string seedName, TimeZoneInfo zone)
    {
        _spec = spec;
        var seed = StableHash(seedName);
        _random = new Random(seed);
        _phaseHours = (seed % 120) / 60.0 - 1; // -1 .. +1 h
        _zone = zone;
        _counter = spec.Min;
    }

    /// <summary>The value at <paramref name="now"/>, as the CLR type of the metric's Sparkplug type.</summary>
    public object Next(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, _zone);
        var hour = local.Hour + local.Minute / 60.0 + local.Second / 3600.0;
        double value;
        switch (_spec.Kind)
        {
            case ValueKind.Presence:
            {
                var office = local.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && hour is >= 7 and < 19;
                return _random.NextDouble() < (office ? _spec.Probability : 0.02);
            }

            case ValueKind.Counter:
            {
                var elapsedHours = _last is { } last ? Math.Max(0, (now - last).TotalHours) : 0;
                var shape = 0.5 + 0.5 * Math.Max(0, Math.Sin((hour - _spec.PeakHour + 6 + _phaseHours) / 24 * 2 * Math.PI));
                _counter += _spec.RatePerHour * elapsedHours * shape * 2 * (1 + Gaussian() * 0.05);
                _last = now;
                value = _counter;
                break;
            }

            case ValueKind.Constant:
                value = _spec.Min;
                break;

            default:
            {
                var mid = (_spec.Min + _spec.Max) / 2;
                var amplitude = (_spec.Max - _spec.Min) / 2 * 0.8;
                // Peak at PeakHour: sin reaches 1 when (hour - peak + 6) = 6.
                value = mid + amplitude * Math.Sin((hour - _spec.PeakHour - _phaseHours + 6) / 24 * 2 * Math.PI)
                        + Gaussian() * _spec.Noise;
                value = Math.Clamp(value, _spec.Min, _spec.Max);
                break;
            }
        }

        value = Math.Round(value, Math.Clamp(_spec.Decimals, 0, 10));
        return _spec.Type switch
        {
            "Int32" or "Int16" or "Int8" => (object)(int)Math.Round(value),
            "Int64" or "UInt32" or "UInt64" => (long)Math.Round(value),
            "Float" => (float)value,
            "Boolean" => value >= 0.5,
            "String" => value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => value,
        };
    }

    private double Gaussian()
    {
        // Box-Muller
        var u1 = 1.0 - _random.NextDouble();
        var u2 = _random.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    private static int StableHash(string text)
    {
        unchecked
        {
            var hash = 23;
            foreach (var c in text)
                hash = hash * 31 + c;
            return Math.Abs(hash % 1_000_000);
        }
    }
}
