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

namespace Gaeco.IotMqtt.Api.Services;

/// <summary>Starts a reconcile each time the graph projection is complete for a use case.</summary>
public sealed class GraphCaughtUp(GraphSync sync) : IGraphProjectionHandler
{
    public Task OnBatchAppliedAsync(GraphChanges changes, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task OnCaughtUpAsync(Guid useCaseId, CancellationToken cancellationToken)
    {
        sync.ProjectionCaughtUp();
        return Task.CompletedTask;
    }
}
