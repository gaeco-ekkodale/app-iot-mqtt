// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.UseCase.Projection;
using Gaeco.IotMqtt.Domain.Graph;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.IotMqtt.Api.Services;

/// <summary>A use case assigned to the app, with its name (the id while the name is not known).</summary>
public sealed record UseCaseView(Guid Id, string Name);

/// <param name="Listed">False while the graph projection has not been given its use cases yet: the list may be incomplete.</param>
/// <param name="UseCases">The use cases assigned to the app, by name: the only ones a data point can be written to.</param>
public sealed record AssignedUseCasesView(bool Listed, IReadOnlyList<UseCaseView> UseCases);

/// <summary>The use cases assigned to the app with their names from the use case projection.</summary>
public sealed class UseCaseCatalog(IAssignedUseCases assigned, IUseCaseQueries useCases)
{
    public async Task<AssignedUseCasesView> ListAsync(CancellationToken cancellationToken)
    {
        var listed = assigned.Listed;
        var ids = assigned.UseCaseIds.ToList();
        var names = ids.Count == 0
            ? new Dictionary<Guid, string>()
            : await useCases.UseCases.Where(u => ids.Contains(u.UseCaseId))
                .ToDictionaryAsync(u => u.UseCaseId, u => u.Name, cancellationToken);
        return new AssignedUseCasesView(listed,
        [
            .. ids.Select(id => new UseCaseView(id, names.GetValueOrDefault(id) is { Length: > 0 } name ? name : id.ToString()))
                .OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase),
        ]);
    }
}
