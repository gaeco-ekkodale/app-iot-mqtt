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
/// Plans every data point again when the rights on <see cref="IotVocabulary.DataPoint"/> changed, so values kept
/// back for want of a right are sent. A batch is applied inside its transaction: the sync starts once the reader
/// reached the end, when the rights are saved.
/// </summary>
public sealed class AccessRightsChanged(GraphSync sync) : IAccessProjectionHandler
{
    public Task OnBatchAppliedAsync(AccessChanges changes, CancellationToken cancellationToken)
    {
        if (changes.UpsertedClassificationRights.Any(r => r.ClassificationIdentifier == IotVocabulary.DataPoint)
            || changes.DeletedClassificationRights.Any(r => r.ClassificationIdentifier == IotVocabulary.DataPoint))
            sync.RightsChanging();
        return Task.CompletedTask;
    }

    public Task OnCaughtUpAsync(string topic, CancellationToken cancellationToken)
    {
        sync.RightsSaved();
        return Task.CompletedTask;
    }
}
