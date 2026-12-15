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
using Gaeco.UseCase.Projection;

namespace Gaeco.IotMqtt.Api.Services;

/// <summary>One stream of the progress hub: what is left, the saved read position, whether it reads its topic again.</summary>
public sealed record ProgressDto(string Source, long Pending, long Applied, string? SubjectId, bool Retrying, bool Rereading);

/// <summary>The streams the service reads: the graph of its use cases and the use cases.</summary>
public class ConsumptionProgress(IGraphProjectionProgress graph, IUseCaseProjectionProgress useCases)
{
    /// <summary>Raised after a stream changed, on the reader's thread: a handler returns at once.</summary>
    public event EventHandler? Changed
    {
        add
        {
            graph.Changed += value;
            useCases.Changed += value;
        }
        remove
        {
            graph.Changed -= value;
            useCases.Changed -= value;
        }
    }

    public IReadOnlyList<ProgressDto> Snapshot()
    {
        var g = graph.Current;
        var u = useCases.Current;
        return
        [
            new ProgressDto("graph", g.Pending, g.Topics.Values.Sum(t => t.Position), null, Retrying: g.LastError is not null, g.Rebuilding),
            new ProgressDto("useCases", u.Pending, u.Topics.Values.Sum(t => t.Position), null, Retrying: u.LastError is not null, u.Rebuilding),
        ];
    }
}
