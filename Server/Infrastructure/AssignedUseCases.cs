// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Graph.Projection;
using Gaeco.IotMqtt.Domain.Graph;

namespace Gaeco.IotMqtt.Infrastructure;

/// <summary>
/// The use cases the graph projection reads: those assigned to the app's Kafka client. The list is computed once per
/// progress state, as callers ask for each data point.
/// </summary>
public sealed class AssignedUseCases(IGraphProjectionProgress progress) : IAssignedUseCases
{
    private sealed record Snapshot(GraphProjectionProgress Progress, Guid[] UseCaseIds);

    private Snapshot? _last;

    public IReadOnlyList<Guid> UseCaseIds
    {
        get
        {
            var current = progress.Current;
            var last = Volatile.Read(ref _last);
            if (last is null || !ReferenceEquals(last.Progress, current))
                Volatile.Write(ref _last, last = new Snapshot(current, [.. current.UseCases.Order()]));
            return last.UseCaseIds;
        }
    }

    public bool Listed => progress.Current.Listed;
}
