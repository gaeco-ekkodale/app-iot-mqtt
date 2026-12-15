// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.IotMqtt.Api.Services;
using Gaeco.IotMqtt.Api.Tests.Fakes;
using Gaeco.IotMqtt.Domain.Graph;
using Gaeco.IotMqtt.Domain.Iot;
using Gaeco.Graph.Contracts;
using Gaeco.IotMqtt.Sparkplug;
using Gaeco.IotMqtt.Sparkplug.Protobuf;

namespace Gaeco.IotMqtt.Api.Tests.Unit;

/// <summary>The host application logic against in-memory repositories: UC-12 tests T2-T8 and A1-A3, E1, E5.</summary>
public class DataPointServiceTests
{
    private const string Ifc = GraphVocabulary.Ifc;
    private static readonly Guid Sensor = Guid.Parse("2e15d737-d18a-4e65-98d9-8663f44ca17d");
    private static readonly Guid Sensor2 = Guid.Parse("3a466ac8-adab-4f10-856b-3676b99178b2");
    private static readonly Guid Space = Guid.Parse("50120220-c8a2-4ff9-8435-be3aeb47199e");
    private static readonly Guid Building = Guid.Parse("938655b6-eb63-4487-a128-bc3be1bfae13");
    private static readonly Guid Door = Guid.Parse("11111111-1111-4111-8111-111111111111");

    private readonly Harness _h = new();

    public DataPointServiceTests()
    {
        _h.Projection.Add(Building, Ifc + "IfcBuilding", Harness.UseCase, "ekkodale Headquarter");
        _h.Projection.Add(Space, Ifc + "IfcSpace", Harness.UseCase, "6");
        _h.Projection.Add(Sensor, Ifc + "IfcSensor", Harness.UseCase);
        _h.Projection.Add(Sensor2, Ifc + "IfcSensorCO2SENSOR", Harness.UseCase);
        _h.Projection.Add(Door, Ifc + "IfcDoor", Harness.UseCase);
        _h.Projection.Link(Building, _h.Vocabulary.AggregatesRelation, Space);
        _h.Projection.Link(Space, _h.Vocabulary.ContainsElementRelation, Sensor);
        _h.Projection.Link(Space, _h.Vocabulary.ContainsElementRelation, Sensor2);
    }

    private DateTimeOffset Now => _h.Clock.GetUtcNow();

    private SparkplugPayload Birth(Guid? target, params (string Name, double Value)[] metrics) =>
        new(Now, 1,
        [
            .. metrics.Select((m, i) => new SparkplugMetric(m.Name, (ulong)(10 + i), DataType.Double, new SparkplugValue(m.Value), Now,
                target is null ? new Dictionary<string, string> { ["engUnit"] = "°C" }
                    : new Dictionary<string, string> { ["engUnit"] = "°C", ["gaecoNodeId"] = target.Value.ToString() })),
        ]);

    private SparkplugPayload Data(double value, ulong alias = 10) =>
        new(Now, 2, [new SparkplugMetric(null, alias, DataType.Double, new SparkplugValue(value), Now, new Dictionary<string, string>())]);

    private static Func<SparkplugMetric, string?> Names(params string[] names) =>
        m => m.Name ?? (m.Alias is { } a && (int)a - 10 < names.Length ? names[(int)a - 10] : null);

    private int LastValueEvents => _h.Producer.NodeUpserts.Count(n => n.Values!.ContainsKey(IotVocabulary.LastValue));

    [Fact]
    public async Task T2_birth_creates_one_linked_node_per_metric()
    {
        await _h.Service().BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21), ("Humidity", 45), ("CO2", 600)), default);

        _h.Points.Items.Count.ShouldBe(3);
        _h.Producer.NodeUpserts.Count().ShouldBe(3);
        _h.Producer.NodeUpserts.ShouldAllBe(n => n.Classification == IotVocabulary.DataPoint);
        var relations = _h.Producer.Relations<RelationUpserted>().ToList();
        relations.Count.ShouldBe(3);
        relations.ShouldAllBe(r => r.Object == Sensor.ToString() && r.Predicate == IotVocabulary.IsAbout);
        _h.Producer.Sent.ShouldAllBe(s => s.UseCase == Harness.UseCase);
        _h.Points.Items.Values.ShouldAllBe(p => p.Status == DataPointStatus.Online && p.Unit == "°C");
    }

    [Fact]
    public async Task T8_repeated_birth_creates_no_duplicates_and_sends_nothing()
    {
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        var sent = _h.Producer.Sent.Count;

        _h.Clock.Advance(TimeSpan.FromSeconds(5));
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);

        _h.Points.Items.Count.ShouldBe(1);
        _h.Producer.Sent.Count.ShouldBe(sent);
    }

    [Fact]
    public async Task T3_values_all_stored_last_value_throttled()
    {
        var service = _h.Service(intervalSeconds: 60);
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        var afterBirth = LastValueEvents;
        afterBirth.ShouldBe(1); // the birth value

        for (var i = 1; i <= 60; i++)
        {
            _h.Clock.Advance(TimeSpan.FromSeconds(1) - TimeSpan.FromMilliseconds(10));
            await service.DataAsync("hq", "gw01", "sensor-01", Data(21 + i * 0.1), Names("Temperature"), default);
            await service.SyncAsync(reconcile: false, full: false, default);
        }

        _h.Measurements.Items.Count.ShouldBe(61); // birth + 60 DDATA
        _h.Sync.Take().ShouldBe(GraphSync.Work.Values); // the stored values woke the graph sync
        (LastValueEvents - afterBirth).ShouldBeLessThanOrEqualTo(1);

        _h.Clock.Advance(TimeSpan.FromSeconds(1));
        var result = await service.SyncAsync(reconcile: false, full: false, default);
        (LastValueEvents - afterBirth).ShouldBe(1); // interval over: the newest value goes out once
        result.NextDue.ShouldBeNull(); // the graph has the newest value: nothing to wake up for
        _h.Producer.NodeUpserts.Last().Values![IotVocabulary.LastValue].ShouldBe("27");
    }

    [Fact]
    public async Task A_full_window_of_values_not_due_yet_waits_for_the_first_due_one()
    {
        var service = _h.Service(intervalSeconds: 60);
        var names = Enumerable.Range(0, 1000).Select(i => $"M{i}").ToArray();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, [.. names.Select(n => (n, 21.0))]), default);

        _h.Clock.Advance(TimeSpan.FromSeconds(1));
        var data = new SparkplugPayload(Now, 2,
            [.. names.Select(n => new SparkplugMetric(n, null, DataType.Double, new SparkplugValue(22), Now, new Dictionary<string, string>()))]);
        await service.DataAsync("hq", "gw01", "sensor-01", data, Names(), default);
        var result = await service.SyncAsync(reconcile: false, full: false, default);

        result.NextDue.ShouldBe(Now + TimeSpan.FromSeconds(59)); // not now: nothing was due, no loop
    }

    [Fact]
    public async Task Deadband_suppresses_small_changes()
    {
        var service = _h.Service(intervalSeconds: 1, deadband: 1.0);
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        var before = LastValueEvents;

        _h.Clock.Advance(TimeSpan.FromSeconds(5));
        await service.DataAsync("hq", "gw01", "sensor-01", Data(21.5), Names("Temperature"), default);
        await service.SyncAsync(reconcile: false, full: false, default);
        LastValueEvents.ShouldBe(before);

        _h.Clock.Advance(TimeSpan.FromSeconds(5));
        await service.DataAsync("hq", "gw01", "sensor-01", Data(22.5), Names("Temperature"), default);
        await service.SyncAsync(reconcile: false, full: false, default);
        LastValueEvents.ShouldBe(before + 1);
    }

    [Fact]
    public async Task T4_death_sets_offline_with_one_event_per_point_birth_sets_online()
    {
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21), ("Humidity", 45)), default);
        var before = _h.Producer.Sent.Count;

        await service.DeathAsync("hq", "gw01", "sensor-01", default);

        var events = _h.Producer.Sent.Skip(before).Select(s => (NodeUpserted)s.Event).ToList();
        events.Count.ShouldBe(2);
        events.ShouldAllBe(e => e.Values!.Count == 1 && e.Values[IotVocabulary.Status] == DataPointStatus.Offline);
        _h.Producer.Batches.Count.ShouldBe(2); // the birth and the death, each one batch
        _h.Points.Items.Values.ShouldAllBe(p => !p.Online && p.OfflineSince != null);

        _h.Clock.Advance(TimeSpan.FromSeconds(10));
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21), ("Humidity", 45)), default);
        _h.Points.Items.Values.ShouldAllBe(p => p.Status == DataPointStatus.Online);
        _h.Producer.NodeUpserts.Last().Values![IotVocabulary.Status].ShouldBe(DataPointStatus.Online);
    }

    [Fact]
    public async Task Node_death_takes_every_device_offline()
    {
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        await service.BirthAsync("hq", "gw01", "sensor-02", Birth(Sensor2, ("CO2", 600)), default);

        (await service.DeathAsync("hq", "gw01", null, default)).ShouldBe(2);
        _h.Points.Items.Values.ShouldAllBe(p => p.Status == DataPointStatus.Offline);
    }

    [Fact]
    public async Task T5_unknown_target_no_edge_not_assigned_linked_when_it_appears()
    {
        var unknown = Guid.Parse("00000000-0000-4000-8000-00000000dead");
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-x", Birth(unknown, ("Presence", 1)), default);

        _h.Producer.Relations<RelationUpserted>().ShouldBeEmpty();
        var point = _h.Points.Items.Values.Single();
        point.Status.ShouldBe(DataPointStatus.NotAssigned);
        _h.Producer.NodeUpserts.Single().Values![IotVocabulary.Status].ShouldBe(DataPointStatus.NotAssigned);

        _h.Projection.Add(unknown, Ifc + "IfcSpace", Harness.UseCase, "neu");
        await service.SyncAsync(reconcile: true, full: false, default); // the projection caught up

        point.TargetId.ShouldBe(unknown);
        _h.Producer.Relations<RelationUpserted>().Single().Object.ShouldBe(unknown.ToString());
    }

    [Fact]
    public async Task Birth_before_projection_is_linked_once_the_projection_caught_up()
    {
        var late = Guid.NewGuid();
        var later = Guid.NewGuid();
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "a", Birth(late, ("T", 20)), default);
        await service.BirthAsync("hq", "gw01", "b", Birth(later, ("T", 20)), default);

        _h.Projection.Add(late, Ifc + "IfcSensor", Harness.UseCase);
        _h.Projection.Add(later, Ifc + "IfcSpace", Harness.UseCase);
        await service.SyncAsync(reconcile: true, full: false, default);

        _h.Points.Items.Values.ShouldAllBe(p => p.LinkedTargetId == p.RequestedTargetId);
        _h.Producer.Relations<RelationUpserted>().Count().ShouldBe(2);
    }

    [Fact]
    public async Task Target_of_wrong_class_is_not_linked()
    {
        await _h.Service().BirthAsync("hq", "gw01", "door", Birth(Door, ("Temperature", 20)), default);
        _h.Points.Items.Values.Single().Status.ShouldBe(DataPointStatus.NotAssigned);
        _h.Producer.Relations<RelationUpserted>().ShouldBeEmpty();
    }

    [Fact]
    public async Task T6_no_event_changes_another_node()
    {
        var service = _h.Service(intervalSeconds: 1);
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        await service.BirthAsync("hq", "gw01", "sensor-x", Birth(null, ("Temperature", 21)), default);
        _h.Clock.Advance(TimeSpan.FromSeconds(5));
        await service.DataAsync("hq", "gw01", "sensor-01", Data(23), Names("Temperature"), default);
        await service.SyncAsync(reconcile: true, full: true, default);
        await service.DeathAsync("hq", "gw01", null, default);
        var unassigned = _h.Points.Items.Values.Single(p => p.TargetId is null);
        await service.AssignAsync(unassigned.Id, Space, null, "sub-admin", "admin", Harness.Allowed, default);
        _h.Projection.Archive(Sensor);
        await service.SyncAsync(reconcile: true, full: false, default);

        var own = _h.Points.Items.Keys.Select(k => k.ToString()).ToHashSet();
        _h.Producer.Sent.Count.ShouldBeGreaterThan(4);
        foreach (var (_, e) in _h.Producer.Sent)
        {
            switch (e)
            {
                case NodeUpserted n:
                    own.ShouldContain(n.NodeId);
                    n.Classification.ShouldBe(IotVocabulary.DataPoint);
                    break;
                case RelationEvent r:
                    own.ShouldContain(r.Subject);
                    r.Predicate.ShouldBe(IotVocabulary.IsAbout);
                    break;
                default:
                    throw new ShouldAssertException($"unexpected {e.GetType().Name}");
            }
        }
    }

    [Fact]
    public async Task A1_manual_assignment_survives_rebirth_and_checks_the_class()
    {
        var service = _h.Service();
        await service.BirthAsync("gw", "gw01", "dev", Birth(null, ("Temperature", 21)), default);
        var point = _h.Points.Items.Values.Single();

        var ex = await Should.ThrowAsync<DataPointException>(() => service.AssignAsync(point.Id, Door, null, "sub-admin", "admin", Harness.Allowed, default));
        ex.StatusCode.ShouldBe(422);
        (await Should.ThrowAsync<DataPointException>(() => service.AssignAsync(point.Id, Guid.NewGuid(), null, "sub-admin", "admin", Harness.Allowed, default))).StatusCode.ShouldBe(404);

        var assigned = await service.AssignAsync(point.Id, Space, null, "sub-admin", "admin", Harness.Allowed, default);
        assigned.BatchId.ShouldNotBeNull();
        _h.Producer.Batches.Last().Actor.ShouldBe("sub-admin");
        point.AssignedBy.ShouldBe("admin");
        point.TargetId.ShouldBe(Space);
        point.Status.ShouldBe(DataPointStatus.Online);
        _h.Producer.Relations<RelationUpserted>().Single().Object.ShouldBe(Space.ToString());

        await service.BirthAsync("gw", "gw01", "dev", Birth(Sensor, ("Temperature", 21)), default);
        point.TargetId.ShouldBe(Space); // gaecoNodeId of a later birth does not override the user

        await service.AssignAsync(point.Id, null, null, "sub-admin", "admin", Harness.Allowed, default);
        point.Status.ShouldBe(DataPointStatus.NotAssigned);
        _h.Producer.Relations<RelationDeleted>().Single().Object.ShouldBe(Space.ToString());
    }

    [Fact]
    public async Task A1_assignment_needs_the_users_right_in_the_use_case_it_is_written_to()
    {
        _h.Assigned.Set(Harness.UseCase, Harness.Portfolio);
        var service = _h.Service();
        var dekaBuilding = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");
        _h.Projection.Add(dekaBuilding, "https://ibpdi.org/ontology/2.0/Building", Harness.Portfolio, "Deka 1");
        await service.BirthAsync("gw", "gw01", "dev", Birth(null, ("Temperature", 21)), default);
        var point = _h.Points.Items.Values.Single();
        var sent = _h.Producer.Sent.Count;
        var asked = new List<Guid>();
        Task<string?> OnlyDefaultUseCase(Guid useCaseId, CancellationToken _)
        {
            asked.Add(useCaseId);
            return Task.FromResult(useCaseId == Guid.Parse(Harness.UseCase) ? null : "Keine Ihrer Gruppen darf hier schreiben.");
        }

        var refused = await Should.ThrowAsync<DataPointException>(() =>
            service.AssignAsync(point.Id, dekaBuilding, null, "sub-user", "user", OnlyDefaultUseCase, default));

        refused.StatusCode.ShouldBe(403);
        asked.ShouldBe([Guid.Parse(Harness.Portfolio)]); // the only assigned use case that sees the target
        point.TargetId.ShouldBeNull();
        point.UseCaseId.ShouldBeEmpty();
        _h.Producer.Sent.Count.ShouldBe(sent);

        (await service.AssignAsync(point.Id, Space, null, "sub-user", "user", OnlyDefaultUseCase, default)).UseCaseId.ShouldBe(Harness.UseCase);
        point.TargetId.ShouldBe(Space);
    }

    [Fact]
    public async Task E5_archived_target_leaves_the_point_not_assigned_and_withdraws_the_link()
    {
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        var before = _h.Producer.Sent.Count;

        _h.Projection.Archive(Sensor);
        await service.SyncAsync(reconcile: true, full: false, default);

        var point = _h.Points.Items.Values.Single();
        point.Status.ShouldBe(DataPointStatus.NotAssigned);
        point.LinkedTargetId.ShouldBeNull();
        _h.Producer.Sent.Skip(before).Select(s => s.Event.GetType()).ShouldBe([typeof(NodeUpserted), typeof(RelationDeleted)]);
    }

    [Fact]
    public async Task Reconcile_without_changes_sends_nothing_and_confirms_shown_nodes()
    {
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        var point = _h.Points.Items.Values.Single();
        var before = _h.Producer.Sent.Count;
        _h.Projection.Add(point.Id, IotVocabulary.DataPoint, Harness.UseCase);

        await service.SyncAsync(reconcile: true, full: true, default);

        _h.Producer.Sent.Count.ShouldBe(before);
        point.ConfirmedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task Use_case_is_the_only_assigned_one_that_fits_else_none_until_one_is_left()
    {
        _h.Assigned.Set(Harness.UseCase, Harness.Portfolio);
        _h.Projection.Add(Building, "https://ibpdi.org/ontology/2.0/Building", Harness.Portfolio);
        var service = _h.Service();
        await service.BirthAsync("deka", "gw", "b1", Birth(Building, ("HeatMeter", 1000)), default);
        await service.BirthAsync("deka", "gw", "b2", Birth(null, ("HeatMeter", 1000)), default);

        var b1 = _h.Points.Items.Values.Single(p => p.DeviceId == "b1");
        var b2 = _h.Points.Items.Values.Single(p => p.DeviceId == "b2");
        b1.UseCaseId.ShouldBe(Harness.Portfolio); // the only assigned use case that sees its target
        b2.UseCaseId.ShouldBeEmpty(); // two assigned, no target: the user chooses
        _h.Producer.NodeUpserts.Select(n => n.NodeId).ShouldBe([b1.Id.ToString()]);
        (await _h.Views().GetAsync(b2.Id, default))!.UseCaseAssigned.ShouldBeFalse();

        _h.Assigned.Set(Harness.UseCase);
        await service.SyncAsync(reconcile: true, full: true, default);

        b2.UseCaseId.ShouldBe(Harness.UseCase);
        _h.Producer.Sent.Where(s => s.Event is NodeUpserted n && n.NodeId == b2.Id.ToString()).Select(s => s.UseCase).ShouldBe([Harness.UseCase]);
    }

    [Fact]
    public async Task Data_point_of_a_use_case_no_longer_assigned_is_not_written_until_another_is_chosen()
    {
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        var point = _h.Points.Items.Values.Single();
        point.UseCaseId.ShouldBe(Harness.UseCase);
        _h.Projection.Add(Building, Ifc + "IfcBuilding", Harness.Portfolio, "Portfolio HQ");
        _h.Assigned.Set(Harness.Portfolio);
        var before = _h.Producer.Sent.Count;

        await service.DataAsync("hq", "gw01", "sensor-01", Data(30), Names("Temperature"), default);
        await service.SyncAsync(reconcile: true, full: true, default);

        _h.Producer.Sent.Count.ShouldBe(before);
        point.UseCaseId.ShouldBe(Harness.UseCase); // not replaced by the only one left
        (await _h.Views().GetAsync(point.Id, default))!.UseCaseAssigned.ShouldBeFalse();

        (await Should.ThrowAsync<DataPointException>(() =>
            service.AssignAsync(point.Id, Building, null, "sub-admin", "admin", Harness.Allowed, default))).StatusCode.ShouldBe(409);
        (await Should.ThrowAsync<DataPointException>(() =>
            service.AssignAsync(point.Id, Building, Guid.Parse(Harness.UseCase), "sub-admin", "admin", Harness.Allowed, default))).StatusCode.ShouldBe(409);
        (await Should.ThrowAsync<DataPointException>(() =>
            service.AssignAsync(point.Id, Space, Guid.Parse(Harness.Portfolio), "sub-admin", "admin", Harness.Allowed, default))).StatusCode.ShouldBe(422);
        _h.Producer.Sent.Count.ShouldBe(before);

        var moved = await service.AssignAsync(point.Id, Building, Guid.Parse(Harness.Portfolio), "sub-admin", "admin", Harness.Allowed, default);

        moved.UseCaseId.ShouldBe(Harness.Portfolio);
        var events = _h.Producer.Sent.Skip(before).ToList();
        events.ShouldAllBe(s => s.UseCase == Harness.Portfolio);
        // Stated in full in the new use case with its link; the old use case is not assigned, so nothing goes there.
        ((NodeUpserted)events[0].Event).Values!.ShouldContainKey(IotVocabulary.Name);
        events.Select(s => s.Event.GetType()).ShouldBe([typeof(NodeUpserted), typeof(RelationUpserted)]);
        (await _h.Views().GetAsync(point.Id, default))!.UseCaseAssigned.ShouldBeTrue();
    }

    [Fact]
    public async Task Moving_a_data_point_takes_it_out_of_its_old_use_case_while_that_is_assigned()
    {
        _h.Assigned.Set(Harness.UseCase, Harness.Portfolio);
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        var point = _h.Points.Items.Values.Single();
        point.UseCaseId.ShouldBe(Harness.UseCase);
        point.LinkedTargetId.ShouldBe(Sensor);
        _h.Projection.Add(Building, Ifc + "IfcBuilding", Harness.Portfolio, "Portfolio HQ");
        var before = _h.Producer.Sent.Count;
        Task<string?> NotInTheOldOne(Guid useCaseId, CancellationToken _) =>
            Task.FromResult(useCaseId == Guid.Parse(Harness.UseCase) ? "Keine Ihrer Gruppen darf hier schreiben." : null);

        (await Should.ThrowAsync<DataPointException>(() =>
            service.AssignAsync(point.Id, Building, Guid.Parse(Harness.Portfolio), "sub-user", "user", NotInTheOldOne, default))).StatusCode.ShouldBe(403);
        _h.Producer.Sent.Count.ShouldBe(before);
        point.UseCaseId.ShouldBe(Harness.UseCase);

        await service.AssignAsync(point.Id, Building, Guid.Parse(Harness.Portfolio), "sub-admin", "admin", Harness.Allowed, default);

        var events = _h.Producer.Sent.Skip(before).Select(s => (s.UseCase, Type: s.Event.GetType())).ToList();
        events.ShouldBe([
            (Harness.UseCase, typeof(RelationDeleted)), (Harness.UseCase, typeof(NodeDeleted)),
            (Harness.Portfolio, typeof(NodeUpserted)), (Harness.Portfolio, typeof(RelationUpserted)),
        ]);
        point.UseCaseId.ShouldBe(Harness.Portfolio);
        point.LinkedTargetId.ShouldBe(Building);
    }

    [Fact]
    public async Task Birth_before_the_use_cases_are_listed_keeps_the_link()
    {
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        var point = _h.Points.Items.Values.Single();
        _h.Projection.Nodes.Remove(Sensor); // after a start the projection shows nothing until it is listed
        _h.Assigned.Listed = false;

        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 22)), default);
        _h.Assigned.Listed = true;
        _h.Clock.Advance(TimeSpan.FromMinutes(5));
        await service.SyncAsync(reconcile: false, full: true, default);

        point.TargetId.ShouldBe(Sensor);
        _h.Producer.Relations<RelationDeleted>().ShouldBeEmpty();
    }

    [Fact]
    public async Task Assignment_waits_until_the_assigned_use_cases_are_listed()
    {
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(null, ("Temperature", 21)), default);
        _h.Assigned.Listed = false;

        (await Should.ThrowAsync<DataPointException>(() =>
            service.AssignAsync(_h.Points.Items.Values.Single().Id, Space, null, "sub-admin", "admin", Harness.Allowed, default))).StatusCode.ShouldBe(503);
    }

    [Fact]
    public async Task Failed_write_asks_for_a_retry_that_plans_every_point()
    {
        var service = _h.Service();
        _h.Producer.Fail = true;
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        _h.Points.Items.Values.Single().LinkedTargetId.ShouldBeNull();
        _h.Sync.Take().ShouldBe(GraphSync.Work.Retry);

        _h.Producer.Fail = false;
        await service.SyncAsync(reconcile: true, full: true, default);

        _h.Points.Items.Values.Single().LinkedTargetId.ShouldBe(Sensor);
        _h.Producer.Relations<RelationUpserted>().Count().ShouldBe(1);
    }

    [Fact]
    public async Task Unknown_alias_or_metric_asks_for_rebirth()
    {
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);

        (await service.DataAsync("hq", "gw01", "sensor-01", Data(22, alias: 99), Names("Temperature"), default)).NeedsRebirth.ShouldBeTrue();
        (await service.DataAsync("hq", "gw01", "sensor-02", Data(22), Names("Temperature"), default)).NeedsRebirth.ShouldBeTrue();
        (await service.DataAsync("hq", "gw01", "sensor-01", Data(22), Names("Temperature"), default)).ShouldBe(new DataResult(1, false));
    }

    [Fact]
    public async Task T7_viewer_at_space_shows_the_points_of_both_sensors()
    {
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21), ("Humidity", 45)), default);
        await service.BirthAsync("hq", "gw01", "sensor-02", Birth(Sensor2, ("CO2", 600)), default);
        await service.BirthAsync("hq", "gw01", "sensor-x", Birth(null, ("CO2", 600)), default);

        var atSpace = await _h.Views().ForNodeAsync(Space, descendants: true, default);
        atSpace.DataPoints.Count.ShouldBe(3);
        atSpace.Ancestors.Select(a => a.Id).ShouldBe([Building]);

        var atBuilding = await _h.Views().ForNodeAsync(Building, descendants: true, default);
        atBuilding.DataPoints.Count.ShouldBe(3);

        var atSensor = await _h.Views().ForNodeAsync(Sensor, descendants: true, default);
        atSensor.DataPoints.Select(p => p.MetricName).ShouldBe(["Humidity", "Temperature"], ignoreOrder: true);
        atSensor.DataPoints[0].Location.Select(l => l.Id).ShouldBe([Space, Building]);

        var point = atSensor.DataPoints[0];
        var self = await _h.Views().ForNodeAsync(point.Id, descendants: true, default);
        self.DataPoints.Single().Id.ShouldBe(point.Id);
    }

    [Fact]
    public async Task Nothing_is_written_in_a_use_case_without_write_right_until_it_gets_one()
    {
        var service = _h.Service();
        _h.Rights.Set(Harness.UseCase);
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        await service.DataAsync("hq", "gw01", "sensor-01", Data(22), Names("Temperature"), default);
        _h.Clock.Advance(TimeSpan.FromMinutes(5));
        await service.SyncAsync(reconcile: false, full: false, default);

        _h.Producer.Sent.ShouldBeEmpty();
        var point = _h.Points.Items.Values.Single();
        point.SentProperties.ShouldBeEmpty();
        point.LinkedTargetId.ShouldBeNull();

        _h.Rights.Writable.Clear();
        await service.SyncAsync(reconcile: true, full: true, default);

        var node = _h.Producer.NodeUpserts.Single();
        node.Values![IotVocabulary.Name].ShouldBe("sensor-01 / Temperature");
        node.Values[IotVocabulary.LastValue].ShouldBe("22");
        _h.Producer.Relations<RelationUpserted>().Single().Object.ShouldBe(Sensor.ToString());
    }

    [Fact]
    public void Changed_rights_plan_every_point_once_they_are_saved()
    {
        _h.Sync.RightsChanging();
        _h.Sync.Take().ShouldBe(GraphSync.Work.None);

        _h.Sync.RightsSaved();
        _h.Sync.Take().ShouldBe(GraphSync.Work.UseCases);
        _h.Sync.RightsSaved();
        _h.Sync.Take().ShouldBe(GraphSync.Work.None);
    }

    [Fact]
    public async Task Only_writable_properties_are_sent_the_others_follow_once_the_right_is_granted()
    {
        var service = _h.Service();
        _h.Rights.Set(Harness.UseCase, IotVocabulary.LastValue, IotVocabulary.LastValueTimestamp);
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);

        var first = _h.Producer.NodeUpserts.Single();
        first.Values!.Keys.ShouldBe([IotVocabulary.LastValue, IotVocabulary.LastValueTimestamp], ignoreOrder: true);
        var point = _h.Points.Items.Values.Single();
        point.SentProperties.ShouldNotContainKey(IotVocabulary.Name);

        _h.Rights.Writable.Clear();
        await service.SyncAsync(reconcile: true, full: true, default);

        var second = _h.Producer.NodeUpserts.Last();
        second.Values![IotVocabulary.Name].ShouldBe("sensor-01 / Temperature");
        second.Values.ShouldNotContainKey(IotVocabulary.LastValue); // the graph has it already
        point.SentProperties.ShouldContainKey(IotVocabulary.Name);
    }

    [Fact]
    public async Task Viewer_shows_points_linked_by_another_source()
    {
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-x", Birth(null, ("CO2", 600)), default);
        var point = _h.Points.Items.Values.Single();
        _h.Projection.Link(point.Id, IotVocabulary.IsAbout, Space); // written in the Instance Service

        var atSpace = await _h.Views().ForNodeAsync(Space, descendants: true, default);
        var view = atSpace.DataPoints.Single();
        view.Id.ShouldBe(point.Id);
        view.TargetId.ShouldBeNull(); // not the app's own link: it cannot withdraw it
        view.LinkedByOtherSource.ShouldBeTrue();
        view.Target!.Id.ShouldBe(Space);
        view.Status.ShouldBe(DataPointStatus.Online);

        var atBuilding = await _h.Views().ForNodeAsync(Building, descendants: true, default);
        atBuilding.DataPoints.Single().Location.Select(l => l.Id).ShouldBe([Building]);
    }

    [Fact]
    public async Task Viewer_shows_a_point_the_app_linked_elsewhere_at_the_place_another_source_linked()
    {
        var space2 = Guid.Parse("22222222-2222-4222-8222-222222222222");
        _h.Projection.Add(space2, Ifc + "IfcSpace", Harness.UseCase, "7");
        var service = _h.Service();
        await service.BirthAsync("hq", "gw01", "sensor-01", Birth(Sensor, ("Temperature", 21)), default);
        var point = _h.Points.Items.Values.Single();
        _h.Projection.Link(point.Id, IotVocabulary.IsAbout, Sensor); // the app's own link
        _h.Projection.Link(point.Id, IotVocabulary.IsAbout, space2); // written in the Instance Service

        var atSpace2 = (await _h.Views().ForNodeAsync(space2, descendants: true, default)).DataPoints.Single();
        atSpace2.Id.ShouldBe(point.Id);
        atSpace2.TargetId.ShouldBeNull();
        atSpace2.LinkedByOtherSource.ShouldBeTrue();
        atSpace2.Target!.Id.ShouldBe(space2);

        var atSensor = (await _h.Views().ForNodeAsync(Sensor, descendants: true, default)).DataPoints.Single();
        atSensor.TargetId.ShouldBe(Sensor);
        atSensor.LinkedByOtherSource.ShouldBeFalse();
    }

    [Fact]
    public async Task Overlong_names_units_and_values_are_not_stored()
    {
        var service = _h.Service();
        var longName = new string('m', SparkplugTopic.MaxIdLength + 1);
        var longValue = new string('v', DataPointService.MaxValueLength + 1);
        var birth = new SparkplugPayload(Now, 1,
        [
            new SparkplugMetric("Temperature", 10, DataType.Double, new SparkplugValue(21.0), Now,
                new Dictionary<string, string> { ["engUnit"] = new('u', SparkplugTopic.MaxIdLength + 1) }),
            new SparkplugMetric(longName, 11, DataType.Double, new SparkplugValue(1.0), Now, new Dictionary<string, string>()),
            new SparkplugMetric("Log", 12, DataType.String, new SparkplugValue(longValue), Now, new Dictionary<string, string>()),
        ]);

        await service.BirthAsync("hq", "gw01", "sensor-01", birth, default);

        _h.Points.Items.Values.Select(p => p.MetricName).ShouldBe(["Temperature", "Log"], ignoreOrder: true);
        _h.Points.Items.Values.ShouldAllBe(p => p.Unit == null);
        _h.Measurements.Items.Select(m => m.Text).ShouldBe(["21"]);

        var data = new SparkplugPayload(Now, 2,
        [
            new SparkplugMetric(null, 12, DataType.String, new SparkplugValue(longValue), Now, new Dictionary<string, string>()),
            new SparkplugMetric(longName, null, DataType.Double, new SparkplugValue(2.0), Now, new Dictionary<string, string>()),
        ]);
        var result = await service.DataAsync("hq", "gw01", "sensor-01", data, m => m.Name ?? "Log", default);

        result.Stored.ShouldBe(0);
        result.NeedsRebirth.ShouldBeFalse(); // an overlong name is dropped, not announced by asking for a rebirth
        _h.Points.Items.Values.Single(p => p.MetricName == "Log").LastValue.ShouldBeNull();
    }
}
