// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { DataPoint, HistoryValue, Place } from '../types'

const UNIT: Record<string, string> = { degC: '°C', DEG_C: '°C', percent: '%' }

/** The unit as shown (engUnit codes normalised). */
export function unitLabel(unit: string | null | undefined): string {
  if (!unit) return ''
  return UNIT[unit] ?? unit
}

/** A value with unit, numbers in German notation; booleans as ja/nein. */
export function formatValue(value: string | null | undefined, dataType: string, unit?: string | null): string {
  if (value === null || value === undefined || value === '') return '—'
  if (dataType === 'Boolean') return value === 'true' || value === '1' ? 'ja' : 'nein'
  const n = Number(value)
  if (Number.isFinite(n) && value.trim() !== '') {
    const digits = Number.isInteger(n) ? 0 : Math.abs(n) >= 100 ? 1 : 2
    const text = n.toLocaleString('de-DE', { minimumFractionDigits: 0, maximumFractionDigits: digits })
    const u = unitLabel(unit)
    return u ? `${text} ${u}` : text
  }
  return value
}

// Sparkplug metric names are free text, from the gateway and mostly English. The usual ones in plain German;
// the key is the name in lower case without spaces, dashes and underscores.
const METRIC_LABEL: Record<string, string> = {
  temperature: 'Temperatur',
  temp: 'Temperatur',
  roomtemperature: 'Raumtemperatur',
  airtemperature: 'Lufttemperatur',
  outdoortemperature: 'Außentemperatur',
  outsidetemperature: 'Außentemperatur',
  supplytemperature: 'Vorlauftemperatur',
  returntemperature: 'Rücklauftemperatur',
  humidity: 'Luftfeuchte',
  relativehumidity: 'Luftfeuchte',
  co2: 'CO₂',
  co2concentration: 'CO₂',
  presence: 'Anwesenheit',
  occupancy: 'Belegung',
  heatmeter: 'Wärmezähler',
  electricitymeter: 'Stromzähler',
  powermeter: 'Stromzähler',
  watermeter: 'Wasserzähler',
  gasmeter: 'Gaszähler',
  power: 'Leistung',
  energy: 'Energie',
  illuminance: 'Beleuchtungsstärke',
  pressure: 'Druck',
}

/**
 * The measured quantity in plain German: "Temperature" -> "Temperatur", "HeatMeter" -> "Wärmezähler". A folder
 * in the name ("Climate/Temperature") is left out; unknown names are shown as the gateway sends them.
 */
export function metricLabel(metricName: string | null | undefined): string {
  const last = (metricName ?? '').split('/').pop()?.trim() ?? ''
  if (!last) return 'Messwert'
  return METRIC_LABEL[last.toLowerCase().replace(/[\s_-]/g, '')] ?? last
}

export type Tone = 'good' | 'warn' | 'bad' | 'neutral'

/**
 * Comfort rating of a room value for the colour of the cards: CO2 by the usual indoor air classes (up to
 * 800 ppm good, up to 1400 ppm acceptable), room temperature 20-24 °C, relative humidity 30-65 %.
 * Anything else (meters, presence, outdoor temperature) stays neutral.
 */
export function valueTone(metricName: string, unit: string | null | undefined, value: number | null | undefined): Tone {
  if (value === null || value === undefined || !Number.isFinite(value)) return 'neutral'
  const u = unitLabel(unit)
  const name = metricName.toLowerCase()
  if (u === 'ppm' || name.includes('co2')) return value <= 800 ? 'good' : value <= 1400 ? 'warn' : 'bad'
  if (u === '°C' && name.includes('temp') && !name.includes('out') && !name.includes('aussen')) {
    return value >= 20 && value <= 24 ? 'good' : value >= 18 && value <= 26 ? 'warn' : 'bad'
  }
  if (u === '%' && name.includes('hum')) return value >= 30 && value <= 65 ? 'good' : value >= 20 && value <= 75 ? 'warn' : 'bad'
  return 'neutral'
}

/** "gerade eben", "vor 12 s", "vor 5 min", "vor 3 h" or the date. */
export function relativeTime(iso: string | null | undefined, now: Date = new Date()): string {
  if (!iso) return '—'
  const t = new Date(iso)
  const seconds = Math.round((now.getTime() - t.getTime()) / 1000)
  if (seconds < 5) return 'gerade eben'
  if (seconds < 60) return `vor ${seconds} s`
  if (seconds < 3600) return `vor ${Math.floor(seconds / 60)} min`
  if (seconds < 86400) return `vor ${Math.floor(seconds / 3600)} h`
  return t.toLocaleString('de-DE')
}

/** Date and time of a value: "23.11.2026, 14:32:05". */
export function dateTime(iso: string | null | undefined): string {
  return iso ? new Date(iso).toLocaleString('de-DE') : '—'
}

/** "14:32" today, "21.11., 14:32" on another day. */
export function shortTime(iso: string | null | undefined, now: Date = new Date()): string {
  if (!iso) return '—'
  const t = new Date(iso)
  const time = t.toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' })
  return t.toDateString() === now.toDateString() ? time : `${t.toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit' })}, ${time}`
}

const KIND_LABEL: Record<string, string> = {
  Sensor: 'Sensor',
  Space: 'Raum',
  Storey: 'Geschoss',
  Building: 'Gebäude',
  PortfolioBuilding: 'Gebäude',
}

/** "Raum", "Geschoss", ...; nodes of other classes by their class name. */
export function kindLabel(place: Pick<Place, 'kind' | 'classification'>): string {
  return place.kind ? KIND_LABEL[place.kind] ?? place.kind : localName(place.classification)
}

/** "Raum 6" etc.: kind label plus name, falling back to the start of the id. */
export function placeLabel(place: Place | null | undefined): string {
  if (!place) return '—'
  const kind = kindLabel(place)
  return place.name ? `${kind} ${place.name}` : `${kind} (${place.id.slice(0, 8)})`
}

// German kind words at the start of a place search, the kinds they stand for and the class the service finds them by.
const KIND_WORDS: [RegExp, string[], string][] = [
  [/^(raum|räume|raeume)(\s+|$)/i, ['Space'], 'IfcSpace'],
  [/^(geschoss|geschosse|etage|stockwerk)(\s+|$)/i, ['Storey'], 'IfcBuildingStorey'],
  [/^(gebäude|gebaeude)(\s+|$)/i, ['Building', 'PortfolioBuilding'], 'Building'],
  [/^(sensor|sensoren|fühler)(\s+|$)/i, ['Sensor'], 'IfcSensor'],
]

/**
 * A place search as people type it. The service searches name, class and id; spaces are often named "7"
 * only. "Raum 7" therefore searches "7" and keeps the spaces, "Räume" lists all spaces.
 */
export function placeQuery(input: string): { search: string; text: string; kinds: string[] | null } {
  const q = input.trim()
  for (const [word, kinds, className] of KIND_WORDS) {
    const m = q.match(word)
    if (m) {
      const text = q.slice(m[0].length).trim()
      return { search: text || className, text, kinds }
    }
  }
  return { search: q, text: q, kinds: null }
}

/**
 * Hits of a place search in the order people expect: exact name, name starting with the text, name containing
 * it. Hits that matched only by id or class are dropped as long as a name matches ("7" is in many ids).
 */
export function rankPlaces(places: Place[], text: string, kinds: string[] | null): Place[] {
  const q = text.trim().toLowerCase()
  const score = (p: Place) => {
    const name = (p.name ?? '').toLowerCase()
    if (!q || name === q) return 0
    if (name.startsWith(q)) return 1
    return name.includes(q) ? 2 : 3
  }
  const ranked = places
    .filter((p) => !kinds || (p.kind !== null && kinds.includes(p.kind)))
    .map((p, i) => ({ p, i, s: score(p) }))
    .sort((a, b) => a.s - b.s || a.i - b.i)
  const named = ranked.some((r) => r.s < 3)
  return ranked.filter((r) => !named || r.s < 3).map((r) => r.p)
}

export function localName(iri: string | null | undefined): string {
  if (!iri) return ''
  const cut = Math.max(iri.lastIndexOf('/'), iri.lastIndexOf('#'))
  return cut < 0 ? iri : iri.slice(cut + 1)
}

/**
 * Places as a path from outside in: "Gebäude ekkodale Headquarter › Geschoss Ebene 0 › Raum 6". Takes the
 * places nearest first, as the service sends ancestors; project and site (no kind) are left out.
 */
export function placePath(nearestFirst: Place[]): string {
  return [...nearestFirst]
    .reverse()
    .filter((p) => p.kind)
    .map(placeLabel)
    .join(' › ')
}

/**
 * The places between a viewed node and a data point's target, nearest first: viewing a building, a sensor
 * in room 6 gives [Raum 6, Ebene 0]. The target itself is included unless it is a sensor (the sensor names
 * the group of cards); nodes without kind (project, site) are left out. A node outside the chain gives the
 * whole location.
 */
export function placesBelow(point: Pick<DataPoint, 'target' | 'location'>, nodeId: string): Place[] {
  if (!point.target) return []
  const chain = [point.target, ...point.location]
  const cut = chain.findIndex((p) => p.id === nodeId)
  return (cut < 0 ? chain : chain.slice(0, cut)).filter((p) => p.kind && !(p === point.target && p.kind === 'Sensor'))
}

/** Where the values come from: the sensor of the graph by its name, else the device as the gateway names it. */
export function sourceLabel(point: Pick<DataPoint, 'target' | 'deviceId' | 'edgeNodeId'>): string {
  if (point.target?.kind === 'Sensor' && point.target.name) return `Sensor ${point.target.name}`
  return point.deviceId ? `Gerät ${point.deviceId}` : `Gateway ${point.edgeNodeId}`
}

/** Search in the list of data points: measured quantity (German and as sent), device, gateway, group and place. */
export function matchesQuery(point: DataPoint, query: string): boolean {
  const q = query.trim().toLowerCase()
  if (!q) return true
  return [
    metricLabel(point.metricName),
    point.metricName,
    point.deviceId,
    point.edgeNodeId,
    point.groupId,
    point.target ? placeLabel(point.target) : 'nicht zugeordnet',
  ].some((text) => text.toLowerCase().includes(q))
}

/** Numeric series of a history (booleans 0/1); text values are dropped. */
export function numericSeries(values: HistoryValue[]): { t: number; v: number }[] {
  return values.filter((x) => x.v !== null && Number.isFinite(x.v)).map((x) => ({ t: new Date(x.t).getTime(), v: x.v as number }))
}

/** Groups data points by device path for the cards of the viewer. */
export function byDevice(points: DataPoint[]): [string, DataPoint[]][] {
  const groups = new Map<string, DataPoint[]>()
  for (const p of points) {
    const key = `${p.groupId}/${p.edgeNodeId}/${p.deviceId}`
    groups.set(key, [...(groups.get(key) ?? []), p])
  }
  return [...groups.entries()]
}

/** "1 Messwert", "3 Messwerte" ... */
export function count(n: number, singular: string, plural: string): string {
  return `${n.toLocaleString('de-DE')} ${n === 1 ? singular : plural}`
}
