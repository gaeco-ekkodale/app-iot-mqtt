// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection;
using Gaeco.IotMqtt.Domain.Iot;

namespace Gaeco.IotMqtt.Api.Services;

/// <summary>
/// What the use cases may write of <see cref="IotVocabulary.DataPoint"/>, as the event router checks it: the
/// properties with Write over all user groups of the use case. The router refuses a whole change with one property
/// the use case may not write, so the app sends only these.
/// </summary>
public interface IDataPointRights
{
    /// <summary>The writable properties per use case; a use case without any is left out.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlySet<string>>> WritableAsync(IReadOnlyCollection<Guid> useCaseIds,
        CancellationToken cancellationToken);
}

/// <summary><see cref="IDataPointRights"/> from the access projection.</summary>
public sealed class DataPointRights(IAccessCatalog catalog) : IDataPointRights
{
    public async Task<IReadOnlyDictionary<Guid, IReadOnlySet<string>>> WritableAsync(IReadOnlyCollection<Guid> useCaseIds,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, IReadOnlySet<string>>();
        if (useCaseIds.Count == 0)
            return result;

        var wanted = useCaseIds.ToHashSet();
        var writable = new Dictionary<Guid, HashSet<string>>();
        await foreach (var row in catalog.StreamRightsAsync(classificationIdentifiers: [IotVocabulary.DataPoint], cancellationToken: cancellationToken))
        {
            if (!wanted.Contains(row.UseCaseId))
                continue;
            foreach (var right in row.Properties.Where(r => r.CanWrite))
            {
                if (!writable.TryGetValue(row.UseCaseId, out var set))
                    writable[row.UseCaseId] = set = new HashSet<string>(StringComparer.Ordinal);
                set.Add(right.PropertyIdentifier);
            }
        }

        foreach (var (useCaseId, set) in writable)
            result[useCaseId] = set;
        return result;
    }
}
