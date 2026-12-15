// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

// Renders the views to HTML (no browser, no requests): the texts a visitor reads and no crash on the first render.

import { describe, expect, it, vi } from 'vitest'
import type { ReactNode } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import IotApp from '../IotApp'
import IotViewer from '../IotViewer'
import type { DataPoint, NodeDataPoints, Place } from '../types'
import { NodeValues } from './NodeValues'

// The progress snackbar of the core clients reads its store with useSyncExternalStore, which has no server
// snapshot; it is not part of what is checked here.
vi.mock('../features/progress/IotProgressSnackbar', () => ({ IotProgressSnackbar: () => null }))

const IFC = 'https://identifier.buildingsmart.org/uri/buildingsmart/ifc/4.3/class/'
const place = (id: string, kind: string, ifc: string, name: string): Place => ({ id, name, classification: IFC + ifc, kind })
const building = place('hq', 'Building', 'IfcBuilding', 'ekkodale Headquarter')
const storey = place('e0', 'Storey', 'IfcBuildingStorey', 'Ebene 0')
const room = place('r6', 'Space', 'IfcSpace', '6')
const climate = place('s1', 'Sensor', 'IfcSensor', 'Raum 6 Temperatur/Feuchte')
const co2 = place('s2', 'Sensor', 'IfcSensor', 'Raum 6 CO2')

const point = (id: string, deviceId: string, metricName: string, value: string, unit: string | null, target: Place, over: Partial<DataPoint> = {}): DataPoint => ({
  id,
  name: `${deviceId} / ${metricName}`,
  groupId: 'hq-local',
  edgeNodeId: 'gw01',
  deviceId,
  metricName,
  dataType: unit ? 'Double' : 'Boolean',
  unit,
  status: 'online',
  online: true,
  offlineSince: null,
  lastValue: value,
  lastNumber: Number(value),
  lastValueAt: new Date().toISOString(),
  targetId: target.id,
  requestedTargetId: target.id,
  manuallyAssigned: false,
  useCaseId: 'uc',
  useCaseAssigned: true,
  confirmedAt: new Date().toISOString(),
  target,
  location: [room, storey, building],
  ...over,
})

const roomValues: NodeDataPoints = {
  node: room,
  ancestors: [storey, building],
  dataPoints: [
    point('p1', 'sensor-r6-t', 'Temperature', '21.5', '°C', climate),
    point('p2', 'sensor-r6-t', 'Humidity', '48.2', '%', climate),
    point('p3', 'sensor-r6-co2', 'CO2', '1150', 'ppm', co2, {
      status: 'offline',
      online: false,
      offlineSince: new Date().toISOString(),
    }),
  ],
}

function render(node: ReactNode, cache: [unknown[], unknown][] = []) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  for (const [key, data] of cache) client.setQueryData(key, data)
  return renderToStaticMarkup(<QueryClientProvider client={client}>{node}</QueryClientProvider>)
}

describe('NodeValues', () => {
  it('shows the place, the measured quantities in German, their rating and status', () => {
    const html = render(<NodeValues nodeId="r6" />, [[['node', 'r6'], roomValues]])
    expect(html).toContain('Raum 6')
    expect(html).toContain('Gebäude ekkodale Headquarter')
    expect(html).toContain('Aktuelle Messwerte der Sensoren in diesem Raum')
    expect(html).toContain('3 Messwerte von 2 Geräten')
    expect(html).toContain('Sensor Raum 6 Temperatur/Feuchte')
    expect(html).toContain('Temperatur')
    expect(html).toContain('21,5 °C')
    expect(html).toContain('im Komfortbereich')
    expect(html).toContain('Luftfeuchte')
    expect(html).toContain('CO₂')
    expect(html).toContain('offline seit')
    expect(html).not.toContain('Temperature<')
  })

  it('places the sensors of a building in their rooms', () => {
    const html = render(<NodeValues nodeId="hq" onOpenPlace={() => {}} />, [[['node', 'hq'], { ...roomValues, node: building, ancestors: [] }]])
    expect(html).toContain('Sensoren und Zähler in diesem Gebäude')
    expect(html).toMatch(/in<\/span>.*Geschoss Ebene 0.*Raum 6/)
  })

  it('explains an empty place', () => {
    const html = render(<NodeValues nodeId="r7" />, [[['node', 'r7'], { node: place('r7', 'Space', 'IfcSpace', '7'), ancestors: [], dataPoints: [] }]])
    expect(html).toContain('Hier sind noch keine Sensordaten verknüpft.')
    expect(html).toContain('„Zuordnung“')
  })
})

describe('IotApp and IotViewer', () => {
  const app = (path: string) =>
    renderToStaticMarkup(
      <MemoryRouter initialEntries={[path]}>
        <IotApp />
      </MemoryRouter>,
    )

  it('starts with picking a place', () => {
    const html = app('/')
    expect(html).toContain('Messwerte am Ort ansehen')
    expect(html).toContain('Gebäude, Geschoss, Raum oder Sensor suchen, z. B. „Raum 7“')
  })

  it('opens the assignment with its main action', () => {
    const html = app('/?view=assign')
    expect(html).toContain('Nicht zugeordnete Datenpunkte')
    expect(html).toContain('Ort zuordnen')
    expect(html).toContain('Links einen Datenpunkt wählen.')
  })

  it('renders the other views', () => {
    expect(app('/?view=datapoints')).toContain('Messgröße, Ort oder Gerät suchen…')
    expect(app('/?view=devices')).toContain('Die Geräte, die über die Gateways Messwerte liefern')
    expect(app('/?view=status')).toContain('Status wird geladen…')
  })

  it('asks for a selection in the viewer', () => {
    expect(renderToStaticMarkup(<IotViewer />)).toContain('Wählen Sie im Gebäudegraph einen Sensor')
  })
})
