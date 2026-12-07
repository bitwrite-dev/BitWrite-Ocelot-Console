import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import type { GatewayInventoryResponse } from '@/api'
import { GatewayInventoryCard } from '@/features/runtime/RuntimePage'

const inventory = (overrides: Partial<GatewayInventoryResponse> = {}): GatewayInventoryResponse => ({
  protocolMode: 'SessionAware',
  collectionOutcome: 'Partial',
  sequence: 4,
  reportId: '1:session:4',
  collectedAtUtc: '2026-12-07T10:00:00Z',
  acceptedAtUtc: '2026-12-07T10:00:01Z',
  lastHeartbeat: '2026-12-07T10:00:01Z',
  isStale: false,
  lastAcceptedInventory: { plugins: [] },
  lastCompleteInventory: { plugins: [] },
  lastCollectionAttempt: { outcome: 'Partial' },
  diagnosticCodes: ['plugin.inventory.partial'],
  ...overrides,
})

describe('GatewayInventoryCard', () => {
  it('labels unknown and partial states without claiming health or installation', () => {
    render(<GatewayInventoryCard inventory={inventory({ collectionOutcome: 'Partial' })} />)

    expect(screen.getByText('Collection: Partial')).toBeDefined()
    expect(screen.getByText('plugin.inventory.partial')).toBeDefined()
    expect(screen.getByText(/never shown as healthy, installed or compatible/)).toBeDefined()
  })

  it('shows stale and failed state explicitly', () => {
    render(<GatewayInventoryCard inventory={inventory({ collectionOutcome: 'Failed', isStale: true })} />)

    expect(screen.getByText('Stale')).toBeDefined()
    expect(screen.getByText('Collection: Failed')).toBeDefined()
  })

  it('reports no inventory separately from an empty complete inventory', () => {
    render(<GatewayInventoryCard inventory={null} />)
    expect(screen.getByText('No inventory has been reported.')).toBeDefined()

    render(<GatewayInventoryCard inventory={inventory({ collectionOutcome: 'Complete', sequence: 1 })} />)
    expect(screen.getByText('Sequence')).toBeDefined()
  })
})
