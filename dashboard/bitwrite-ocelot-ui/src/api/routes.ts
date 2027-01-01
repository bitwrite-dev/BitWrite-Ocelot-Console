import { apiRequest } from './client'

export interface DownstreamTarget {
  host: string
  port: number
  scheme: string
  path: string
}

export interface PluginBinding {
  pluginId: string
  required: boolean
  configuration: string | null
  activation: string
}

export interface RouteRecord {
  id: string
  key: string
  method: string
  upstreamPath: string
  host: string | null
  serviceId: string
  isEnabled: boolean
  downstreamTargets: DownstreamTarget[]
  authenticationOptions: { scheme: string | null; allowedScopes: string[] } | null
  authorizationOptions: { policies: string[]; scopes: string[]; requirements: Record<string, string> } | null
  rateLimitOptions: { enableRateLimiting: boolean; period: string; limit: number } | null
  qosOptions: { timeoutSeconds: number; circuitBreakerTimeoutSeconds: number | null } | null
  cacheOptions: { ttlSeconds: number } | null
  loadBalancerOptions: { algorithm: string } | null
  headerTransformations: Transformations | null
  claimTransformations: Transformations | null
  queryTransformations: Transformations | null
  priority: number
  routeIsCaseSensitive: boolean
  downstreamMethod: string | null
  downstreamPathTemplate: string | null
  downstreamHttpVersion: string | null
  downstreamHttpVersionPolicy: string | null
  dangerousAcceptAnyServerCertificateValidator: boolean
  delegatingHandlers: string[]
  httpClientOptions: {
    allowAutoRedirect: boolean
    maxConnectionsPerServer: number
    pooledConnectionLifetimeSeconds: number
    useCookieContainer: boolean
    useProxy: boolean
    useTracing: boolean
  } | null
  timeoutSeconds: number | null
  createdAt: string
  updatedAt: string
  pluginBindings: PluginBinding[]
  isDraft: boolean
}

export interface Transformations {
  add: { key: string; value: string }[]
  remove: string[]
  transform: { key: string; value: string }[]
}

export interface RouteListResponse {
  routes: RouteRecord[]
  totalCount: number
  page: number
  pageSize: number
}

export interface RouteWriteRequest {
  key: string
  method: string
  upstreamPath: string
  host: string | null
  serviceId: string
  downstreamTargets: DownstreamTarget[]
  authenticationOptions: RouteRecord['authenticationOptions']
  authorizationOptions: RouteRecord['authorizationOptions']
  rateLimitOptions: RouteRecord['rateLimitOptions']
  qosOptions: RouteRecord['qosOptions']
  cacheOptions: RouteRecord['cacheOptions']
  loadBalancerOptions: RouteRecord['loadBalancerOptions']
  headerTransformations: Transformations | null
  claimTransformations: Transformations | null
  queryTransformations: Transformations | null
  priority: number
  routeIsCaseSensitive: boolean
  downstreamMethod: string | null
  downstreamPathTemplate: string | null
  downstreamHttpVersion: string | null
  downstreamHttpVersionPolicy: string | null
  dangerousAcceptAnyServerCertificateValidator: boolean
  delegatingHandlers: string[]
  httpClientOptions: RouteRecord['httpClientOptions']
  timeoutSeconds: number | null
  pluginBindings: { pluginId: string; required: boolean; configuration: string | null; activation: string | null }[]
}

export interface RouteValidationResponse {
  isValid: boolean
  errors: { field: string | null; code: string; message: string }[]
  warnings: { field: string | null; code: string; message: string }[]
}

export interface RoutePageParams {
  page: number
  pageSize: number
  search?: string
  serviceId?: string
  isEnabled?: boolean
}

export function getRoutes(params: RoutePageParams, signal?: AbortSignal) {
  const query = new URLSearchParams({ page: String(params.page), pageSize: String(params.pageSize) })
  if (params.search) query.set('search', params.search)
  if (params.serviceId) query.set('serviceId', params.serviceId)
  if (params.isEnabled !== undefined) query.set('isEnabled', String(params.isEnabled))
  return apiRequest<RouteListResponse>(`/api/v1/routes?${query.toString()}`, { signal, environmentScoped: true })
}

export function getRoute(id: string, signal?: AbortSignal) {
  return apiRequest<RouteRecord>(`/api/v1/routes/${encodeURIComponent(id)}`, { signal, environmentScoped: true })
}

/** Converts the editor's authentication scheme name to the API DTO contract. */
function toRouteWireRequest(request: RouteWriteRequest) {
  return {
    ...request,
    authenticationOptions: request.authenticationOptions
      ? {
          authenticationProviderKey: request.authenticationOptions.scheme ?? '',
          allowedScopes: request.authenticationOptions.allowedScopes,
        }
      : null,
  }
}

export function validateRoute(request: RouteWriteRequest, signal?: AbortSignal, routeId?: string) {
  return apiRequest<RouteValidationResponse>('/api/v1/routes/validate', {
    method: 'POST', environmentScoped: true, signal, body: JSON.stringify({ ...toRouteWireRequest(request), routeId }),
  })
}

export function createRoute(request: RouteWriteRequest) {
  return apiRequest<RouteRecord>('/api/v1/routes', { method: 'POST', environmentScoped: true, body: JSON.stringify(toRouteWireRequest(request)) })
}

export function updateRoute(id: string, request: RouteWriteRequest) {
  // The replacement endpoint requires the Route key just like the create endpoint.
  // Keep it in the PUT body; omitting it makes the domain reject the update.
  return apiRequest<RouteRecord>(`/api/v1/routes/${encodeURIComponent(id)}`, { method: 'PUT', environmentScoped: true, body: JSON.stringify(toRouteWireRequest(request)) })
}

export function setRouteEnabled(id: string, enabled: boolean) {
  return apiRequest<RouteRecord>(`/api/v1/routes/${encodeURIComponent(id)}/${enabled ? 'enable' : 'disable'}`, {
    method: 'PATCH', environmentScoped: true,
  })
}

export function deleteRoute(id: string) {
  return apiRequest<void>(`/api/v1/routes/${encodeURIComponent(id)}`, { method: 'DELETE', environmentScoped: true })
}

export function getRoutePreview(id: string, signal?: AbortSignal) {
  return apiRequest<{ ocelotJson: string }>(`/api/v1/routes/${encodeURIComponent(id)}/preview`, { signal, environmentScoped: true })
}

export function getEffectiveRoute(id: string, signal?: AbortSignal) {
  return apiRequest<{ ocelotJson: string }>(`/api/v1/routes/${encodeURIComponent(id)}/effective`, { signal, environmentScoped: true })
}
