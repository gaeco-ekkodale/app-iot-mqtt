// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { ButtonHTMLAttributes, ReactNode } from 'react'
import { describeError, type ErrorText } from '../utils/errors'

const STATUS_STYLE: Record<string, string> = {
  online: 'bg-emerald-100 text-emerald-800',
  offline: 'bg-red-100 text-red-800',
  'not assigned': 'bg-amber-100 text-amber-800',
}

const STATUS_LABEL: Record<string, string> = {
  online: 'online',
  offline: 'offline',
  'not assigned': 'nicht zugeordnet',
}

/** iotStatus of a data point: online, offline or not assigned. */
export function StatusBadge({ status, title }: { status: string; title?: string }) {
  return (
    <span
      title={title}
      className={`inline-flex shrink-0 items-center rounded px-1.5 py-0.5 text-[11px] font-semibold ${STATUS_STYLE[status] ?? 'bg-gray-100 text-gray-700'}`}
    >
      {STATUS_LABEL[status] ?? status}
    </span>
  )
}

export function Hint({ children }: { children: ReactNode }) {
  return <div className="p-4 text-sm text-gray-500">{children}</div>
}

/** The one sentence under a heading that says what a view is and what it is for. */
export function Intro({ children }: { children: ReactNode }) {
  return <p className="max-w-3xl text-sm text-gray-600">{children}</p>
}

/** A failed request in plain German; what the service said sits under "Technische Details". */
export function ErrorBox({ error, prefix, text }: { error: unknown; prefix?: string; text?: ErrorText }) {
  const { message, detail } = text ?? describeError(error)
  return (
    <div className="m-3 space-y-1 rounded-md border border-red-200 bg-red-50 p-3 text-sm text-red-800" role="alert">
      <p>{prefix ? `${prefix}. ${message}` : message}</p>
      {detail && (
        <Disclosure summary="Technische Details">
          <span className="font-mono text-xs [overflow-wrap:anywhere]">{detail}</span>
        </Disclosure>
      )}
    </div>
  )
}

export function Spinner({ label = 'Lädt…' }: { label?: string }) {
  return (
    <div className="flex items-center gap-2 p-4 text-sm text-gray-500" role="status">
      <span className="h-4 w-4 animate-spin rounded-full border-2 border-gray-300 border-t-primary" />
      {label}
    </div>
  )
}

export function Section({
  title,
  intro,
  children,
  actions,
}: {
  title: string
  intro?: ReactNode
  children: ReactNode
  actions?: ReactNode
}) {
  return (
    <section className="rounded-lg border border-gray-200 bg-white shadow-sm">
      <header className="flex flex-wrap items-center gap-2 border-b border-gray-100 px-4 py-2.5">
        <div className="min-w-0 flex-1">
          <h2 className="text-sm font-semibold text-gray-800">{title}</h2>
          {intro && <p className="text-xs text-gray-500">{intro}</p>}
        </div>
        {actions && <div className="flex items-center gap-2">{actions}</div>}
      </header>
      <div className="p-4">{children}</div>
    </section>
  )
}

/**
 * The button of every gaeco module: flat, rounded, in sentence case. Contained in the host's primary colour
 * for the main action, outlined for the others.
 */
export function Button({
  variant = 'outlined',
  className = '',
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & { variant?: 'contained' | 'outlined' }) {
  const look =
    variant === 'contained'
      ? 'border border-transparent bg-primary text-white hover:brightness-90'
      : 'border border-[#D5DAE3] bg-white text-gray-900 hover:border-[#9AA3B2] hover:bg-[#F8F9FB]'
  return (
    <button
      type="button"
      {...props}
      className={`inline-flex min-h-9 items-center justify-center gap-1.5 rounded-lg px-3 text-sm font-semibold disabled:cursor-default disabled:opacity-50 ${look} ${className}`}
    />
  )
}

/** Label/value rows; on narrow screens the label sits above its value. */
export function Fields({ rows }: { rows: [string, ReactNode][] }) {
  return (
    <dl className="grid grid-cols-1 gap-x-4 gap-y-1.5 text-sm sm:grid-cols-[minmax(8rem,max-content)_minmax(0,1fr)]">
      {rows.map(([label, value]) => (
        <div key={label} className="contents">
          <dt className="text-gray-500">{label}</dt>
          <dd className="mb-1 text-gray-900 [overflow-wrap:anywhere] sm:mb-0">{value ?? '—'}</dd>
        </div>
      ))}
    </dl>
  )
}

/** The most important facts of a view as small cards. */
export function Facts({ items }: { items: [string, ReactNode][] }) {
  return (
    <dl className="grid grid-cols-[repeat(auto-fill,minmax(10rem,1fr))] gap-2">
      {items.map(([label, value]) => (
        <div key={label} className="rounded-md bg-gray-50 px-3 py-2">
          <dt className="text-xs text-gray-500">{label}</dt>
          <dd className="text-sm font-medium text-gray-900 [overflow-wrap:anywhere]">{value}</dd>
        </div>
      ))}
    </dl>
  )
}

/** Collapsed extra content ("Technische Details"), closed by default. */
export function Disclosure({ summary, children }: { summary: string; children: ReactNode }) {
  return (
    <details className="group text-sm">
      <summary className="flex cursor-pointer list-none items-center gap-1 text-gray-500 hover:text-gray-800">
        <span className="inline-block w-3 transition-transform group-open:rotate-90">▸</span>
        {summary}
      </summary>
      <div className="mt-2 pl-4">{children}</div>
    </details>
  )
}
