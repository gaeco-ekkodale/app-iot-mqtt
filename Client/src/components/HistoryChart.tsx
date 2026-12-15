// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useMemo, useState } from 'react'
import type { HistoryValue } from '../types'
import { numericSeries, unitLabel } from '../utils/format'

const W = 640
const H = 180
const PAD = { left: 48, right: 12, top: 12, bottom: 24 }

/**
 * History of one data point as an inline SVG line (a step line for booleans), no chart library: the module
 * is loaded into the host, every dependency counts. Hover shows the nearest value.
 */
export function HistoryChart({
  values,
  dataType,
  unit,
  from,
  to,
  compact = false,
}: {
  values: HistoryValue[]
  dataType: string
  unit: string | null
  from: Date
  to: Date
  compact?: boolean
}) {
  const series = useMemo(() => numericSeries(values), [values])
  const [hover, setHover] = useState<number | null>(null)
  const isBool = dataType === 'Boolean'
  const height = compact ? 60 : H
  const pad = compact ? { left: 2, right: 2, top: 4, bottom: 4 } : PAD

  if (series.length === 0) {
    return (
      <div className={`flex items-center justify-center text-xs text-gray-400 ${compact ? 'h-[60px]' : 'h-[180px]'}`}>
        {compact ? 'Noch kein Verlauf' : 'Im gewählten Zeitraum liegen keine Werte vor.'}
      </div>
    )
  }

  // The axis starts with the first value when the history is younger than the range (e.g. a new sensor),
  // otherwise a few minutes of data would be squeezed against the right edge.
  const t0 = Math.max(from.getTime(), series[0].t)
  const t1 = Math.max(to.getTime(), series[series.length - 1].t, t0 + 60_000)
  let min = isBool ? 0 : Math.min(...series.map((p) => p.v))
  let max = isBool ? 1 : Math.max(...series.map((p) => p.v))
  if (min === max) {
    min -= 1
    max += 1
  }
  const span = max - min
  min -= isBool ? 0.1 : span * 0.08
  max += isBool ? 0.1 : span * 0.08

  const x = (t: number) => pad.left + ((t - t0) / (t1 - t0)) * (W - pad.left - pad.right)
  const y = (v: number) => pad.top + (1 - (v - min) / (max - min)) * (height - pad.top - pad.bottom)

  let d = ''
  series.forEach((p, i) => {
    const px = x(p.t).toFixed(1)
    const py = y(p.v).toFixed(1)
    if (i === 0) d += `M${px},${py}`
    else if (isBool) d += `H${px}V${py}`
    else d += `L${px},${py}`
  })

  const u = unitLabel(unit)
  const fmt = (v: number) => (isBool ? (v >= 0.5 ? 'ja' : 'nein') : v.toLocaleString('de-DE', { maximumFractionDigits: 2 }))
  const time = (t: number) =>
    new Date(t).toLocaleString('de-DE', t1 - t0 > 86_400_000 ? { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' } : { hour: '2-digit', minute: '2-digit' })

  const onMove = (e: React.MouseEvent<SVGSVGElement>) => {
    const rect = e.currentTarget.getBoundingClientRect()
    const t = t0 + ((((e.clientX - rect.left) / rect.width) * W - pad.left) / (W - pad.left - pad.right)) * (t1 - t0)
    let best = 0
    for (let i = 1; i < series.length; i++) if (Math.abs(series[i].t - t) < Math.abs(series[best].t - t)) best = i
    setHover(best)
  }

  const h = hover !== null ? series[hover] : null
  return (
    <svg
      viewBox={`0 0 ${W} ${height}`}
      className="w-full"
      role="img"
      aria-label={`Verlauf, ${series.length} Werte von ${time(t0)} bis ${time(t1)}`}
      onMouseMove={compact ? undefined : onMove}
      onMouseLeave={() => setHover(null)}
    >
      {!compact && (
        <>
          <line x1={pad.left} x2={W - pad.right} y1={y(max)} y2={y(max)} stroke="#e5e7eb" />
          <line x1={pad.left} x2={W - pad.right} y1={height - pad.bottom} y2={height - pad.bottom} stroke="#d1d5db" />
          <text x={pad.left - 6} y={pad.top + 8} textAnchor="end" fontSize="10" fill="#6b7280">
            {fmt(Math.max(...series.map((p) => p.v)))}
          </text>
          <text x={pad.left - 6} y={height - pad.bottom} textAnchor="end" fontSize="10" fill="#6b7280">
            {fmt(Math.min(...series.map((p) => p.v)))}
          </text>
          <text x={pad.left} y={height - 6} fontSize="10" fill="#6b7280">
            {time(t0)}
          </text>
          <text x={W - pad.right} y={height - 6} textAnchor="end" fontSize="10" fill="#6b7280">
            {time(t1)}
          </text>
          {u && (
            <text x={4} y={pad.top + 8} fontSize="10" fill="#9ca3af">
              {u}
            </text>
          )}
        </>
      )}
      <defs>
        <linearGradient id={`fill-${compact ? 'c' : 'f'}`} x1="0" x2="0" y1="0" y2="1">
          <stop offset="0%" stopColor="#14b8a6" stopOpacity="0.28" />
          <stop offset="100%" stopColor="#14b8a6" stopOpacity="0.02" />
        </linearGradient>
      </defs>
      <path
        d={`${d}V${height - pad.bottom}H${x(series[0].t).toFixed(1)}Z`}
        fill={`url(#fill-${compact ? 'c' : 'f'})`}
        stroke="none"
      />
      <path d={d} fill="none" stroke="#0f766e" strokeWidth={compact ? 1.5 : 2} strokeLinejoin="round" />
      {h && (
        <g>
          <line x1={x(h.t)} x2={x(h.t)} y1={pad.top} y2={height - pad.bottom} stroke="#9ca3af" strokeDasharray="3 3" />
          <circle cx={x(h.t)} cy={y(h.v)} r={3.5} fill="#0f766e" />
          <text
            x={Math.min(x(h.t) + 6, W - 150)}
            y={pad.top + 12}
            fontSize="11"
            fill="#111827"
          >{`${fmt(h.v)}${u && !isBool ? ` ${u}` : ''} · ${new Date(h.t).toLocaleString('de-DE')}`}</text>
        </g>
      )}
    </svg>
  )
}
