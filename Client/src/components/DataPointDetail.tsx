// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useState, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { getDataPoint, getHistory } from '../api/iot'
import { Disclosure, ErrorBox, Facts, Fields, Spinner, StatusBadge } from '../shared/ui'
import type { DataPoint } from '../types'
import { count, dateTime, formatValue, metricLabel, placeLabel, placePath, placesBelow, relativeTime, sourceLabel, unitLabel } from '../utils/format'
import { useAssignedUseCases, nameOfUseCase, notWrittenReason } from '../utils/useCases'
import { HistoryChart } from './HistoryChart'

const RANGES: [string, number, string][] = [
  ['1 h', 1, 'in der letzten Stunde'],
  ['6 h', 6, 'in den letzten 6 Stunden'],
  ['24 h', 24, 'in den letzten 24 Stunden'],
  ['7 Tage', 24 * 7, 'in den letzten 7 Tagen'],
]

/**
 * A data point with its history: measured quantity, sensor and place first, the current value and the
 * history in a selectable range; the Sparkplug address and the ids under "Technische Details".
 */
export function DataPointDetail({ point: given }: { point: DataPoint }) {
  const [hours, setHours] = useState(24)
  // The list of data points comes without the location of the target; the single data point brings it.
  const full = useQuery({
    queryKey: ['datapoint', given.id],
    queryFn: () => getDataPoint(given.id),
    enabled: !!given.target && given.location.length === 0,
  })
  const point = full.data && full.data.id === given.id ? { ...given, location: full.data.location } : given
  const history = useQuery({
    queryKey: ['history', point.id, hours],
    queryFn: () => getHistory(point.id, new Date(Date.now() - hours * 3600_000)),
    refetchInterval: 30_000,
  })
  const range = RANGES.find(([, h]) => h === hours)?.[2] ?? ''
  const useCases = useAssignedUseCases()

  return (
    <section className="rounded-lg border border-gray-200 bg-white shadow-sm" aria-label={`Verlauf ${metricLabel(point.metricName)}`}>
      <header className="flex flex-wrap items-start gap-2 border-b border-gray-100 px-4 py-3">
        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-2">
            <h3 className="text-base font-semibold text-gray-900">{metricLabel(point.metricName)}</h3>
            <StatusBadge status={point.status} />
          </div>
          <div className="text-xs text-gray-500 [overflow-wrap:anywhere]">
            {[sourceLabel(point), point.target ? placePath(placesBelow(point, '')) : 'noch keinem Ort zugeordnet'].filter(Boolean).join(' · ')}
          </div>
        </div>
        <div className="flex gap-1 text-xs" role="group" aria-label="Zeitraum">
          {RANGES.map(([label, h]) => (
            <button
              key={label}
              type="button"
              onClick={() => setHours(h)}
              aria-pressed={hours === h}
              className={`rounded px-2 py-1 font-medium ${hours === h ? 'bg-primary/10 text-primary' : 'text-gray-600 hover:bg-gray-100'}`}
            >
              {label}
            </button>
          ))}
        </div>
      </header>
      <div className="space-y-4 p-4">
        <div className="flex flex-wrap items-baseline gap-x-3 gap-y-1">
          <span className="text-3xl font-semibold tabular-nums">{formatValue(point.lastValue, point.dataType, point.unit)}</span>
          <span className="text-sm text-gray-500">
            {point.status === 'offline' && point.offlineSince
              ? `offline seit ${dateTime(point.offlineSince)}, letzter Wert ${relativeTime(point.lastValueAt)}`
              : point.lastValueAt
                ? `gemessen am ${dateTime(point.lastValueAt)} (${relativeTime(point.lastValueAt)})`
                : 'noch kein Wert'}
          </span>
        </div>
        {history.isLoading ? (
          <Spinner label="Verlauf wird geladen…" />
        ) : history.error ? (
          <ErrorBox error={history.error} prefix="Der Verlauf konnte nicht geladen werden" />
        ) : history.data ? (
          <>
            <HistoryChart
              values={history.data.values}
              dataType={point.dataType}
              unit={point.unit}
              from={new Date(history.data.from)}
              to={new Date(history.data.to)}
            />
            <p className="text-xs text-gray-500">
              {count(history.data.values.length, 'Messwert', 'Messwerte')} {range}. Den Verlauf speichert die App, im Gebäudegraph steht der
              letzte Wert mit Zeitstempel.
            </p>
          </>
        ) : null}
        <Facts
          items={[
            ['Zugeordnet zu', point.target ? placeLabel(point.target) : 'nicht zugeordnet'],
            [
              'Zuordnung',
              !point.target
                ? 'offen'
                : point.linkedByOtherSource
                  ? 'aus einer anderen Quelle, z. B. dem Instance Service; dort lösbar, nicht in dieser App'
                  : point.manuallyAssigned
                    ? 'von Hand in der App'
                    : 'automatisch vom Gateway',
            ],
            ['Im Gebäudegraph', point.confirmedAt ? `seit ${dateTime(point.confirmedAt)}` : 'noch nicht bestätigt'],
            [
              'Use Case',
              notWrittenReason(point) ? (
                <span className="text-amber-700">{notWrittenReason(point)}</span>
              ) : (
                nameOfUseCase(point.useCaseId, useCases.data?.useCases)
              ),
            ],
          ]}
        />
        <Disclosure summary="Technische Details">
          <Fields
            rows={[
              ['Sparkplug-Adresse', <span className="font-mono text-xs">{`spBv1.0/${point.groupId}/…/${point.edgeNodeId}${point.deviceId ? `/${point.deviceId}` : ''}`}</span>],
              ['Gruppe / Edge Node / Gerät', `${point.groupId} / ${point.edgeNodeId} / ${point.deviceId || '(Edge Node selbst)'}`],
              ['Metrik', `${point.metricName} (${point.dataType}${point.unit ? `, ${unitLabel(point.unit)}` : ''})`],
              [
                'Verknüpfung',
                point.target
                  ? `mont:isAbout → ${placeLabel(point.target)}${point.linkedByOtherSource ? ' (andere Quelle)' : point.manuallyAssigned ? ' (manuell)' : ' (über gaecoNodeId)'}`
                  : 'keine',
              ],
              ...(point.requestedTargetId && point.requestedTargetId !== point.targetId
                ? ([['Vom Gateway genanntes Ziel', <span className="font-mono text-xs">{point.requestedTargetId}</span>]] as [string, ReactNode][])
                : []),
              ['Datenpunkt (mont:IotDataPoint)', <span className="font-mono text-xs">{point.id}</span>],
              ['Im Graph bestätigt', point.confirmedAt ? dateTime(point.confirmedAt) : 'noch nicht'],
            ]}
          />
        </Disclosure>
      </div>
    </section>
  )
}
