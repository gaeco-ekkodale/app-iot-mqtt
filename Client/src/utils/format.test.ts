// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { describe, expect, it } from 'vitest'
import {
  byDevice,
  count,
  formatValue,
  kindLabel,
  localName,
  matchesQuery,
  metricLabel,
  numericSeries,
  placeLabel,
  placePath,
  placeQuery,
  placesBelow,
  rankPlaces,
  relativeTime,
  shortTime,
  sourceLabel,
} from './format'
import type { DataPoint, Place } from '../types'

const place = (id: string, kind: string | null, name: string | null = id): Place => ({ id, name, classification: `x/${kind ?? 'IfcSite'}`, kind })
const building = place('hq', 'Building', 'ekkodale Headquarter')
const storey = place('e0', 'Storey', 'Ebene 0')
const room = place('r6', 'Space', '6')
const sensor = place('s1', 'Sensor', 'Raum 6 CO2')
const site = place('site', null, 'Gelände')

const point = (over: Partial<DataPoint> = {}): DataPoint =>
  ({
    id: 'p',
    name: 'sensor-r6-co2 / CO2',
    groupId: 'hq-local',
    edgeNodeId: 'gw01',
    deviceId: 'sensor-r6-co2',
    metricName: 'CO2',
    target: sensor,
    location: [room, storey, building, site],
    ...over,
  }) as DataPoint

describe('metricLabel', () => {
  it('names the measured quantity in plain German', () => {
    expect(metricLabel('Temperature')).toBe('Temperatur')
    expect(metricLabel('Humidity')).toBe('Luftfeuchte')
    expect(metricLabel('CO2')).toBe('CO₂')
    expect(metricLabel('Presence')).toBe('Anwesenheit')
    expect(metricLabel('RoomTemperature')).toBe('Raumtemperatur')
    expect(metricLabel('HeatMeter')).toBe('Wärmezähler')
    expect(metricLabel('ElectricityMeter')).toBe('Stromzähler')
  })

  it('ignores folders, case and separators and keeps unknown names', () => {
    expect(metricLabel('Climate/room_temperature')).toBe('Raumtemperatur')
    expect(metricLabel('Supply-Temperature')).toBe('Vorlauftemperatur')
    expect(metricLabel('Pump/RunHours')).toBe('RunHours')
    expect(metricLabel('')).toBe('Messwert')
  })
})

describe('locations', () => {
  it('reads paths from outside in and leaves out project and site', () => {
    expect(placePath([room, storey, building, site])).toBe('Gebäude ekkodale Headquarter › Geschoss Ebene 0 › Raum 6')
    expect(placePath([sensor, room])).toBe('Raum 6 › Sensor Raum 6 CO2')
    expect(placePath([])).toBe('')
  })

  it('gives the places between the viewed node and the target', () => {
    expect(placesBelow(point(), 'hq')).toEqual([room, storey])
    expect(placesBelow(point(), 'r6')).toEqual([])
    expect(placesBelow(point(), 's1')).toEqual([])
    // Viewing the data point itself: its whole location.
    expect(placesBelow(point(), 'p')).toEqual([room, storey, building])
    // A data point right at a room keeps the room; without target there is no place.
    expect(placesBelow(point({ target: room, location: [storey, building] }), 'hq')).toEqual([room, storey])
    expect(placesBelow(point({ target: null, location: [] }), 'hq')).toEqual([])
  })

  it('names the source by the sensor, else by the device', () => {
    expect(sourceLabel(point())).toBe('Sensor Raum 6 CO2')
    expect(sourceLabel(point({ target: place('s2', 'Sensor', null) }))).toBe('Gerät sensor-r6-co2')
    expect(sourceLabel(point({ target: room }))).toBe('Gerät sensor-r6-co2')
    expect(sourceLabel(point({ deviceId: '', target: null }))).toBe('Gateway gw01')
  })

  it('labels kinds in German', () => {
    expect(kindLabel(building)).toBe('Gebäude')
    expect(kindLabel({ kind: 'PortfolioBuilding', classification: 'x#Building' })).toBe('Gebäude')
    expect(kindLabel(site)).toBe('IfcSite')
  })
})

describe('place search', () => {
  it('reads a German kind word in front', () => {
    expect(placeQuery('Raum 7')).toEqual({ search: '7', text: '7', kinds: ['Space'] })
    expect(placeQuery('räume')).toEqual({ search: 'IfcSpace', text: '', kinds: ['Space'] })
    expect(placeQuery(' Gebäude Headquarter ')).toEqual({ search: 'Headquarter', text: 'Headquarter', kinds: ['Building', 'PortfolioBuilding'] })
    expect(placeQuery('Ebene 0')).toEqual({ search: 'Ebene 0', text: 'Ebene 0', kinds: null })
    expect(placeQuery('Raumluft')).toEqual({ search: 'Raumluft', text: 'Raumluft', kinds: null })
  })

  it('ranks by name and drops hits found only by id', () => {
    const r7 = place('r7', 'Space', '7')
    const r17 = place('r17', 'Space', '17')
    const s7 = place('s7', 'Sensor', 'Raum 7 CO2')
    const byId = place('a7b', 'Space', 'Flur')
    expect(rankPlaces([byId, r17, s7, r7], '7', null)).toEqual([r7, r17, s7])
    expect(rankPlaces([byId, r17, s7, r7], '7', ['Space'])).toEqual([r7, r17])
    // Only id matches: kept, so a search by id works.
    expect(rankPlaces([byId], 'a7b', null)).toEqual([byId])
    expect(rankPlaces([s7, r7], '', ['Space'])).toEqual([r7])
  })
})

describe('matchesQuery', () => {
  it('finds by German and sent name, device and place', () => {
    expect(matchesQuery(point(), '')).toBe(true)
    expect(matchesQuery(point(), 'co₂')).toBe(true)
    expect(matchesQuery(point({ metricName: 'Humidity' }), 'feuchte')).toBe(true)
    expect(matchesQuery(point(), 'r6-co2')).toBe(true)
    expect(matchesQuery(point(), 'Raum 6')).toBe(true)
    expect(matchesQuery(point({ target: null }), 'nicht zugeordnet')).toBe(true)
    expect(matchesQuery(point(), 'Wärme')).toBe(false)
  })
})

describe('times and counts', () => {
  it('shortens times of today', () => {
    const now = new Date(2026, 10, 23, 15, 0)
    expect(shortTime(new Date(2026, 10, 23, 14, 32).toISOString(), now)).toBe('14:32')
    expect(shortTime(new Date(2026, 10, 21, 9, 5).toISOString(), now)).toBe('21.11., 09:05')
    expect(shortTime(null, now)).toBe('—')
  })

  it('counts in singular and plural', () => {
    expect(count(1, 'Messwert', 'Messwerte')).toBe('1 Messwert')
    expect(count(1200, 'Messwert', 'Messwerte')).toBe('1.200 Messwerte')
  })
})

describe('formatValue', () => {
  it('formats numbers in German notation with unit', () => {
    expect(formatValue('21.456', 'Double', '°C')).toBe('21,46 °C')
    expect(formatValue('812', 'Int32', 'ppm')).toBe('812 ppm')
    expect(formatValue('12345.67', 'Double', 'kWh')).toBe('12.345,7 kWh')
  })

  it('shows booleans as ja/nein and empty values as a dash', () => {
    expect(formatValue('true', 'Boolean')).toBe('ja')
    expect(formatValue('false', 'Boolean')).toBe('nein')
    expect(formatValue(null, 'Double')).toBe('—')
  })

  it('keeps text', () => {
    expect(formatValue('OK', 'String')).toBe('OK')
  })
})

describe('relativeTime', () => {
  const now = new Date('2026-11-09T12:00:00Z')
  it('counts seconds, minutes and hours', () => {
    expect(relativeTime('2026-11-09T11:59:58Z', now)).toBe('gerade eben')
    expect(relativeTime('2026-11-09T11:59:50Z', now)).toBe('vor 10 s')
    expect(relativeTime('2026-11-09T11:55:00Z', now)).toBe('vor 5 min')
    expect(relativeTime('2026-11-09T09:00:00Z', now)).toBe('vor 3 h')
  })
})

describe('places', () => {
  it('labels by kind and name', () => {
    expect(placeLabel({ id: 'a', name: '6', classification: 'x/IfcSpace', kind: 'Space' })).toBe('Raum 6')
    expect(placeLabel({ id: 'abcdef123', name: null, classification: 'x/IfcSensor', kind: 'Sensor' })).toBe('Sensor (abcdef12)')
    expect(localName('https://gaeco.ekkodale.com/ontology/mont#IotDataPoint')).toBe('IotDataPoint')
  })
})

describe('series', () => {
  it('drops text values and converts times', () => {
    const s = numericSeries([
      { t: '2026-11-09T12:00:00Z', v: 1, text: '1' },
      { t: '2026-11-09T12:01:00Z', v: null, text: 'x' },
    ])
    expect(s).toEqual([{ t: Date.parse('2026-11-09T12:00:00Z'), v: 1 }])
  })

  it('groups data points by device', () => {
    const p = (deviceId: string, metricName: string) => ({ groupId: 'g', edgeNodeId: 'e', deviceId, metricName }) as DataPoint
    const groups = byDevice([p('a', 'T'), p('b', 'T'), p('a', 'H')])
    expect(groups.map(([k, v]) => [k, v.length])).toEqual([['g/e/a', 2], ['g/e/b', 1]])
  })
})

describe('valueTone', () => {
  it('rates CO2, room temperature and humidity', async () => {
    const { valueTone } = await import('./format')
    expect(valueTone('CO2', 'ppm', 650)).toBe('good')
    expect(valueTone('CO2', 'ppm', 1100)).toBe('warn')
    expect(valueTone('CO2', 'ppm', 1600)).toBe('bad')
    expect(valueTone('Temperature', '°C', 22)).toBe('good')
    expect(valueTone('Temperature', '°C', 27)).toBe('bad')
    expect(valueTone('Humidity', '%', 45)).toBe('good')
    expect(valueTone('HeatMeter', 'kWh', 12000)).toBe('neutral')
    expect(valueTone('Presence', null, 1)).toBe('neutral')
  })
})
