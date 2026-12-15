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
import { getHistory } from '../api/iot'
import { StatusBadge } from '../shared/ui'
import type { DataPoint } from '../types'
import { dateTime, formatValue, metricLabel, relativeTime, shortTime, valueTone, type Tone } from '../utils/format'
import { HistoryChart } from './HistoryChart'

const TONE: Record<Tone, { bar: string; text: string; label: string }> = {
  good: { bar: 'bg-emerald-500', text: 'text-gray-900', label: 'im Komfortbereich' },
  warn: { bar: 'bg-amber-400', text: 'text-amber-700', label: 'erhöht' },
  bad: { bar: 'bg-red-500', text: 'text-red-700', label: 'außerhalb des Komfortbereichs' },
  neutral: { bar: 'bg-gray-200', text: 'text-gray-900', label: '' },
}

/** One data point: measured quantity, current value with its rating, status, time, a 6 h sparkline. Click opens the history. */
export function DataPointCard({ point, onOpen, selected }: { point: DataPoint; onOpen?: () => void; selected?: boolean }) {
  const history = useQuery({
    queryKey: ['history', point.id, '6h'],
    queryFn: () => getHistory(point.id, new Date(Date.now() - 6 * 3600_000)),
    refetchInterval: 30_000,
  })

  const tone = TONE[point.online ? valueTone(point.metricName, point.unit, point.lastNumber) : 'neutral']
  const offline = point.status === 'offline'

  return (
    <button
      type="button"
      onClick={onOpen}
      aria-pressed={selected}
      title="Verlauf anzeigen"
      className={`relative flex w-full flex-col overflow-hidden rounded-lg border bg-white p-3 pl-4 text-left shadow-sm transition hover:border-primary/60 ${selected ? 'border-primary ring-1 ring-primary' : 'border-gray-200'} ${point.online ? '' : 'opacity-75'}`}
    >
      <span className={`absolute inset-y-0 left-0 w-1 ${tone.bar}`} />
      <div className="flex items-start gap-2">
        <div className="min-w-0 flex-1">
          <div className="truncate text-sm font-medium text-gray-600" title={point.metricName}>
            {metricLabel(point.metricName)}
          </div>
          <div className={`mt-0.5 text-2xl font-semibold tabular-nums ${tone.text}`}>{formatValue(point.lastValue, point.dataType, point.unit)}</div>
          {tone.label && <div className={`text-xs ${tone === TONE.good ? 'text-emerald-700' : tone.text}`}>{tone.label}</div>}
        </div>
        <StatusBadge status={point.status} />
      </div>
      <div className="mt-1 text-xs text-gray-500" title={point.lastValueAt ? `Gemessen am ${dateTime(point.lastValueAt)}` : undefined}>
        {offline && point.offlineSince
          ? `offline seit ${shortTime(point.offlineSince)}`
          : point.lastValueAt
            ? `gemessen ${relativeTime(point.lastValueAt)}`
            : 'noch kein Wert'}
      </div>
      <div className="mt-2">
        {history.data && (
          <HistoryChart
            values={history.data.values}
            dataType={point.dataType}
            unit={point.unit}
            from={new Date(history.data.from)}
            to={new Date(history.data.to)}
            compact
          />
        )}
      </div>
    </button>
  )
}
