// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { HttpTransportType, HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { useEffect, useRef } from 'react'

/** Server method carrying the progress of every stream. */
const PROGRESS_CHANGED_EVENT = 'ProgressChanged'

/** How far the server is behind one stream it reads (graph, useCases). */
export type StreamProgress = {
  source: string
  /** Messages not applied yet; 0 when caught up. */
  pending: number
  /** The saved read position, which moves whenever the stream applied something. */
  applied: number
  subjectId: string | null
  /** True while the reader keeps failing and restarts. */
  retrying: boolean
  /** True while the stream is read again from its start. */
  rereading: boolean
}

/**
 * Follows the progress hub of the own server: `onProgress` receives every stream on connecting and
 * whenever it changed. WebSockets without credentials (the server answers any origin); the messages hold
 * counts only. Without the hub everything still works, the user only sees no progress.
 */
export const useProgressHub = (hubUrl: string, onProgress: (progress: StreamProgress[]) => void) => {
  const onProgressRef = useRef(onProgress)

  useEffect(() => {
    onProgressRef.current = onProgress
  })

  useEffect(() => {
    let abandoned = false
    const connection = new HubConnectionBuilder()
      .withUrl(hubUrl, { withCredentials: false, transport: HttpTransportType.WebSockets })
      .configureLogging(LogLevel.Warning)
      .withAutomaticReconnect()
      .build()

    connection.on(PROGRESS_CHANGED_EVENT, (progress: StreamProgress[]) => onProgressRef.current(progress))
    connection.start().catch((error) => {
      // Stopping a connection that is still starting rejects the start.
      if (!abandoned) console.error('Progress unavailable:', error)
    })

    return () => {
      abandoned = true
      connection.stop().catch((error) => console.error('Failed to close the progress connection:', error))
    }
  }, [hubUrl])
}
