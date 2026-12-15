// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useQueryClient, type QueryKey } from '@tanstack/react-query'
import { useRef, useState } from 'react'
import { apiUrl } from '../../api/client'
import ProgressSnackbar from './ProgressSnackbar'
import { GERMAN_PROGRESS_TEXTS, type ProgressActivity } from './progressBoard'
import { useProgressHub, type StreamProgress } from './useProgressHub'

type Source = {
  busy: string
  done: string
  /** Queries showing what the stream brings, refetched once it is through. */
  refetch: QueryKey[]
}

/** The streams of the server's progress hub, in the order of the snackbar. */
const SOURCES: Record<string, Source> = {
  graph: {
    busy: 'Gebäudegraph wird gelesen',
    done: 'Gebäudegraph gelesen',
    refetch: [['datapoints'], ['node'], ['status']],
  },
  useCases: {
    busy: 'Use Cases werden gelesen',
    done: 'Use Cases gelesen',
    refetch: [['status']],
  },
}

const ORDER = Object.keys(SOURCES)

const isBusy = (p: StreamProgress) => p.pending > 0 || p.rereading || p.retrying

/**
 * What the IoT-MQTT server reads, from its own progress hub: the graph of its use cases and the use cases,
 * with what is left and rebuilds. Once a stream is through, the queries showing it are refetched.
 */
export function IotProgressSnackbar() {
  const queryClient = useQueryClient()
  const [activities, setActivities] = useState<ProgressActivity[]>([])
  const seen = useRef(new Map<string, StreamProgress>())

  useProgressHub(apiUrl('/hubs/progress'), (streams) => {
    const next: ProgressActivity[] = []
    for (const progress of [...streams].sort((a, b) => ORDER.indexOf(a.source) - ORDER.indexOf(b.source))) {
      const config = SOURCES[progress.source]
      if (!config) continue
      const previous = seen.current.get(progress.source)
      seen.current.set(progress.source, progress)

      if (isBusy(progress)) {
        next.push({
          id: progress.source,
          kind: 'consume',
          title: progress.retrying
            ? `${config.busy}: gestört, neuer Versuch`
            : progress.rereading
              ? `${config.busy} (von vorn)`
              : config.busy,
          left: progress.pending,
          position: progress.applied,
          doneTitle: config.done,
          error: progress.retrying,
        })
        continue
      }

      // Through: a small batch between two messages shows only in a moved read position.
      if (previous && (isBusy(previous) || previous.applied !== progress.applied))
        for (const queryKey of config.refetch) void queryClient.invalidateQueries({ queryKey })
    }
    setActivities(next)
  })

  return <ProgressSnackbar activities={activities} texts={GERMAN_PROGRESS_TEXTS} locale="de-DE" />
}
