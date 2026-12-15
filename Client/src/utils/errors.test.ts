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
import { ApiError } from '../api/client'
import { assignErrorText, describeError } from './errors'

describe('describeError', () => {
  it('says what a status means and keeps the service text for the details', () => {
    const e = new ApiError(503, { detail: 'Graph projection not caught up' })
    expect(describeError(e)).toEqual({
      message: 'Der IoT-MQTT-Dienst antwortet gerade nicht. Bitte gleich noch einmal versuchen.',
      detail: 'HTTP 503: Graph projection not caught up',
    })
    expect(describeError(new ApiError(500, undefined)).detail).toBe('HTTP 500')
    expect(describeError(new ApiError(401, undefined)).message).toMatch(/Keine Berechtigung/)
  })

  it('tells an unreachable service from other errors', () => {
    expect(describeError(new TypeError('Failed to fetch'))).toEqual({ message: 'Der IoT-MQTT-Dienst ist nicht erreichbar.', detail: 'Failed to fetch' })
    expect(describeError('boom')).toEqual({ message: 'Unerwarteter Fehler.', detail: 'boom' })
  })
})

describe('assignErrorText', () => {
  it('explains the answers of the assignment', () => {
    expect(assignErrorText(new ApiError(422, { detail: 'not IfcWall' })).message).toBe(
      'Ein Datenpunkt lässt sich nur einem Sensor, Raum, Geschoss oder Gebäude des gewählten Use Cases zuordnen.',
    )
    expect(assignErrorText(new ApiError(409, undefined)).message).toMatch(/zugewiesenen Use Case wählen/)
    expect(assignErrorText(new ApiError(404, undefined)).message).toMatch(/gibt es im Gebäudegraph nicht/)
    expect(assignErrorText(new ApiError(503, undefined)).message).toMatch(/^Die Zuordnung ist gespeichert/)
    expect(assignErrorText(new ApiError(403, undefined)).message).toMatch(/^Ihnen fehlt das Recht, Datenpunkte/)
    expect(assignErrorText(new ApiError(401, undefined)).message).toMatch(/Keine Berechtigung/)
  })
})
