// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Graph.Contracts;
using Gaeco.Graph.Projection;
using Gaeco.IotMqtt.Api.Tests.Fakes;
using Gaeco.IotMqtt.Domain.Graph;
using Gaeco.IotMqtt.Domain.Iot;
using Gaeco.IotMqtt.Domain.Models;
using Gaeco.IotMqtt.Infrastructure;

namespace Gaeco.IotMqtt.Api.Tests.Unit;

public class AssignedUseCasesTests
{
    private static readonly Guid Visible = Guid.Parse(Harness.UseCase);
    private static readonly Guid Hidden = Guid.Parse(Harness.Portfolio);

    private sealed class Progress(params Guid[] useCases) : IGraphProjectionProgress
    {
        public GraphProjectionProgress Current { get; } = new()
        {
            Listed = true,
            Topics = useCases.ToDictionary(GraphTopics.Current, _ => new GraphTopicProgress { CaughtUp = true }),
        };

        public event EventHandler? Changed { add { } remove { } }
    }

    [Fact]
    public void A_hidden_use_case_is_not_assigned_although_its_rows_stay()
    {
        // The reader no longer sees the topic of Hidden: it left the progress, its rows are still in the tables.
        var assigned = new AssignedUseCases(new Progress(Visible));

        assigned.UseCaseIds.ShouldBe([Visible]);
        assigned.Contains(Hidden).ShouldBeFalse();
        assigned.Only().ShouldBe(Visible);
    }

    [Fact]
    public async Task A_data_point_of_a_hidden_use_case_is_shown_as_not_written_and_not_written()
    {
        var h = new Harness();
        var point = new DataPoint
        {
            Id = IotVocabulary.NodeId("g", "e", "d", "m"), GroupId = "g", EdgeNodeId = "e", DeviceId = "d", MetricName = "m",
            UseCaseId = Hidden.ToString(), LastValue = "1", LastValueAt = h.Clock.GetUtcNow(),
        };
        h.Points.Add(point);

        var view = (await h.Views().ListAsync(null, null, 10, CancellationToken.None)).Single();
        await h.Service().SyncAsync(reconcile: true, full: true, CancellationToken.None);

        view.UseCaseAssigned.ShouldBeFalse();
        h.Producer.Sent.ShouldBeEmpty();
    }
}
