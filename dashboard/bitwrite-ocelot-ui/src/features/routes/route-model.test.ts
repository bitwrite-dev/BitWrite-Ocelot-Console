import { describe, expect, it } from 'vitest'

import type { RouteWriteRequest } from '../../api/routes'
import { resolveLoadBalancerOptions, targetsFromServiceEndpoints, toCreateRequest } from './route-model'

const request: RouteWriteRequest = {
  key: '  user-profile  ',
  method: 'GET',
  upstreamPath: '  /users/{id}  ',
  host: '  api.example.test  ',
  serviceId: 'service-1',
  downstreamTargets: [],
  authenticationOptions: null,
  authorizationOptions: null,
  rateLimitOptions: null,
  qosOptions: null,
  cacheOptions: null,
  loadBalancerOptions: null,
  headerTransformations: null,
  claimTransformations: null,
  queryTransformations: null,
  priority: 3,
  routeIsCaseSensitive: false,
  downstreamMethod: null,
  downstreamPathTemplate: null,
  downstreamHttpVersion: null,
  downstreamHttpVersionPolicy: null,
  dangerousAcceptAnyServerCertificateValidator: true,
  delegatingHandlers: [' HandlerA ', ' '],
  httpClientOptions: null,
  timeoutSeconds: null,
  pluginBindings: [{ pluginId: ' plugin-a ', required: true, configuration: '  {"enabled":true}  ', activation: 'Inherit' }],
}

describe('resolveLoadBalancerOptions', () => {
  it('defaults to RoundRobin when a Route has multiple targets', () => {
    expect(resolveLoadBalancerOptions(null, 2)).toEqual({ algorithm: 'RoundRobin' })
  })

  it('preserves an explicitly selected algorithm', () => {
    expect(resolveLoadBalancerOptions({ algorithm: 'LeastConnection' }, 2)).toEqual({ algorithm: 'LeastConnection' })
  })

  it('does not enable load balancing for a single target by default', () => {
    expect(resolveLoadBalancerOptions(null, 1)).toBeNull()
  })
})

describe('targetsFromServiceEndpoints', () => {
  it('copies all active Service endpoints and excludes inactive endpoints', () => {
    expect(targetsFromServiceEndpoints([
      { host: '192.168.100.80', port: 8080, isActive: true },
      { host: '192.168.100.81', port: 8080, isActive: true },
      { host: '192.168.100.82', port: 8080, isActive: false },
    ])).toEqual([
      { host: '192.168.100.80', port: '8080', scheme: 'http', path: '/' },
      { host: '192.168.100.81', port: '8080', scheme: 'http', path: '/' },
    ])
  })

  it('returns no targets when the Service has no active endpoints', () => {
    expect(targetsFromServiceEndpoints([{ host: 'inactive', port: 8080, isActive: false }])).toEqual([])
  })
})

describe('toCreateRequest', () => {
  it('normalizes identity and downstream targets without dropping route options', () => {
    const result = toCreateRequest(request, 'GET', [
      { host: ' localhost ', port: ' 5001 ', scheme: 'http', path: ' /api/users ' },
    ])

    expect(result.key).toBe('user-profile')
    expect(result.method).toBe('GET')
    expect(result.upstreamPath).toBe('/users/{id}')
    expect(result.host).toBe('api.example.test')
    expect(result.downstreamTargets).toEqual([
      { host: 'localhost', port: 5001, scheme: 'http', path: '/api/users' },
    ])
    expect(result.dangerousAcceptAnyServerCertificateValidator).toBe(true)
    expect(result.delegatingHandlers).toEqual(['HandlerA'])
    expect(result.pluginBindings).toEqual([
      { pluginId: 'plugin-a', required: true, configuration: '{"enabled":true}', activation: 'Inherit' },
    ])
  })

  it('does not mutate the editor state', () => {
    const before = structuredClone(request)
    toCreateRequest(request, 'POST', [])
    expect(request).toEqual(before)
  })
})
