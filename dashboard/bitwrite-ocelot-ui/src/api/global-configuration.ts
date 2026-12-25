import { apiRequest } from './client'

export interface RateLimitConfig {
  disableRateLimitHeaders: boolean
  quotaExceededMessage: string | null
  httpStatusCode: number | null
  clientIdHeader: string | null
}

export interface QoSConfig {
  timeoutValue: number
  durationOfBreak: number
}

export interface HttpHandlerConfig {
  useProxy: boolean
  expect100Continue: boolean
  maxConnectionsPerServer: number | null
}

export interface ServiceDiscoveryConfig {
  provider: string | null
  host: string | null
  port: number | null
  type: string | null
  configuration: Record<string, string>
}

export interface GlobalConfiguration {
  id: string
  baseUrl: string | null
  requestIdKey: string | null
  downstreamScheme: string | null
  timeout: number | null
  rateLimit: RateLimitConfig | null
  qoS: QoSConfig | null
  httpHandler: HttpHandlerConfig | null
  serviceDiscovery: ServiceDiscoveryConfig | null
  updatedAt: string
  isDraft: boolean
}

export interface UpdateGlobalConfigurationRequest {
  baseUrl: string | null
  requestIdKey: string | null
  downstreamScheme: string | null
  timeout: number | null
  rateLimit: RateLimitConfig | null
  qoS: QoSConfig | null
  httpHandler: HttpHandlerConfig | null
  serviceDiscovery: ServiceDiscoveryConfig | null
}

export function getGlobalConfiguration(signal?: AbortSignal) {
  return apiRequest<GlobalConfiguration>('/api/v1/global-configuration', {
    signal,
    environmentScoped: true,
  })
}

export function updateGlobalConfiguration(request: UpdateGlobalConfigurationRequest) {
  return apiRequest<GlobalConfiguration>('/api/v1/global-configuration', {
    method: 'PUT',
    environmentScoped: true,
    body: JSON.stringify(request),
  })
}
