// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.IotMqtt.Domain.Graph;

/// <summary>
/// The use cases the admin assigned to the app in PlatformConfig: the graph the app reads, and the only use cases
/// it may write data points to (the event router refuses any other).
/// </summary>
public interface IAssignedUseCases
{
    /// <summary>The assigned use cases, ordered by id; complete once <see cref="Listed"/>.</summary>
    IReadOnlyList<Guid> UseCaseIds { get; }

    /// <summary>Whether <see cref="UseCaseIds"/> is complete.</summary>
    bool Listed { get; }
}

public static class AssignedUseCasesExtensions
{
    public static bool Contains(this IAssignedUseCases assigned, Guid useCaseId) => assigned.UseCaseIds.Contains(useCaseId);

    public static bool Contains(this IAssignedUseCases assigned, string? useCaseId) =>
        Guid.TryParse(useCaseId, out var id) && assigned.Contains(id);

    /// <summary>
    /// The use case a data point goes to without a choice: the only assigned use case among
    /// <paramref name="candidates"/> (all assigned ones when null); null with none or several, or while the list
    /// is incomplete.
    /// </summary>
    public static Guid? Only(this IAssignedUseCases assigned, IEnumerable<Guid>? candidates = null)
    {
        if (!assigned.Listed)
            return null;
        var ids = candidates is null ? assigned.UseCaseIds : [.. candidates.Distinct().Where(assigned.Contains)];
        return ids.Count == 1 ? ids[0] : null;
    }
}
