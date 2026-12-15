// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Security.Claims;
using Gaeco.Access.Projection;
using Gaeco.IotMqtt.Api.Options;
using Gaeco.IotMqtt.Domain.Graph;
using Gaeco.IotMqtt.Domain.Iot;
using Microsoft.Extensions.Options;

namespace Gaeco.IotMqtt.Api.Services;

/// <summary>
/// Whether a user may assign data points in a use case (UC-12 A1): the user's groups (claim <c>groups</c>, resolved
/// against the access projection) need Write on every property of <c>mont:IotDataPoint</c> there. The event router
/// checks only the rights of the app in the use case; the app checks the user, so nobody assigns through the rights
/// of the app.
/// </summary>
public sealed class AssignPermission(IAccessCatalog catalog, IOptions<KeycloakOptions> keycloak)
{
    /// <summary>Written by the Keycloak group membership mapper, with full paths such as <c>/Admin</c>.</summary>
    public const string GroupsClaim = "groups";

    /// <summary>Why the user may not assign in the use case, in German; null when the user may (or nobody signs in: tests).</summary>
    public async Task<string?> DeniedAsync(ClaimsPrincipal user, Guid useCaseId, CancellationToken cancellationToken)
    {
        if (!keycloak.Value.RequireAuthentication)
            return null;

        var groups = await catalog.ResolveUserGroupIdsAsync(user.FindAll(GroupsClaim).Select(c => c.Value), cancellationToken);
        IReadOnlyList<PropertyAccessRight> rights = groups.Count == 0
            ? []
            : await catalog.GetEffectiveRightsAsync(useCaseId, groups, IotVocabulary.DataPoint, cancellationToken);
        var missing = MissingWrite(rights, IotVocabulary.Properties);
        return missing.Count == 0
            ? null
            : $"Keine Ihrer Gruppen darf im Use Case {useCaseId} IoT-Datenpunkte schreiben (fehlt: {string.Join(", ", missing.Select(NodeValues.LocalName))}). " +
              "Ein Administrator vergibt das Recht im Access-Modul.";
    }

    /// <summary>The properties of <paramref name="required"/> without Write in <paramref name="rights"/>.</summary>
    public static IReadOnlyList<string> MissingWrite(IEnumerable<PropertyAccessRight> rights, IEnumerable<string> required)
    {
        var writable = rights.Where(r => r.CanWrite).Select(r => r.PropertyIdentifier).ToHashSet(StringComparer.Ordinal);
        return [.. required.Where(p => !writable.Contains(p))];
    }
}
