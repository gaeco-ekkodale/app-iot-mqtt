// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.IotMqtt.Api.Services;
using Microsoft.AspNetCore.SignalR;

namespace Gaeco.IotMqtt.Api.Hubs;

/// <summary>
/// The service's progress for its own client: <c>ProgressChanged</c> with every stream it reads, sent on connect
/// and on change. Anonymous: it carries only counts; names come from the authenticated API.
/// </summary>
public class ProgressHub(ConsumptionProgress progress) : Hub
{
    /// <summary>Client method invoked with the <see cref="ProgressDto"/> of every stream.</summary>
    public const string ProgressChangedEvent = "ProgressChanged";

    /// <summary>Sends the current state to a new client, which otherwise waits for the next change.</summary>
    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync(ProgressChangedEvent, progress.Snapshot());
        await base.OnConnectedAsync();
    }
}
