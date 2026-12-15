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
using Gaeco.IotMqtt.Domain.Models;
using Gaeco.Access.Projection;
using Gaeco.Graph.Projection;
using Gaeco.UseCase.Projection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Gaeco.IotMqtt.Infrastructure;

public class IotMqttDbContext(DbContextOptions<IotMqttDbContext> options) : DbContext(options)
{
    /// <summary>Prefix of the tables of <c>Gaeco.Graph.Projection</c> (e.g. <c>graph_node</c>).</summary>
    public const string GraphTablePrefix = "graph_";

    /// <summary>Prefix of the tables of <c>Gaeco.UseCase.Projection</c>.</summary>
    public const string UseCaseTablePrefix = "usecase_";

    /// <summary>Prefix of the tables of <c>Gaeco.Access.Projection</c> (rights of the user groups per use case).</summary>
    public const string AccessTablePrefix = "access_";

    public DbSet<DataPoint> DataPoints => Set<DataPoint>();

    public DbSet<Measurement> Measurements => Set<Measurement>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // The use cases, the graph as the configured use cases see it and the rights of the user groups:
        // tables of the projection packages.
        modelBuilder.ApplyUseCaseProjection(tablePrefix: UseCaseTablePrefix);
        modelBuilder.ApplyGraphProjection(tablePrefix: GraphTablePrefix);
        modelBuilder.ApplyAccessProjection(tablePrefix: AccessTablePrefix);

        var point = modelBuilder.Entity<DataPoint>();
        point.ToTable("data_point");
        point.HasKey(p => p.Id);
        point.Property(p => p.Id).HasColumnName("id");
        point.Property(p => p.GroupId).HasColumnName("group_id");
        point.Property(p => p.EdgeNodeId).HasColumnName("edge_node_id");
        point.Property(p => p.DeviceId).HasColumnName("device_id");
        point.Property(p => p.MetricName).HasColumnName("metric_name");
        point.Property(p => p.Alias).HasColumnName("alias");
        point.Property(p => p.DataType).HasColumnName("data_type");
        point.Property(p => p.Unit).HasColumnName("unit");
        point.Property(p => p.UseCaseId).HasColumnName("use_case_id");
        point.Property(p => p.RequestedTargetId).HasColumnName("requested_target_id");
        point.Property(p => p.TargetId).HasColumnName("target_id");
        point.Property(p => p.TargetClassification).HasColumnName("target_classification");
        point.Property(p => p.ManuallyAssigned).HasColumnName("manually_assigned");
        point.Property(p => p.AssignedBy).HasColumnName("assigned_by");
        point.Property(p => p.Online).HasColumnName("online");
        point.Property(p => p.OfflineSince).HasColumnName("offline_since");
        point.Property(p => p.BirthAt).HasColumnName("birth_at");
        point.Property(p => p.LastValue).HasColumnName("last_value");
        point.Property(p => p.LastNumber).HasColumnName("last_number");
        point.Property(p => p.LastValueAt).HasColumnName("last_value_at");
        point.Property(p => p.SentProperties).HasColumnName("sent_properties").HasColumnType("jsonb")
            .HasConversion(DictionaryConverter, DictionaryComparer);
        point.Property(p => p.LinkedTargetId).HasColumnName("linked_target_id");
        point.Property(p => p.LastValueSentAt).HasColumnName("last_value_sent_at");
        point.Property(p => p.ConfirmedAt).HasColumnName("confirmed_at");
        point.Property(p => p.CreatedAt).HasColumnName("created_at");
        point.Property(p => p.UpdatedAt).HasColumnName("updated_at");
        point.Ignore(p => p.Status);
        point.Ignore(p => p.DisplayName);
        point.Ignore(p => p.DevicePath);
        point.HasIndex(p => new { p.GroupId, p.EdgeNodeId, p.DeviceId });
        point.HasIndex(p => p.TargetId);
        point.HasIndex(p => p.RequestedTargetId);

        var measurement = modelBuilder.Entity<Measurement>();
        measurement.ToTable("measurement");
        measurement.HasKey(m => m.Id);
        measurement.Property(m => m.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        measurement.Property(m => m.DataPointId).HasColumnName("data_point_id");
        measurement.Property(m => m.Timestamp).HasColumnName("ts");
        measurement.Property(m => m.Number).HasColumnName("number");
        measurement.Property(m => m.Text).HasColumnName("text");
        measurement.HasIndex(m => new { m.DataPointId, m.Timestamp });
    }

    private static readonly JsonSerializerOptions JsonOptions = new();

    private static readonly ValueConverter<Dictionary<string, string>, string> DictionaryConverter = new(
        v => JsonSerializer.Serialize(v, JsonOptions),
        v => new Dictionary<string, string>(
            JsonSerializer.Deserialize<Dictionary<string, string>>(v, JsonOptions) ?? new Dictionary<string, string>(),
            StringComparer.Ordinal));

    private static readonly ValueComparer<Dictionary<string, string>> DictionaryComparer = new(
        (a, b) => a != null && b != null && a.Count == b.Count && !a.Except(b).Any(),
        v => v.Aggregate(0, (h, p) => HashCode.Combine(h, p.Key.GetHashCode(), p.Value.GetHashCode())),
        v => new Dictionary<string, string>(v, StringComparer.Ordinal));
}
