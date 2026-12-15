// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { searchTargets } from '../api/iot'
import { ErrorBox, Spinner } from '../shared/ui'
import type { Place } from '../types'
import { kindLabel, placeLabel, placeQuery, rankPlaces } from '../utils/format'

/**
 * Search for a place of the building graph. The service offers only sensors, spaces, storeys and buildings
 * (UC-12 PBI 10021), so nothing else can be picked; with useCaseId only those of that use case. Picking only
 * reports the place; what follows (show its values, assign a data point) is up to the caller.
 */
export function TargetPicker({
  onPick,
  disabled,
  selectedId,
  useCaseId,
  placeholder = 'Gebäude, Geschoss, Raum oder Sensor suchen, z. B. „Raum 7“',
}: {
  onPick: (target: Place) => void
  disabled?: boolean
  selectedId?: string | null
  useCaseId?: string | null
  placeholder?: string
}) {
  const [query, setQuery] = useState('')
  const [debounced, setDebounced] = useState('')

  useEffect(() => {
    const t = setTimeout(() => setDebounced(query.trim()), 300)
    return () => clearTimeout(t)
  }, [query])

  // "Raum 7" searches "7" among the spaces. A text search asks for more hits, as the service also matches
  // ids ("7" is in many) and the ranking here drops those.
  const { search, text, kinds } = placeQuery(debounced)
  const hits = useQuery({ queryKey: ['targets', search, useCaseId ?? null], queryFn: () => searchTargets(search, search ? 200 : 50, useCaseId) })
  const places = rankPlaces(hits.data ?? [], text, kinds).slice(0, 50)

  return (
    <div className="space-y-2">
      <input
        type="search"
        value={query}
        onChange={(e) => setQuery(e.target.value)}
        placeholder={placeholder}
        className="w-full rounded-md border border-gray-300 bg-white px-2.5 py-1.5 text-sm"
        aria-label="Ort im Gebäudegraph suchen"
      />
      {hits.isLoading ? (
        <Spinner label="Orte werden gesucht…" />
      ) : hits.error ? (
        <ErrorBox error={hits.error} prefix="Die Suche ist fehlgeschlagen" />
      ) : (
        <ul className="max-h-72 divide-y divide-gray-100 overflow-y-auto rounded-md border border-gray-200 bg-white" aria-label="Gefundene Orte">
          {places.map((t) => (
            <li key={t.id}>
              <button
                type="button"
                disabled={disabled}
                onClick={() => onPick(t)}
                aria-pressed={t.id === selectedId}
                className={`flex w-full items-center gap-2 px-3 py-1.5 text-left text-sm hover:bg-primary/5 disabled:opacity-50 ${t.id === selectedId ? 'bg-primary/10 font-medium' : ''}`}
              >
                <span className="flex-1 truncate">{t.name || placeLabel(t)}</span>
                <span className="shrink-0 rounded bg-gray-100 px-1.5 py-0.5 text-xs text-gray-600">{kindLabel(t)}</span>
              </button>
            </li>
          ))}
          {places.length === 0 && (
            <li className="px-3 py-2 text-sm text-gray-500">
              Kein passender Ort. Gesucht wird im Namen; „Raum 7“ sucht nur unter den Räumen, „Räume“ zeigt alle Räume.
            </li>
          )}
        </ul>
      )}
    </div>
  )
}
