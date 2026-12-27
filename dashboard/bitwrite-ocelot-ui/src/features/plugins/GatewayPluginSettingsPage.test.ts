import { describe, expect, it } from 'vitest'

import { isGatewayPluginGroup } from './PluginConfigurationEditor'

describe('isGatewayPluginGroup', () => {
  it.each([1, '1', 'Gateway', 'gateway', ' GATEWAY '])('recognizes Gateway group %s', value => {
    expect(isGatewayPluginGroup(value)).toBe(true)
  })

  it.each([0, 2, 'ServiceRoute', 'serviceroute', null, undefined])('does not recognize non-Gateway group %s', value => {
    expect(isGatewayPluginGroup(value)).toBe(false)
  })
})
