// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import { federation } from '@module-federation/vite'
import { ENV_KEYS } from './env.d'

// One remote with one exposed module (menu entry "IoT-MQTT") plus the node viewer. No MUI X here, so the
// use-sync-external-store aliases RoomBooking needs (local-e2e FINDINGS F12) are not required.
export default defineConfig(({ command }) => {
  const define: Record<string, string> = {}

  if (command === 'build') {
    // In every build, whatever its mode: placeholders that the Docker entrypoint replaces.
    ENV_KEYS.forEach((key) => {
      define[`import.meta.env.${key}`] = JSON.stringify(`${key}_PLACEHOLDER`)
    })
  }

  return {
    define,
    plugins: [
      react(),
      federation({
        name: 'iot-mqtt',
        // Same path as before (assets/remoteEntry.js), so the app.mfe.entrypointPath label stays valid.
        filename: 'assets/remoteEntry.js',
        exposes: {
          './IotApp': './src/IotApp.tsx',
          // The viewer "Messwerte", served by its own container (labels app.mfe.viewer.*).
          './IotViewer': './src/IotViewer.tsx',
        },
        // Must match the host (PluginHost): one React, one router, one OIDC context.
        shared: {
          react: { singleton: true },
          'react-dom': { singleton: true },
          'react-router-dom': { singleton: true },
          'react-oidc-context': { singleton: true },
        },
        dts: false,
      }),
    ],
    build: {
      target: 'esnext',
      minify: false,
      rolldownOptions: {
        input: {}, // No entries, so no classic bundle is generated
      },
    },
    server: {
      host: 'localhost',
      port: 3184,
      headers: {
        'Access-Control-Allow-Origin': '*',
      },
    },
  }
})
