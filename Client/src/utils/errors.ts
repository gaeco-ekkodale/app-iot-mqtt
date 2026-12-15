// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { ApiError } from '../api/client'

/** An error for people: what happened in plain German, and what the service or browser said, for the details. */
export type ErrorText = { message: string; detail?: string }

const technical = (error: unknown): string | undefined => {
  if (error instanceof ApiError) return error.message.startsWith('HTTP ') ? error.message : `HTTP ${error.status}: ${error.message}`
  if (error instanceof Error) return error.message
  return error === undefined || error === null ? undefined : String(error)
}

/** Any failed request: the service's own wording goes to the details, the message says what it means. */
export function describeError(error: unknown): ErrorText {
  const detail = technical(error)
  if (error instanceof ApiError) {
    if (error.status === 401 || error.status === 403)
      return { message: 'Keine Berechtigung für die App IoT-MQTT. Bitte neu anmelden.', detail }
    if (error.status === 404) return { message: 'Nicht gefunden.', detail }
    if (error.status >= 500) return { message: 'Der IoT-MQTT-Dienst antwortet gerade nicht. Bitte gleich noch einmal versuchen.', detail }
    return { message: 'Die Anfrage wurde abgelehnt.', detail }
  }
  // fetch rejects with a TypeError when the service cannot be reached at all.
  if (error instanceof TypeError) return { message: 'Der IoT-MQTT-Dienst ist nicht erreichbar.', detail }
  return { message: 'Unerwarteter Fehler.', detail }
}

/** The answers of PUT /api/datapoints/{id}/target in plain German (403, 404, 409, 422, 503 as documented there). */
export function assignErrorText(error: unknown): ErrorText {
  const detail = technical(error)
  if (error instanceof ApiError) {
    // 403: the user's groups may not write IoT data points in the use case of the data point or the place.
    if (error.status === 403)
      return { message: 'Ihnen fehlt das Recht, Datenpunkte in diesem Use Case zu ändern. Ein Administrator kann es vergeben.', detail }
    if (error.status === 404) return { message: 'Diesen Ort gibt es im Gebäudegraph nicht (mehr). Bitte einen anderen wählen.', detail }
    // 409: no use case chosen, or it is not (any more) assigned to the app.
    if (error.status === 409) return { message: 'Bitte einen der App zugewiesenen Use Case wählen.', detail }
    if (error.status === 422)
      return { message: 'Ein Datenpunkt lässt sich nur einem Sensor, Raum, Geschoss oder Gebäude des gewählten Use Cases zuordnen.', detail }
    if (error.status === 503)
      return {
        message: 'Die Zuordnung ist gespeichert. Der Gebäudegraph ist gerade nicht erreichbar, die Verknüpfung wird automatisch nachgeholt.',
        detail,
      }
  }
  return describeError(error)
}
