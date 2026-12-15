// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { NodeValues } from './components/NodeValues'
import { PluginShell } from './shared/PluginShell'
import type { ViewerProps } from './types/plugin'
import './index.css'

/**
 * The viewer "Messwerte" in the PluginHost's viewer bar: current values and history of the IoT data points
 * at the selected node and below it (a space shows its sensors, a building all storeys, spaces and sensors),
 * or of the selected data point itself. Registered by the labels of the container iot-mqtt-viewer.
 */
export default function IotViewer({ selection }: Partial<ViewerProps>) {
  const nodeId = selection?.nodeId ?? null
  return (
    <PluginShell>
      <div className="flex min-h-0 flex-1 flex-col overflow-y-auto">
        {nodeId ? (
          <NodeValues key={nodeId} nodeId={nodeId} />
        ) : (
          <div className="space-y-1 p-4 text-sm text-gray-600">
            <p className="font-medium text-gray-800">Messwerte</p>
            <p>Wählen Sie im Gebäudegraph einen Sensor, einen Raum, ein Geschoss oder ein Gebäude, um seine aktuellen Messwerte und den Verlauf zu sehen.</p>
          </div>
        )}
      </div>
    </PluginShell>
  )
}
