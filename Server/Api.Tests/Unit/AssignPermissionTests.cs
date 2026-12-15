// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Contracts;
using Gaeco.Access.Projection;
using Gaeco.IotMqtt.Api.Services;
using Gaeco.IotMqtt.Domain.Iot;

namespace Gaeco.IotMqtt.Api.Tests.Unit;

/// <summary>Who may assign a data point (UC-12 A1): Write on every property of mont:IotDataPoint in the use case.</summary>
public class AssignPermissionTests
{
    [Fact]
    public void Needs_write_on_every_property_of_the_data_point()
    {
        var all = IotVocabulary.Properties.Select(p => new PropertyAccessRight(p, AccessRights.Write)).ToList();
        AssignPermission.MissingWrite(all, IotVocabulary.Properties).ShouldBeEmpty();

        var statusReadOnly = all.Select(r => r.PropertyIdentifier == IotVocabulary.Status
            ? new PropertyAccessRight(r.PropertyIdentifier, AccessRights.Read)
            : r);
        AssignPermission.MissingWrite(statusReadOnly, IotVocabulary.Properties).ShouldBe([IotVocabulary.Status]);

        AssignPermission.MissingWrite([], IotVocabulary.Properties).ShouldBe(IotVocabulary.Properties);
    }
}
