// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.IotMqtt.Domain.Graph;
using Gaeco.IotMqtt.Domain.Iot;
using Gaeco.IotMqtt.Domain.Models;
using Gaeco.Graph.Contracts;

namespace Gaeco.IotMqtt.Api.Tests.Unit;

/// <summary>Node ids (UC-12 T1), the event planner (BR-01, BR-02) and the throttle (BR-04).</summary>
public class DataPointGraphTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Sensor = Guid.Parse("2e15d737-d18a-4e65-98d9-8663f44ca17d");
    private static readonly Guid UseCase = Guid.Parse("6f0f3c9e-2a41-4d5b-9a7e-0c1d2e3f4a5b");

    private static DataPoint Point(Guid? target = null) => new()
    {
        Id = IotVocabulary.NodeId("hq", "gw01", "sensor-01", "Temperature"),
        GroupId = "hq",
        EdgeNodeId = "gw01",
        DeviceId = "sensor-01",
        MetricName = "Temperature",
        DataType = "Double",
        Unit = "°C",
        UseCaseId = UseCase.ToString(),
        TargetId = target,
        TargetClassification = target is null ? null : GraphVocabulary.Ifc + "IfcSensor",
        Online = true,
        LastValue = "21.5",
        LastNumber = 21.5,
        LastValueAt = T,
    };

    [Fact]
    public void T1_same_metric_same_node_id()
    {
        var a = IotVocabulary.NodeId("hq", "gw01", "sensor-01", "Temperature");
        a.ShouldBe(IotVocabulary.NodeId("hq", "gw01", "sensor-01", "Temperature"));
        a.ShouldNotBe(IotVocabulary.NodeId("hq", "gw01", "sensor-02", "Temperature"));
        a.ShouldNotBe(IotVocabulary.NodeId("hq", "gw01", "sensor-01", "Humidity"));
        a.ToString()[14].ShouldBe('5'); // version 5
        // Fixed value: the id must never change between releases (replay without duplicates).
        a.ShouldBe(Uuid.V5(IotVocabulary.NodeIdNamespace, "hq/gw01/sensor-01/Temperature"));
    }

    [Fact]
    public void Uuid_v5_matches_rfc_example()
    {
        // RFC 4122 / Python uuid.uuid5(NAMESPACE_DNS, "python.org")
        Uuid.V5(Guid.Parse("6ba7b810-9dad-11d1-80b4-00c04fd430c8"), "python.org")
            .ShouldBe(Guid.Parse("886313e1-3b8a-5372-9b90-0c9aee199e5d"));
    }

    [Fact]
    public void New_linked_point_sends_node_then_relation_and_nothing_else()
    {
        var point = Point(Sensor);
        var plan = DataPointGraph.Plan(point, includeLastValue: true, UseCase);

        plan.Events.Select(e => e.GetType()).ShouldBe([typeof(NodeUpserted), typeof(RelationUpserted)]);
        var node = (NodeUpserted)plan.Events[0];
        node.NodeId.ShouldBe(point.Id.ToString());
        node.UseCaseId.ShouldBe(UseCase);
        node.Classification.ShouldBe(IotVocabulary.DataPoint);
        node.Values![IotVocabulary.Status].ShouldBe("online");
        node.Values![IotVocabulary.Name].ShouldBe("sensor-01 / Temperature");
        node.Values![IotVocabulary.LastValue].ShouldBe("21.5");
        node.Values![IotVocabulary.Unit].ShouldBe("°C");
        node.Values!.Keys.ShouldAllBe(k => IotVocabulary.Properties.Contains(k));

        var relation = (RelationEvent)plan.Events[1];
        relation.Subject.ShouldBe(point.Id.ToString());
        relation.Predicate.ShouldBe(IotVocabulary.IsAbout);
        relation.Object.ShouldBe(Sensor.ToString());
    }

    [Fact]
    public void Applied_plan_makes_the_next_one_empty()
    {
        var point = Point(Sensor);
        DataPointGraph.Applied(point, DataPointGraph.Plan(point, true, UseCase), T);

        DataPointGraph.Plan(point, includeLastValue: true, UseCase).IsEmpty.ShouldBeTrue();
        DataPointGraph.Plan(point, includeLastValue: false, UseCase).IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void Only_writable_properties_are_sent_and_marked_as_sent()
    {
        var point = Point(Sensor);
        var writable = new HashSet<string> { IotVocabulary.LastValue, IotVocabulary.LastValueTimestamp };

        var plan = DataPointGraph.Plan(point, includeLastValue: true, UseCase, writable);

        ((NodeUpserted)plan.Events[0]).Values!.Keys.ShouldBe(writable, ignoreOrder: true);
        plan.SentProperties.Keys.ShouldBe(writable, ignoreOrder: true);
        DataPointGraph.Applied(point, plan, T);

        var all = DataPointGraph.Plan(point, includeLastValue: true, UseCase);
        var values = ((NodeUpserted)all.Events[0]).Values!;
        values.ShouldContainKey(IotVocabulary.Name);
        values.ShouldNotContainKey(IotVocabulary.LastValue);
    }

    [Fact]
    public void Relation_waits_until_the_node_is_written()
    {
        var plan = DataPointGraph.Plan(Point(Sensor), includeLastValue: true, UseCase, new HashSet<string>());

        plan.IsEmpty.ShouldBeTrue();
        plan.LinkedTargetId.ShouldBeNull();
    }

    [Fact]
    public void Status_change_is_one_event_with_only_the_status()
    {
        var point = Point(Sensor);
        DataPointGraph.Applied(point, DataPointGraph.Plan(point, true, UseCase), T);
        point.Online = false;
        point.LastValue = "22.0"; // not included: the throttle decides

        var plan = DataPointGraph.Plan(point, includeLastValue: false, UseCase);

        plan.Events.Count.ShouldBe(1);
        ((NodeUpserted)plan.Events[0]).Values!.ShouldBe(new Dictionary<string, string?> { [IotVocabulary.Status] = "offline" });
    }

    [Fact]
    public void Unassigned_point_has_no_edge_and_status_not_assigned()
    {
        var plan = DataPointGraph.Plan(Point(), includeLastValue: false, UseCase);
        plan.Events.Count.ShouldBe(1);
        ((NodeUpserted)plan.Events[0]).Values![IotVocabulary.Status].ShouldBe("not assigned");
        ((NodeUpserted)plan.Events[0]).Values!.ContainsKey(IotVocabulary.LastValue).ShouldBeFalse();
    }

    [Fact]
    public void New_target_deletes_the_old_edge_first()
    {
        var point = Point(Sensor);
        DataPointGraph.Applied(point, DataPointGraph.Plan(point, true, UseCase), T);
        var space = Guid.NewGuid();
        point.TargetId = space;
        point.TargetClassification = GraphVocabulary.Ifc + "IfcSpace";

        var plan = DataPointGraph.Plan(point, false, UseCase);

        plan.Events.Select(e => e.GetType()).ShouldBe([typeof(RelationDeleted), typeof(RelationUpserted)]);
        ((RelationEvent)plan.Events[0]).Object.ShouldBe(Sensor.ToString());
        ((RelationEvent)plan.Events[1]).Object.ShouldBe(space.ToString());
        plan.LinkedTargetId.ShouldBe(space);
    }

    [Fact]
    public void Removed_unit_is_sent_as_null()
    {
        var point = Point(Sensor);
        DataPointGraph.Applied(point, DataPointGraph.Plan(point, true, UseCase), T);
        point.Unit = null;

        var node = (NodeUpserted)DataPointGraph.Plan(point, false, UseCase).Events.Single();
        node.Values!.ContainsKey(IotVocabulary.Unit).ShouldBeTrue();
        node.Values[IotVocabulary.Unit].ShouldBeNull(); // the field is empty now
    }

    [Fact]
    public void Throttle_waits_for_interval_and_deadband()
    {
        var policy = new LastValuePolicy(TimeSpan.FromSeconds(60), Deadband: 0.5);
        var point = Point(Sensor);
        policy.IsDue(point, T).ShouldBeTrue(); // graph has no value yet
        DataPointGraph.Applied(point, DataPointGraph.Plan(point, true, UseCase), T);

        point.LastValue = "23.0";
        point.LastNumber = 23.0;
        policy.IsDue(point, T.AddSeconds(59)).ShouldBeFalse(); // interval
        policy.IsDue(point, T.AddSeconds(60)).ShouldBeTrue();

        point.LastValue = "21.7";
        point.LastNumber = 21.7;
        policy.IsDue(point, T.AddSeconds(120)).ShouldBeFalse(); // within deadband of 21.5

        point.LastValue = "21.5";
        policy.IsDue(point, T.AddSeconds(120)).ShouldBeFalse(); // unchanged
        policy.DueAt(point).ShouldBeNull(); // nothing to wake up for
    }

    [Fact]
    public void Throttle_names_when_a_change_becomes_due()
    {
        var policy = new LastValuePolicy(TimeSpan.FromSeconds(60), Deadband: 0);
        var point = Point(Sensor);
        policy.DueAt(point).ShouldBe(DateTimeOffset.MinValue); // graph has no value yet: at once
        DataPointGraph.Applied(point, DataPointGraph.Plan(point, true, UseCase), T);

        point.LastValue = "23.0";
        point.LastNumber = 23.0;
        policy.DueAt(point).ShouldBe(T.AddSeconds(60));
    }

    [Theory]
    [InlineData("IfcSensor", TargetKind.Sensor)]
    [InlineData("IfcSensorCO2SENSOR", TargetKind.Sensor)]
    [InlineData("IfcSensorFOREIGNOBJECTDETECTIONSENSOR", TargetKind.Sensor)]
    [InlineData("IfcSpace", TargetKind.Space)]
    [InlineData("IfcSpaceINTERNAL", TargetKind.Space)]
    [InlineData("IfcBuildingStorey", TargetKind.Storey)]
    [InlineData("IfcBuilding", TargetKind.Building)]
    [InlineData("IfcSpaceHeater", null)]
    [InlineData("IfcBuildingElementProxy", null)]
    [InlineData("IfcDoor", null)]
    public void Target_classes(string ifcClass, TargetKind? kind) =>
        new GraphVocabulary().KindOf(GraphVocabulary.Ifc + ifcClass).ShouldBe(kind);

    [Fact]
    public void Portfolio_building_is_a_target() =>
        new GraphVocabulary().KindOf("https://ibpdi.org/ontology/2.0/Building").ShouldBe(TargetKind.PortfolioBuilding);
}
