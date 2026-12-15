// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { AppliedBatch, AssignedUseCases, AssignResponse, DataPoint, Device, History, NodeDataPoints, Place, Status } from '../types'
import { ApiError } from './client'
import { api } from './client'

const enc = encodeURIComponent

export const getDataPoints = (status?: string, q?: string): Promise<DataPoint[]> => {
  const p = new URLSearchParams()
  if (status) p.set('status', status)
  if (q) p.set('q', q)
  const query = p.toString()
  return api.get(`/api/datapoints${query ? `?${query}` : ''}`)
}

export const getDataPoint = (id: string): Promise<DataPoint> => api.get(`/api/datapoints/${enc(id)}`)

export const getHistory = (id: string, from: Date, to?: Date): Promise<History> => {
  const p = new URLSearchParams({ from: from.toISOString() })
  if (to) p.set('to', to.toISOString())
  return api.get(`/api/datapoints/${enc(id)}/history?${p}`)
}

/** Links the data point to the place (null: unlinks it); it is written to the use case from then on. */
export const assignDataPoint = (id: string, targetId: string | null, useCaseId: string): Promise<AssignResponse> =>
  api.put(`/api/datapoints/${enc(id)}/target`, { targetId, useCaseId })

export const getNodeDataPoints = (nodeId: string, descendants = true): Promise<NodeDataPoints> =>
  api.get(`/api/nodes/${enc(nodeId)}/datapoints?descendants=${descendants}`)

/** Places by name; with useCaseId only those of that use case. */
export const searchTargets = (q: string, limit = 50, useCaseId?: string | null): Promise<Place[]> =>
  api.get(`/api/targets/search?q=${enc(q)}&limit=${limit}${useCaseId ? `&useCaseId=${enc(useCaseId)}` : ''}`)

/** The use cases assigned to the app: the only ones a data point can be written to. */
export const getUseCases = (): Promise<AssignedUseCases> => api.get('/api/usecases')

export const getDevices = (): Promise<Device[]> => api.get('/api/devices')

export const getStatus = (): Promise<Status> => api.get('/api/status')

/** The batch once the graph applied it; null while it has not (or rejected it: see the Event Router). */
export const getBatch = async (batchId: string): Promise<AppliedBatch | null> => {
  try {
    return await api.get<AppliedBatch>(`/api/batches/${enc(batchId)}`)
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return null
    throw e
  }
}

/** Waits until the graph applied the batch, asking once a second; false when it did not within the time. */
export const waitForBatch = async (batchId: string, seconds = 20): Promise<boolean> => {
  for (let i = 0; i < seconds; i++) {
    if (await getBatch(batchId)) return true
    await new Promise((resolve) => setTimeout(resolve, 1000))
  }
  return false
}
