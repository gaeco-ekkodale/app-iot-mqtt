// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Fragment, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { getNodeDataPoints } from '../api/iot'
import { ApiError } from '../api/client'
import { ErrorBox, Spinner } from '../shared/ui'
import type { NodeDataPoints, Place } from '../types'
import { byDevice, count, placeLabel, placesBelow, sourceLabel } from '../utils/format'
import { DataPointCard } from './DataPointCard'
import { DataPointDetail } from './DataPointDetail'

async function load(nodeId: string): Promise<NodeDataPoints> {
  try {
    return await getNodeDataPoints(nodeId, true)
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return { node: null, ancestors: [], dataPoints: [] }
    throw e
  }
}

/** "der Sensoren in diesem Raum" etc., for the sentence under the heading. */
function scope(place: Place | null | undefined): string {
  switch (place?.kind) {
    case 'Sensor':
      return 'dieses Sensors'
    case 'Space':
      return 'der Sensoren in diesem Raum'
    case 'Storey':
      return 'der Sensoren in diesem Geschoss'
    case 'Building':
    case 'PortfolioBuilding':
      return 'der Sensoren und Zähler in diesem Gebäude'
    default:
      return 'an diesem Knoten'
  }
}

/** Places as a path from outside in; with onOpen each place opens its values. */
function PlaceTrail({ nearestFirst, onOpen }: { nearestFirst: Place[]; onOpen?: (place: Place) => void }) {
  const places = [...nearestFirst].reverse().filter((p) => p.kind)
  return (
    <>
      {places.map((p, i) => (
        <Fragment key={p.id}>
          {i > 0 && <span className="px-1 text-gray-400">›</span>}
          {onOpen ? (
            <button type="button" onClick={() => onOpen(p)} className="text-primary hover:underline" title={`Messwerte für ${placeLabel(p)} anzeigen`}>
              {placeLabel(p)}
            </button>
          ) : (
            <span>{placeLabel(p)}</span>
          )}
        </Fragment>
      ))}
    </>
  )
}

/**
 * The values at a node and below it (UC-12 5.1 step 7, A2): the place with its path, then a card per measured
 * quantity, grouped by sensor; a click on a card shows its history right below the group. Used by the viewer
 * "Messwerte" and by the app. With onOpenPlace the places in the paths can be opened (the app's drill-down).
 */
export function NodeValues({ nodeId, onOpenPlace }: { nodeId: string; onOpenPlace?: (place: Place) => void }) {
  const [selected, setSelected] = useState<string | null>(null)
  const data = useQuery({ queryKey: ['node', nodeId], queryFn: () => load(nodeId), refetchInterval: 15_000 })

  if (data.isLoading) return <Spinner label="Messwerte werden geladen…" />
  if (data.error) return <ErrorBox error={data.error} prefix="Die Messwerte konnten nicht geladen werden" />

  const node = data.data?.node ?? null
  const ancestors = data.data?.ancestors ?? []
  const points = data.data?.dataPoints ?? []

  // The viewer at a data point node: just that data point with its history.
  if (points.length === 1 && points[0].id === nodeId) {
    return (
      <div className="p-3">
        <DataPointDetail point={points[0]} />
      </div>
    )
  }

  const groups = byDevice(points)
  const online = points.filter((p) => p.status === 'online').length
  const offline = points.filter((p) => p.status === 'offline').length
  const current = points.find((p) => p.id === selected) ?? null

  return (
    <div className="space-y-4 p-3">
      <header className="space-y-1">
        {ancestors.some((p) => p.kind) && (
          <div className="flex flex-wrap items-center text-xs text-gray-500">
            <PlaceTrail nearestFirst={ancestors} onOpen={onOpenPlace} />
          </div>
        )}
        <h2 className="text-lg font-semibold text-gray-900">{node ? placeLabel(node) : 'Ausgewählter Knoten'}</h2>
        <p className="text-sm text-gray-600">
          Aktuelle Messwerte {scope(node)}, live aus der Gebäudeautomation. Eine Karte anklicken zeigt den Verlauf.
        </p>
        {points.length > 0 && (
          <p className="text-xs text-gray-500">
            {count(points.length, 'Messwert', 'Messwerte')} von {count(groups.length, 'Gerät', 'Geräten')} ·{' '}
            <span className="text-emerald-700">{online} online</span>
            {offline > 0 && <span className="text-red-700"> · {offline} offline</span>} · Stand{' '}
            {new Date(data.dataUpdatedAt).toLocaleTimeString('de-DE')}
          </p>
        )}
      </header>

      {points.length === 0 ? (
        <div className="rounded-lg border border-dashed border-gray-300 bg-white p-4 text-sm text-gray-600">
          <p className="font-medium text-gray-800">Hier sind noch keine Sensordaten verknüpft.</p>
          <p className="mt-1">
            Datenpunkte entstehen, sobald ein Gateway Messwerte meldet. Kennt das Gateway den Ort nicht, steht der Datenpunkt in der App
            IoT-MQTT unter „Zuordnung“ und lässt sich dort diesem Ort zuordnen.
          </p>
        </div>
      ) : (
        groups.map(([device, list]) => {
          const below = placesBelow(list[0], nodeId)
          return (
            <section key={device} aria-label={sourceLabel(list[0])} className="space-y-2">
              <div className="flex flex-wrap items-baseline gap-x-2 text-sm">
                <h3 className="font-semibold text-gray-800">{sourceLabel(list[0])}</h3>
                {below.length > 0 && (
                  <span className="flex flex-wrap items-center text-xs text-gray-500">
                    <span className="pr-1">in</span>
                    <PlaceTrail nearestFirst={below} onOpen={onOpenPlace} />
                  </span>
                )}
              </div>
              <div className="grid grid-cols-[repeat(auto-fill,minmax(11rem,1fr))] gap-2">
                {list.map((p) => (
                  <DataPointCard key={p.id} point={p} selected={p.id === selected} onOpen={() => setSelected(p.id === selected ? null : p.id)} />
                ))}
              </div>
              {current && list.includes(current) && <DataPointDetail point={current} />}
            </section>
          )
        })
      )}
    </div>
  )
}
