import { describe, expect, it } from 'vitest'
import type { GatewayRecord, GatewayRuntimeDetail } from '../../api/gateways'
import { getPublicationNodeState } from './PublicationTopology'

const gateway: GatewayRecord = {
  id: 'gateway-1',
  name: 'ocelot.gateway.node-1',
  description: null,
  status: 'Active',
  createdAt: '2026-12-25T03:18:00Z',
  updatedAt: new Date().toISOString(),
  lastHeartbeat: new Date().toISOString(),
}

const runtime = (overrides: Partial<GatewayRuntimeDetail> = {}): GatewayRuntimeDetail => ({
  gatewayId: gateway.id,
  name: gateway.name,
  status: 'Connecting',
  currentVersion: null,
  targetVersion: null,
  lastHeartbeat: gateway.lastHeartbeat,
  lastSynchronized: null,
  lastConfigApplied: null,
  runtimeInfo: {},
  activeRoutes: [],
  inventory: null,
  ...overrides,
})

describe('getPublicationNodeState', () => {
  it('treats an Active Gateway with a fresh Control Plane heartbeat as converging when current version is not reported', () => {
    expect(getPublicationNodeState(gateway, runtime(), 5)).toBe('converging')
  })

  it('does not let stale plugin inventory override an Active Gateway liveness status', () => {
    expect(getPublicationNodeState(gateway, runtime({
      currentVersion: 5,
      inventory: {
        sessionId: 'session-1',
        protocolMode: 'v1',
        collectionOutcome: null,
        sequence: null,
        reportId: null,
        collectedAtUtc: null,
        acceptedAtUtc: null,
        lastHeartbeat: gateway.lastHeartbeat,
        isStale: true,
        environmentId: null,
        publicationId: null,
        snapshotId: null,
        snapshotVersion: null,
        plugins: [],
        lastAcceptedInventory: null,
        lastCompleteInventory: null,
        lastCollectionAttempt: null,
        diagnosticCodes: [],
      },
    }), 5)).toBe('synchronized')
  })

  it('marks a live Gateway as synchronized only when its reported current version matches the desired version', () => {
    expect(getPublicationNodeState(gateway, runtime({ currentVersion: 5 }), 5)).toBe('synchronized')
    expect(getPublicationNodeState(gateway, runtime({ currentVersion: 4 }), 5)).toBe('converging')
  })

  it('keeps disconnected Gateways unknown even if an old runtime payload exists', () => {
    expect(getPublicationNodeState({ ...gateway, status: 'Disconnected' }, runtime({ currentVersion: 5 }), 5)).toBe('unknown')
  })

  it('treats a stale Control Plane heartbeat as unknown even when the last runtime version matched', () => {
    const staleGateway = { ...gateway, lastHeartbeat: new Date(Date.now() - 121_000).toISOString() }
    expect(getPublicationNodeState(staleGateway, runtime({ currentVersion: 5 }), 5)).toBe('unknown')
  })

  it('treats an unavailable runtime request as unknown rather than converging', () => {
    expect(getPublicationNodeState(gateway, undefined, 5, true)).toBe('unknown')
  })

  it('preserves explicit runtime failure reporting for a live Gateway', () => {
    expect(getPublicationNodeState(gateway, runtime({ status: 'Degraded' }), 5)).toBe('failed')
  })
})
