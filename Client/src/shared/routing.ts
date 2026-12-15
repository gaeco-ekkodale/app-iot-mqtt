// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

// Mount route of the menu entry (label app.mfe.route). The host mounts the module under it; the
// module itself only uses relative routes and query parameters.

function normalize(path: string | undefined, fallback: string): string {
  const trimmed = (path ?? '').trim().replace(/^\/+|\/+$/g, '')
  return `/${trimmed || fallback}`
}

export const iotmqttPath = () => normalize(import.meta.env.VITE_IOTMQTT_PATH, 'iotmqtt')
