import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'

import { createApiClient } from '@/api'
import { ApiClientContext } from '@/app-providers'
import { PublicationControlRoom } from '@/features/publications/PublicationControlRoom'
import type { RuntimeStatusResponse } from '@/api'

Object.defineProperty(window, 'matchMedia', {
  writable: true,
  value: vi.fn().mockImplementation((query: string): MediaQueryList => ({
    matches: false,
    media: query,
    onchange: null,
    addListener: vi.fn(),
    removeListener: vi.fn(),
    addEventListener: vi.fn(),
    removeEventListener: vi.fn(),
    dispatchEvent: vi.fn(),
  })),
})

const GATEWAYS: RuntimeStatusResponse[] = [
  { gatewayId: 'gw-1', name: 'edge-eu', status: 'Active', currentVersion: 12, targetVersion: 12, lastHeartbeat: '2026-12-28T20:00:00Z', lastSynchronized: null, lastConfigApplied: null, runtimeInfo: { region: 'eu-central' }, activeRoutes: [] },
  { gatewayId: 'gw-2', name: 'edge-us', status: 'Applying', currentVersion: 11, targetVersion: 12, lastHeartbeat: '2026-12-28T20:00:00Z', lastSynchronized: null, lastConfigApplied: null, runtimeInfo: {}, activeRoutes: [] },
  { gatewayId: 'gw-3', name: 'edge-ap', status: 'Degraded', currentVersion: 10, targetVersion: 12, lastHeartbeat: '2026-12-28T20:00:00Z', lastSynchronized: null, lastConfigApplied: null, runtimeInfo: {}, activeRoutes: [] },
  { gatewayId: 'gw-4', name: 'edge-offline', status: 'Disconnected', currentVersion: null, targetVersion: null, lastHeartbeat: null, lastSynchronized: null, lastConfigApplied: null, runtimeInfo: {}, activeRoutes: [] },
]

function renderRoom() {
  const fetchImpl = vi.fn(async () => new Response(JSON.stringify({ gateways: GATEWAYS }), { status: 200, headers: { 'content-type': 'application/json' } }))
  const client = createApiClient({ baseUrl: 'http://api.test', fetchImpl: fetchImpl as unknown as typeof fetch })
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0, refetchInterval: false } } })}>
      <ApiClientContext.Provider value={client}>
        <PublicationControlRoom current={{ id: 'pub-12', snapshotVersion: 12, status: 'Published', initiatedBy: 'operator', startedAt: '2026-12-28T19:00:00Z', completedAt: '2026-12-28T19:00:10Z', failureReason: null, gatewayStates: [] }} />
      </ApiClientContext.Provider>
    </QueryClientProvider>,
  )
}

describe('PublicationControlRoom', () => {
  it('renders Gateway runtime nodes and separates desired from observed versions', async () => {
    renderRoom()
    expect(await screen.findByText('edge-eu')).toBeInTheDocument()
    expect(screen.getByText('edge-us')).toBeInTheDocument()
    expect(screen.getByText('edge-ap')).toBeInTheDocument()
    expect(screen.getByText('edge-offline')).toBeInTheDocument()
    expect(screen.getByText('Desired Snapshot')).toBeInTheDocument()
    expect(screen.getAllByText('Failure reported').length).toBeGreaterThan(0)
    expect(screen.getAllByText('Unknown / stale').length).toBeGreaterThan(0)
  })

  it('opens the selected Gateway detail panel with reported runtime data', async () => {
    renderRoom()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: /edge-eu/ }))
    expect(await screen.findByText('gw-1')).toBeInTheDocument()
    expect(screen.getByText('eu-central')).toBeInTheDocument()
    expect(screen.getByText('Desired snapshot')).toBeInTheDocument()
    expect(screen.getByText('Reported current')).toBeInTheDocument()
  })

  it('offers zoom controls', async () => {
    renderRoom()
    await screen.findByText('edge-eu')
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: 'Zoom in' }))
    await waitFor(() => expect(screen.getByText('110%')).toBeInTheDocument())
    await user.click(screen.getByRole('button', { name: 'Zoom out' }))
    expect(screen.getByText('100%')).toBeInTheDocument()
  })
})
