// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useQuery } from '@tanstack/react-query'
import { getUseCases } from '../api/iot'
import type { DataPoint, UseCase } from '../types'

/** The use cases the admin assigned to the app: the only ones a data point can be written to. */
export const useAssignedUseCases = () => useQuery({ queryKey: ['usecases'], queryFn: getUseCases })

/** The use case offered for a data point: its own while it is assigned, else the only one assigned. */
export function presetUseCase(point: DataPoint, useCases: UseCase[]): string | null {
  if (point.useCaseAssigned && useCases.some((u) => u.id === point.useCaseId)) return point.useCaseId
  return useCases.length === 1 ? useCases[0].id : null
}

export const nameOfUseCase = (id: string, useCases: UseCase[] | undefined): string => useCases?.find((u) => u.id === id)?.name ?? id

/** Where a data point stands with its use case, for people; null while it is written to an assigned one. */
export function notWrittenReason(point: DataPoint): string | null {
  if (point.useCaseAssigned) return null
  return point.useCaseId
    ? 'Sein Use Case ist der App nicht mehr zugewiesen; er wird nicht in den Gebäudegraph geschrieben.'
    : 'Noch kein Use Case gewählt; er wird erst danach in den Gebäudegraph geschrieben.'
}
