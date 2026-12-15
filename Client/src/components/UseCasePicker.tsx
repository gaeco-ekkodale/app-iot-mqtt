// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { UseCase } from '../types'

/** The choice among the assigned use cases; with only one there is nothing to choose. */
export function UseCasePicker({
  useCases,
  value,
  onChange,
  disabled,
}: {
  useCases: UseCase[]
  value: string | null
  onChange: (useCaseId: string | null) => void
  disabled?: boolean
}) {
  if (useCases.length === 1) return <p className="text-sm text-gray-700">{useCases[0].name}</p>
  return (
    <select
      value={value ?? ''}
      onChange={(e) => onChange(e.target.value || null)}
      disabled={disabled}
      aria-label="Use Case"
      className="w-full rounded-md border border-gray-300 bg-white px-2 py-1.5 text-sm"
    >
      <option value="">Use Case wählen…</option>
      {useCases.map((u) => (
        <option key={u.id} value={u.id}>
          {u.name}
        </option>
      ))}
    </select>
  )
}
