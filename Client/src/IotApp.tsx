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
import { Route, Routes, useSearchParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { assignDataPoint, getDataPoints, getDevices, getStatus, waitForBatch } from './api/iot'
import { DataPointDetail } from './components/DataPointDetail'
import { NodeValues } from './components/NodeValues'
import { TargetPicker } from './components/TargetPicker'
import { UseCasePicker } from './components/UseCasePicker'
import { IotProgressSnackbar } from './features/progress/IotProgressSnackbar'
import { notify } from './features/progress/progressBoard'
import { PluginShell } from './shared/PluginShell'
import { Button, Disclosure, ErrorBox, Facts, Fields, Hint, Intro, Section, Spinner, StatusBadge } from './shared/ui'
import type { DataPoint, Place } from './types'
import type { PluginProps, Selection } from './types/plugin'
import { assignErrorText } from './utils/errors'
import { count, dateTime, formatValue, matchesQuery, metricLabel, placeLabel, relativeTime, sourceLabel } from './utils/format'
import { presetUseCase, useAssignedUseCases, nameOfUseCase, notWrittenReason } from './utils/useCases'
import './index.css'

type View = 'values' | 'datapoints' | 'assign' | 'devices' | 'status'

const DATA_POINT = 'https://gaeco.ekkodale.com/ontology/mont#IotDataPoint'

type Select = (selection: Selection | null, options?: { showViewers?: boolean }) => void

/** The host's selection of a data point. */
const pointSelection = (p: DataPoint): Selection => ({ nodeId: p.id, classification: DATA_POINT, useCaseId: p.useCaseId || undefined })

const VIEWS: [View, string][] = [
  ['values', 'Messwerte'],
  ['datapoints', 'Datenpunkte'],
  ['assign', 'Zuordnung'],
  ['devices', 'Geräte'],
  ['status', 'Systemstatus'],
]

/**
 * Menu entry "IoT-MQTT" - exposed via module federation as ./IotApp, mounted by the host under /iotmqtt.
 * Messwerte (start): pick a building, storey, space or sensor and see its values. Datenpunkte: every data
 * point with value and status. Zuordnung: data points without target are linked to a place (UC-12 A1).
 * Geräte and Systemstatus for the technical view. The view is kept in the query; the selected data point is
 * the host's selection, so the viewers next to the app follow it. A sensor, space, storey or building the
 * host selects (e.g. from a link ?node=<id>) is shown under Messwerte.
 */
function IotPage({ selection, select }: { selection: Selection | null; select?: Select }) {
  const [params, setParams] = useSearchParams()
  const requested = params.get('view') as View | null
  const view: View = VIEWS.some(([v]) => v === requested) ? requested! : 'values'
  const [point, setPoint] = useState<string | null>(null)
  const node = selection && selection.classification !== DATA_POINT ? selection.nodeId : null
  const selectedPoint = selection?.classification === DATA_POINT ? selection.nodeId : point

  // The place under "Messwerte": picked in the app, else the host's selection. A new selection of the host
  // (a link, the graph) replaces what was picked in the app.
  const [picked, setPicked] = useState<string | null>(null)
  const [hostNode, setHostNode] = useState(node)
  if (node !== hostNode) {
    setHostNode(node)
    if (node) setPicked(null)
  }
  const place = picked ?? node

  const status = useQuery({ queryKey: ['status'], queryFn: getStatus, refetchInterval: 15_000 })
  const unassigned = status.data ? status.data.dataPoints - status.data.assigned : 0

  const update = (next: Record<string, string | null>) => {
    const p = new URLSearchParams(params)
    for (const [key, value] of Object.entries(next)) {
      if (value) p.set(key, value)
      else p.delete(key)
    }
    setParams(p, { replace: true })
  }
  const show = (v: View) => update({ view: v === 'values' ? null : v })

  const choosePoint = (p: DataPoint | null) => {
    setPoint(p?.id ?? null)
    select?.(p ? pointSelection(p) : null)
  }
  const openPlace = (p: Place) => {
    setPicked(p.id)
    show('values')
  }
  const closePlace = () => {
    setPicked(null)
    if (node) select?.(null)
  }

  return (
    <>
      <header className="flex flex-wrap items-center gap-x-4 gap-y-2 border-b border-gray-200 bg-white px-4 py-2.5">
        <div className="min-w-0">
          <h1 className="text-base font-semibold text-gray-900">IoT-MQTT</h1>
          <p className="text-xs text-gray-500">Live-Sensordaten im Gebäudegraph</p>
        </div>
        <nav className="flex flex-wrap gap-1 text-sm" aria-label="Ansichten">
          {VIEWS.map(([key, label]) => (
            <button
              key={key}
              type="button"
              onClick={() => show(key)}
              aria-current={view === key ? 'page' : undefined}
              className={`inline-flex items-center gap-1.5 rounded-md px-2.5 py-1 font-medium ${view === key ? 'bg-primary/10 text-primary' : 'text-gray-600 hover:bg-gray-100'}`}
            >
              {label}
              {key === 'assign' && unassigned > 0 && (
                <span className="rounded-full bg-amber-100 px-1.5 text-[11px] font-semibold text-amber-800" title={`${unassigned} nicht zugeordnet`}>
                  {unassigned}
                </span>
              )}
            </button>
          ))}
        </nav>
        <ConnectionBadge />
      </header>
      <main className="min-h-0 flex-1 overflow-y-auto">
        {view === 'datapoints' ? (
          <DataPointsView selected={selectedPoint} onSelect={choosePoint} onOpenPlace={openPlace} />
        ) : view === 'assign' ? (
          <AssignView select={select} onOpenPlace={openPlace} />
        ) : view === 'devices' ? (
          <DevicesView />
        ) : view === 'status' ? (
          <StatusView />
        ) : (
          <ValuesView place={place} onOpen={openPlace} onClose={closePlace} />
        )}
      </main>
    </>
  )
}

/** Whether values come in, in a few words; the technical state is under Systemstatus. */
function ConnectionBadge() {
  const status = useQuery({ queryKey: ['status'], queryFn: getStatus, refetchInterval: 15_000 })
  if (!status.data) return null
  const s = status.data
  return (
    <span className="text-xs text-gray-600 sm:ml-auto" title={s.mqttConnected ? 'MQTT-Broker verbunden' : s.mqttError ?? 'MQTT-Broker getrennt'}>
      <span className={`mr-1.5 inline-block h-2 w-2 rounded-full ${s.mqttConnected ? 'bg-emerald-500' : 'bg-red-500'}`} />
      {s.mqttConnected
        ? `Live verbunden · ${s.online} von ${count(s.dataPoints, 'Datenpunkt', 'Datenpunkten')} online`
        : 'Keine Verbindung zur Gebäudeautomation'}
    </span>
  )
}

/** Start: pick a place, see the values of its sensors; places in the paths open their own values. */
function ValuesView({ place, onOpen, onClose }: { place: string | null; onOpen: (place: Place) => void; onClose: () => void }) {
  if (place) {
    return (
      <div className="mx-auto max-w-6xl space-y-3 p-4">
        <Button onClick={onClose}>‹ Anderen Ort wählen</Button>
        <div className="rounded-lg border border-gray-200 bg-white shadow-sm">
          <NodeValues key={place} nodeId={place} onOpenPlace={onOpen} />
        </div>
      </div>
    )
  }
  return (
    <div className="mx-auto max-w-3xl space-y-3 p-4">
      <h2 className="text-lg font-semibold text-gray-900">Messwerte am Ort ansehen</h2>
      <Intro>
        Gateways der Gebäudeautomation melden ihre Messwerte live an gaeco. Die App legt je Messgröße einen Datenpunkt an und verknüpft ihn
        mit Sensor, Raum, Geschoss oder Gebäude im Gebäudegraph. Wählen Sie einen Ort, um aktuelle Werte und Verlauf zu sehen.
      </Intro>
      <TargetPicker onPick={onOpen} />
    </div>
  )
}

const STATUS_FILTER: [string, string][] = [
  ['', 'Alle Status'],
  ['online', 'online'],
  ['offline', 'offline'],
  ['not assigned', 'nicht zugeordnet'],
]

function DataPointsView({
  selected,
  onSelect,
  onOpenPlace,
}: {
  selected: string | null
  onSelect: (point: DataPoint | null) => void
  onOpenPlace: (place: Place) => void
}) {
  const [status, setStatus] = useState('')
  const [query, setQuery] = useState('')

  const points = useQuery({
    queryKey: ['datapoints', status, ''],
    queryFn: () => getDataPoints(status || undefined),
    refetchInterval: 15_000,
  })
  // Filtered here, so the German names and the places are found too (the service searches the Sparkplug names).
  const shown = useMemo(() => (points.data ?? []).filter((p) => matchesQuery(p, query)), [points.data, query])
  const current = points.data?.find((p) => p.id === selected)

  return (
    <div className="flex min-h-full flex-col md:h-full md:min-h-0 md:flex-row">
      <aside className="flex max-h-[50vh] w-full shrink-0 flex-col border-b border-gray-200 bg-white md:max-h-none md:w-[28rem] md:border-b-0 md:border-r">
        <div className="space-y-2 border-b border-gray-100 p-3">
          <p className="text-xs text-gray-500">
            Je Messgröße eines Geräts ein Datenpunkt, mit letztem Wert und Status. „Nicht zugeordnet“ heißt: noch ohne Ort im Gebäudegraph.
          </p>
          <div className="flex gap-2">
            <input
              type="search"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              placeholder="Messgröße, Ort oder Gerät suchen…"
              className="min-w-0 flex-1 rounded-md border border-gray-300 px-2.5 py-1.5 text-sm"
              aria-label="Datenpunkte suchen"
            />
            <select value={status} onChange={(e) => setStatus(e.target.value)} className="rounded-md border border-gray-300 px-2 text-sm" aria-label="Status">
              {STATUS_FILTER.map(([value, label]) => (
                <option key={value} value={value}>
                  {label}
                </option>
              ))}
            </select>
          </div>
        </div>
        <div className="min-h-0 flex-1 overflow-y-auto">
          {points.isLoading ? (
            <Spinner label="Datenpunkte werden geladen…" />
          ) : points.error ? (
            <ErrorBox error={points.error} prefix="Die Datenpunkte konnten nicht geladen werden" />
          ) : points.data?.length === 0 && !status ? (
            <Hint>
              Noch keine Datenpunkte. Sie entstehen automatisch, sobald ein Gateway seine Messgrößen meldet – in der Demo der mitgelieferte
              Simulator.
            </Hint>
          ) : shown.length === 0 ? (
            <Hint>Kein Datenpunkt passt zu Suche und Filter.</Hint>
          ) : (
            <table className="w-full text-sm">
              <thead className="sticky top-0 bg-gray-50 text-left text-xs text-gray-500">
                <tr>
                  <th className="px-3 py-1.5 font-medium">Messgröße · Ort</th>
                  <th className="px-3 py-1.5 text-right font-medium">Wert</th>
                  <th className="px-3 py-1.5 font-medium">Status</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-100">
                {shown.map((p) => (
                  <tr
                    key={p.id}
                    onClick={() => onSelect(p.id === selected ? null : p)}
                    aria-selected={p.id === selected}
                    title={`${p.groupId}/${p.edgeNodeId}/${p.deviceId} · ${p.metricName}`}
                    className={`cursor-pointer hover:bg-primary/5 ${p.id === selected ? 'bg-primary/5' : ''}`}
                  >
                    <td className="px-3 py-1.5">
                      <div className="font-medium text-gray-900">{metricLabel(p.metricName)}</div>
                      <div className={`text-xs ${p.target ? 'text-gray-500' : 'text-amber-700'}`}>
                        {p.target ? placeLabel(p.target) : `${sourceLabel(p)} · noch ohne Ort`}
                      </div>
                      {!p.useCaseAssigned && <div className="text-xs text-amber-700">nicht im Gebäudegraph: kein zugewiesener Use Case</div>}
                    </td>
                    <td className="px-3 py-1.5 text-right tabular-nums">
                      <div>{formatValue(p.lastValue, p.dataType, p.unit)}</div>
                      <div className="text-xs text-gray-400">{relativeTime(p.lastValueAt)}</div>
                    </td>
                    <td className="px-3 py-1.5">
                      <StatusBadge status={p.status} />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      </aside>
      <section className="min-w-0 flex-1 p-4 md:overflow-y-auto">
        {current ? (
          <div className="space-y-4">
            <DataPointDetail point={current} />
            {current.targetId && (
              <div className="rounded-lg border border-gray-200 bg-white shadow-sm">
                <NodeValues nodeId={current.targetId} onOpenPlace={onOpenPlace} />
              </div>
            )}
          </div>
        ) : (
          <div className="flex h-full min-h-32 items-center justify-center text-center text-sm text-gray-500">
            Einen Datenpunkt wählen, um Wert, Verlauf und Ort zu sehen.
          </div>
        )}
      </section>
    </div>
  )
}

/** The outcome of the last assignment, shown under the form until the next one. */
type Outcome = { pointId: string; what: string; place: Place | null; state: 'pending' | 'applied' | 'saved' }

/**
 * UC-12 A1 / PBI 10021: data points without target, assigned to a sensor, space, storey or building. The use case
 * the data point is written to is chosen among those assigned to the app; with only one it is taken as it is.
 */
function AssignView({ select, onOpenPlace }: { select?: Select; onOpenPlace: (place: Place) => void }) {
  const queryClient = useQueryClient()
  const [showAll, setShowAll] = useState(false)
  const [selected, setSelected] = useState<DataPoint | null>(null)
  const [target, setTarget] = useState<Place | null>(null)
  const [confirming, setConfirming] = useState(false)
  const [outcome, setOutcome] = useState<Outcome | null>(null)
  const [useCaseChoice, setUseCaseChoice] = useState<string | null>(null)
  const [check, setCheck] = useState<string | null>(null)
  // By default the data points without place, or not written for want of an assigned use case.
  const points = useQuery({
    queryKey: ['datapoints', showAll ? '' : 'needs attention', ''],
    queryFn: () => getDataPoints(showAll ? undefined : 'needs attention'),
    refetchInterval: 15_000,
  })
  const useCases = useAssignedUseCases()
  const assigned = useMemo(() => useCases.data?.useCases ?? [], [useCases.data])
  const writeUseCase = useCaseChoice ?? (selected ? presetUseCase(selected, assigned) : null)
  const assign = useMutation({
    mutationFn: ({ id, place, useCaseId }: { id: string; place: Place | null; useCaseId: string }) =>
      assignDataPoint(id, place?.id ?? null, useCaseId),
    // A refused use case: the assignment may have changed meanwhile.
    onError: () => void queryClient.invalidateQueries({ queryKey: ['usecases'] }),
    onSuccess: ({ dataPoint, batchId }, { place }) => {
      setSelected(dataPoint)
      setTarget(null)
      setConfirming(false)
      setUseCaseChoice(null)
      select?.(pointSelection(dataPoint))
      void queryClient.invalidateQueries({ queryKey: ['datapoints'] })
      void queryClient.invalidateQueries({ queryKey: ['status'] })
      const what = metricLabel(dataPoint.metricName)
      const done = place ? `${what} ist jetzt mit ${placeLabel(place)} im Gebäudegraph verknüpft.` : `Die Verknüpfung von ${what} ist gelöst.`
      if (!batchId) {
        // The graph had this assignment already.
        setOutcome({ pointId: dataPoint.id, what, place, state: 'applied' })
        return
      }
      setOutcome({ pointId: dataPoint.id, what, place, state: 'pending' })
      // The event router applies the batch shortly; the viewer shows it from then on.
      void waitForBatch(batchId).then((applied) => {
        void queryClient.invalidateQueries({ queryKey: ['node'] })
        setOutcome((o) => (o?.pointId === dataPoint.id ? { ...o, state: applied ? 'applied' : 'saved' } : o))
        if (applied) notify({ severity: 'success', title: done })
      }, () => setOutcome((o) => (o?.pointId === dataPoint.id ? { ...o, state: 'saved' } : o)))
    },
  })

  /** Checks the use case against the assigned ones before anything is sent. */
  const send = (place: Place | null) => {
    if (!selected) return
    if (!useCases.data?.listed) return setCheck('Die Use Cases der App werden noch gelesen. Bitte gleich noch einmal versuchen.')
    if (!writeUseCase) return setCheck('Bitte zuerst den Use Case wählen, in den der Datenpunkt geschrieben wird.')
    if (!assigned.some((u) => u.id === writeUseCase))
      return setCheck('Der gewählte Use Case ist der App nicht (mehr) zugewiesen. Bitte einen anderen wählen.')
    setCheck(null)
    assign.mutate({ id: selected.id, place, useCaseId: writeUseCase })
  }

  const pick = (p: DataPoint) => {
    setSelected(p)
    setTarget(null)
    setConfirming(false)
    setUseCaseChoice(null)
    setCheck(null)
    assign.reset()
    if (outcome?.pointId !== p.id) setOutcome(null)
    select?.(pointSelection(p))
  }

  return (
    <div className="grid grid-cols-1 items-start gap-4 p-4 md:grid-cols-2">
      <Section
        title={showAll ? 'Alle Datenpunkte' : 'Nicht zugeordnete Datenpunkte'}
        intro={
          showAll
            ? 'Auch schon zugeordnete Datenpunkte, um sie einem anderen Ort oder Use Case zuzuordnen.'
            : 'Das Gateway liefert für diese Datenpunkte keinen bekannten Ort, oder ihnen fehlt ein zugewiesener Use Case. Die Werte werden trotzdem gespeichert.'
        }
        actions={
          <label className="flex items-center gap-1 text-xs text-gray-600">
            <input type="checkbox" checked={showAll} onChange={(e) => setShowAll(e.target.checked)} />
            auch zugeordnete zeigen
          </label>
        }
      >
        {points.isLoading ? (
          <Spinner label="Datenpunkte werden geladen…" />
        ) : points.error ? (
          <ErrorBox error={points.error} prefix="Die Datenpunkte konnten nicht geladen werden" />
        ) : points.data?.length === 0 ? (
          <p className="text-sm text-gray-600">
            <span className="font-medium text-emerald-700">✓ Alle Datenpunkte sind einem Ort zugeordnet.</span> Neue Datenpunkte ohne bekannten Ort
            erscheinen hier automatisch.
          </p>
        ) : (
          <ul className="-mx-2 divide-y divide-gray-100">
            {points.data?.map((p) => (
              <li key={p.id}>
                <button
                  type="button"
                  onClick={() => pick(p)}
                  aria-pressed={selected?.id === p.id}
                  className={`flex w-full items-center gap-2 rounded-md px-2 py-1.5 text-left text-sm hover:bg-primary/5 ${selected?.id === p.id ? 'bg-primary/10' : ''}`}
                >
                  <span className="min-w-0 flex-1">
                    <span className="font-medium text-gray-900">{metricLabel(p.metricName)}</span>{' '}
                    <span className="tabular-nums text-gray-600">{formatValue(p.lastValue, p.dataType, p.unit)}</span>
                    <span className="block truncate text-xs text-gray-500">{p.target ? `${sourceLabel(p)} · ${placeLabel(p.target)}` : sourceLabel(p)}</span>
                    {p.requestedTargetId && !p.targetId && (
                      <span className="block text-xs text-amber-700">Das Gateway nennt einen Ort, den es im Gebäudegraph nicht gibt.</span>
                    )}
                    {!p.useCaseAssigned && <span className="block text-xs text-amber-700">{notWrittenReason(p)}</span>}
                  </span>
                  <StatusBadge status={p.status} />
                </button>
              </li>
            ))}
          </ul>
        )}
      </Section>

      <Section title="Ort zuordnen" intro="Verknüpft den Datenpunkt im Gebäudegraph mit Sensor, Raum, Geschoss oder Gebäude.">
        {!selected ? (
          <p className="text-sm text-gray-500">Links einen Datenpunkt wählen.</p>
        ) : (
          <div className="space-y-4">
            <Facts
              items={[
                ['Datenpunkt', metricLabel(selected.metricName)],
                ['Letzter Wert', `${formatValue(selected.lastValue, selected.dataType, selected.unit)} · ${relativeTime(selected.lastValueAt)}`],
                ['Gerät', selected.deviceId || `Gateway ${selected.edgeNodeId}`],
                ['Derzeit', selected.target ? placeLabel(selected.target) : 'nicht zugeordnet'],
                ['Use Case', selected.useCaseId ? nameOfUseCase(selected.useCaseId, assigned) : 'noch keiner'],
              ]}
            />

            <div className="space-y-2">
              <h3 className="text-sm font-medium text-gray-800">Use Case</h3>
              {useCases.isLoading ? (
                <Spinner label="Use Cases werden geladen…" />
              ) : useCases.error ? (
                <ErrorBox error={useCases.error} prefix="Die Use Cases konnten nicht geladen werden" />
              ) : assigned.length === 0 ? (
                <p className="text-sm text-amber-800">
                  {useCases.data?.listed
                    ? 'Der App ist kein Use Case zugewiesen. Ein Administrator weist ihn in PlatformConfig zu.'
                    : 'Die Use Cases der App werden noch gelesen…'}
                </p>
              ) : (
                <UseCasePicker
                  useCases={assigned}
                  value={writeUseCase}
                  disabled={assign.isPending}
                  onChange={(id) => {
                    setUseCaseChoice(id)
                    setTarget(null)
                    setConfirming(false)
                    setCheck(null)
                  }}
                />
              )}
              {notWrittenReason(selected) && <p className="text-xs text-amber-700">{notWrittenReason(selected)}</p>}
            </div>

            <div className="space-y-2">
              <h3 className="text-sm font-medium text-gray-800">Ort im Gebäudegraph wählen</h3>
              {writeUseCase ? (
                <TargetPicker
                  selectedId={target?.id}
                  useCaseId={writeUseCase}
                  disabled={assign.isPending}
                  onPick={(t) => {
                    setTarget(t)
                    setConfirming(false)
                  }}
                />
              ) : (
                <p className="text-sm text-gray-500">Erst einen Use Case wählen.</p>
              )}
            </div>

            <div className="flex flex-wrap gap-2">
              <Button variant="contained" disabled={!target || assign.isPending} onClick={() => target && send(target)}>
                {assign.isPending && target ? 'Wird verknüpft…' : target ? `Mit ${placeLabel(target)} verknüpfen` : 'Erst einen Ort wählen'}
              </Button>
              {selected.targetId && !confirming && (
                <Button disabled={assign.isPending} onClick={() => setConfirming(true)}>
                  Zuordnung lösen…
                </Button>
              )}
            </div>

            {confirming && selected.target && (
              <div
                className="flex flex-wrap items-center gap-2 rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-sm text-amber-900"
                role="alertdialog"
                aria-label="Zuordnung lösen"
                aria-describedby="unassign-text"
                onKeyDown={(e) => {
                  if (e.key === 'Escape' && !assign.isPending) setConfirming(false)
                }}
              >
                <span id="unassign-text" className="min-w-0 flex-1">
                  Verknüpfung mit {placeLabel(selected.target)} lösen? Der Datenpunkt ist danach „nicht zugeordnet“, seine Werte werden weiter
                  gespeichert.
                </span>
                <Button autoFocus disabled={assign.isPending} onClick={() => setConfirming(false)}>
                  Abbrechen
                </Button>
                <Button variant="contained" disabled={assign.isPending} onClick={() => send(null)}>
                  {assign.isPending ? 'Wird gelöst…' : 'Lösen'}
                </Button>
              </div>
            )}

            {check && <ErrorBox error={null} text={{ message: check }} />}
            {assign.error && <ErrorBox error={assign.error} text={assignErrorText(assign.error)} />}

            {outcome?.pointId === selected.id && <OutcomeBox outcome={outcome} onOpenPlace={onOpenPlace} />}
          </div>
        )}
      </Section>
    </div>
  )
}

function OutcomeBox({ outcome, onOpenPlace }: { outcome: Outcome; onOpenPlace: (place: Place) => void }) {
  const { what, place, state } = outcome
  if (state === 'pending') {
    return (
      <div className="flex items-center gap-2 rounded-md border border-gray-200 bg-gray-50 px-3 py-2 text-sm text-gray-700" role="status">
        <span className="h-4 w-4 shrink-0 animate-spin rounded-full border-2 border-gray-300 border-t-primary" />
        Gespeichert. Der Gebäudegraph übernimmt die Änderung …
      </div>
    )
  }
  if (state === 'saved') {
    return (
      <div className="rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-sm text-amber-900" role="status">
        Gespeichert. Der Gebäudegraph hat die Änderung noch nicht bestätigt; sie erscheint, sobald er sie übernommen hat.
      </div>
    )
  }
  return (
    <div className="flex flex-wrap items-center gap-2 rounded-md border border-emerald-200 bg-emerald-50 px-3 py-2 text-sm text-emerald-900" role="status">
      <span className="min-w-0 flex-1">
        {place ? (
          <>
            ✓ <strong>{what}</strong> ist jetzt mit <strong>{placeLabel(place)}</strong> im Gebäudegraph verknüpft.
          </>
        ) : (
          <>✓ Die Verknüpfung von {what} ist gelöst. Der Datenpunkt ist jetzt „nicht zugeordnet“.</>
        )}
      </span>
      {place && <Button onClick={() => onOpenPlace(place)}>Messwerte von {placeLabel(place)} ansehen</Button>}
    </div>
  )
}

function DevicesView() {
  const devices = useQuery({ queryKey: ['devices'], queryFn: getDevices, refetchInterval: 15_000 })
  return (
    <div className="space-y-3 p-4">
      <Intro>Die Geräte, die über die Gateways Messwerte liefern, mit ihren Datenpunkten. Ein Gerät ist offline, wenn das Gateway es abmeldet.</Intro>
      {devices.isLoading ? (
        <Spinner label="Geräte werden geladen…" />
      ) : devices.error ? (
        <ErrorBox error={devices.error} prefix="Die Geräte konnten nicht geladen werden" />
      ) : devices.data?.length === 0 ? (
        <Hint>Noch kein Gerät gemeldet.</Hint>
      ) : (
        <div className="overflow-x-auto rounded-lg bg-white shadow-sm">
          <table className="w-full text-sm">
            <thead className="bg-gray-50 text-left text-xs text-gray-500">
              <tr>
                <th className="px-3 py-2 font-medium">Gerät</th>
                <th className="px-3 py-2 font-medium">Gateway</th>
                <th className="px-3 py-2 font-medium">Gruppe</th>
                <th className="px-3 py-2 font-medium">Status</th>
                <th className="px-3 py-2 text-right font-medium">Datenpunkte</th>
                <th className="px-3 py-2 text-right font-medium">davon zugeordnet</th>
                <th className="px-3 py-2 font-medium">Letzter Wert</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-gray-100">
              {devices.data?.map((d) => (
                <tr key={`${d.groupId}/${d.edgeNodeId}/${d.deviceId}`}>
                  <td className="px-3 py-1.5 font-mono text-xs">{d.deviceId || '(Gateway selbst)'}</td>
                  <td className="px-3 py-1.5 font-mono text-xs">{d.edgeNodeId}</td>
                  <td className="px-3 py-1.5 font-mono text-xs">{d.groupId}</td>
                  <td className="px-3 py-1.5">
                    <StatusBadge status={d.online ? 'online' : 'offline'} />
                  </td>
                  <td className="px-3 py-1.5 text-right">{d.dataPoints}</td>
                  <td className={`px-3 py-1.5 text-right ${d.assigned < d.dataPoints ? 'text-amber-700' : ''}`}>{d.assigned}</td>
                  <td className="px-3 py-1.5 text-gray-500">{relativeTime(d.lastValueAt)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="text-xs text-gray-500">In Sparkplug B heißt ein Gateway „Edge Node“, ein Gerät „Device“ und eine Messgröße „Metrik“.</p>
    </div>
  )
}

function StatusView() {
  const status = useQuery({ queryKey: ['status'], queryFn: getStatus, refetchInterval: 10_000 })
  if (status.isLoading) return <Spinner label="Status wird geladen…" />
  if (status.error) return <ErrorBox error={status.error} prefix="Der Status konnte nicht geladen werden" />
  const s = status.data!
  const graph = s.graphError ? 'gestört' : s.graphCaughtUp ? 'aktuell' : `wird gelesen (${s.graphPending.toLocaleString('de-DE')} ausstehend)`
  return (
    <div className="mx-auto max-w-5xl space-y-4 p-4">
      <Intro>Ob die App Messwerte empfängt und den Gebäudegraph aktuell hält.</Intro>
      <Facts
        items={[
          ['Gebäudeautomation (MQTT)', <span className={s.mqttConnected ? 'text-emerald-700' : 'text-red-700'}>{s.mqttConnected ? 'verbunden' : 'getrennt'}</span>],
          ['Letzte Nachricht', relativeTime(s.lastMessageAt)],
          [
            'Datenpunkte',
            `${s.dataPoints} · ${s.online} online · ${s.dataPoints - s.assigned} nicht zugeordnet` +
              (s.withoutUseCase > 0 ? ` · ${s.withoutUseCase} ohne zugewiesenen Use Case` : ''),
          ],
          ['Gespeicherte Messwerte', s.measurements.toLocaleString('de-DE')],
          ['Gebäudegraph', graph],
          ['Letzter Wert im Graph', `höchstens alle ${s.throttleIntervalSeconds} s je Datenpunkt`],
        ]}
      />
      {s.useCases.listed && s.useCases.useCases.length === 0 && (
        <ErrorBox
          error={null}
          text={{ message: 'Der App ist kein Use Case zugewiesen. Ein Administrator weist ihn in PlatformConfig zu; bis dahin entsteht nichts im Gebäudegraph.' }}
        />
      )}
      {(s.mqttError || s.graphError) && (
        <ErrorBox
          error={null}
          text={{
            message: s.mqttError ? 'Die Verbindung zur Gebäudeautomation ist gestört.' : 'Der Gebäudegraph kann gerade nicht gelesen werden.',
            detail: [s.mqttError, s.graphError].filter(Boolean).join(' · '),
          }}
        />
      )}
      <Disclosure summary="Technische Details">
        <div className="grid gap-4 lg:grid-cols-2">
          <Section title="MQTT / Sparkplug B">
            <Fields
              rows={[
                ['Broker', s.mqttConnected ? 'verbunden' : `getrennt${s.mqttError ? `: ${s.mqttError}` : ''}`],
                ['Host Application', <span className="font-mono text-xs">{`spBv1.0/STATE/${s.mqttHostId}`}</span>],
                ['Nachrichten', `${s.messages.toLocaleString('de-DE')} (nicht dekodierbar: ${s.decodeErrors}, Rebirth angefordert: ${s.rebirthRequests})`],
                ['Letzte Nachricht', dateTime(s.lastMessageAt)],
                ['Edge Nodes', s.edgeNodes.length ? s.edgeNodes.join(', ') : '—'],
              ]}
            />
          </Section>
          <Section title="Graph">
            <Fields
              rows={[
                ['Datenpunkte', `${s.dataPoints} (zugeordnet ${s.assigned}, online ${s.online})`],
                ['Drossel', `höchstens alle ${s.throttleIntervalSeconds} s je Datenpunkt, Totband ${s.deadband}`],
                ['Projektion', `${s.projectedNodes.toLocaleString('de-DE')} Knoten, ${s.projectedEdges.toLocaleString('de-DE')} Kanten`],
                ['Lesestand', s.graphError ? `Fehler: ${s.graphError}` : s.graphCaughtUp ? 'aktuell' : `${s.graphPending.toLocaleString('de-DE')} ausstehend`],
                [
                  'Use Cases',
                  s.useCases.useCases.map((u) => u.name).join(', ') || (s.useCases.listed ? 'keiner zugewiesen' : 'werden gelesen…'),
                ],
                ...Object.entries(s.topics ?? {}).map(([topic, state]) => [topic, state] as [string, string]),
              ]}
            />
          </Section>
        </div>
      </Disclosure>
    </div>
  )
}

export default function IotApp({ selection, select }: Partial<PluginProps>) {
  return (
    <PluginShell>
      <Routes>
        <Route path="/*" element={<IotPage selection={selection ?? null} select={select} />} />
      </Routes>
      <IotProgressSnackbar />
    </PluginShell>
  )
}
