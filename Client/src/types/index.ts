// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

// Contract of the IoT-MQTT service (Server/Api/Services/ViewService.cs, Endpoints/Endpoints.cs).

export type DataPointStatus = 'online' | 'offline' | 'not assigned'

/** A node of the building graph. kind: Sensor | Space | Storey | Building | PortfolioBuilding | null. */
export interface Place {
  id: string
  name: string | null
  classification: string
  kind: string | null
}

export interface DataPoint {
  id: string
  name: string
  groupId: string
  edgeNodeId: string
  deviceId: string
  metricName: string
  dataType: string
  unit: string | null
  status: DataPointStatus
  online: boolean
  offlineSince: string | null
  lastValue: string | null
  lastNumber: number | null
  lastValueAt: string | null
  targetId: string | null
  requestedTargetId: string | null
  manuallyAssigned: boolean
  /** The use case the data point is written to; empty while none is chosen. */
  useCaseId: string
  /** False while it is not written to the graph: no use case chosen, or one no longer assigned to the app. */
  useCaseAssigned: boolean
  confirmedAt: string | null
  target: Place | null
  /** Ancestors of the target, nearest first (space, storey, building, ...). */
  location: Place[]
  /** The target is linked by another source (e.g. the Instance Service), not by the app: the app cannot withdraw it. */
  linkedByOtherSource?: boolean
}

export interface NodeDataPoints {
  node: Place | null
  ancestors: Place[]
  dataPoints: DataPoint[]
}

export interface HistoryValue {
  t: string
  v: number | null
  text: string | null
}

export interface History {
  dataPointId: string
  unit: string | null
  dataType: string
  from: string
  to: string
  values: HistoryValue[]
}

export interface Device {
  groupId: string
  edgeNodeId: string
  deviceId: string
  online: boolean
  dataPoints: number
  assigned: number
  lastValueAt: string | null
}

/** A use case assigned to the app (name: its id while the name is not known). */
export interface UseCase {
  id: string
  name: string
}

/** The use cases the admin assigned to the app; listed is false while they are still read. */
export interface AssignedUseCases {
  listed: boolean
  useCases: UseCase[]
}

export interface Status {
  useCases: AssignedUseCases
  /** Data points not written to the graph: no assigned use case is chosen for them. */
  withoutUseCase: number
  projectedNodes: number
  projectedEdges: number
  graphCaughtUp: boolean
  graphPending: number
  graphError: string | null
  dataPoints: number
  assigned: number
  online: number
  measurements: number
  mqttConnected: boolean
  mqttHostId: string
  lastMessageAt: string | null
  messages: number
  decodeErrors: number
  rebirthRequests: number
  mqttError: string | null
  edgeNodes: string[]
  throttleIntervalSeconds: number
  deadband: number
  /** Per state topic read: rebuilding / caught up / reading, position and pending. */
  topics: Record<string, string>
}

/** The answer to an assignment: the data point and the change batch that carries it to the graph. */
export interface AssignResponse {
  dataPoint: DataPoint
  /** null when the graph had the assignment already. */
  batchId: string | null
  useCaseId: string
}

/** A batch of this app that the graph applied. */
export interface AppliedBatch {
  batchId: string
  useCaseId: string
  nodes: number
  relations: number
  conflicts: number
}
