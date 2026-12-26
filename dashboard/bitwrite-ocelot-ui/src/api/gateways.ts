import { apiRequest } from './client'

export interface GatewayRecord {
  id: string
  name: string
  description: string | null
  status: string
  createdAt: string
  updatedAt: string
  lastHeartbeat: string | null
}

export interface GatewayListResponse {
  gateways: GatewayRecord[]
  totalCount: number
  page: number
  pageSize: number
}

export interface CreateGatewayRequest {
  name: string
  description: string | null
  gatewayId: string | null
}

export interface GatewayPageParams {
  page: number
  pageSize: number
}

export function getGateways({ page, pageSize }: GatewayPageParams, signal?: AbortSignal) {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
  return apiRequest<GatewayListResponse>(`/api/v1/gateways?${params.toString()}`, { signal, environmentScoped: true })
}

export function createGateway(request: CreateGatewayRequest) {
  return apiRequest<GatewayRecord>('/api/v1/gateways', {
    method: 'POST',
    environmentScoped: true,
    body: JSON.stringify(request),
  })
}


export interface GatewayDetail extends GatewayRecord {}

export interface GatewayPluginObservation {
  pluginId: string
  packagePresence: string
  registration: string
  initialization: string
  compatibility: string
  health: string
  active: string
  activeRouteKeys: string[]
  diagnosticCodes: string[]
}

export interface GatewayInventory {
  sessionId: string
  protocolMode: string
  collectionOutcome: string | null
  sequence: number | null
  reportId: string | null
  collectedAtUtc: string | null
  acceptedAtUtc: string | null
  lastHeartbeat: string | null
  isStale: boolean
  environmentId: string | null
  publicationId: string | null
  snapshotId: string | null
  snapshotVersion: string | null
  plugins: GatewayPluginObservation[]
  lastAcceptedInventory: unknown | null
  lastCompleteInventory: unknown | null
  lastCollectionAttempt: unknown | null
  diagnosticCodes: string[]
}

export interface GatewayRuntimeDetail {
  gatewayId: string
  name: string
  status: string
  currentVersion: number | null
  targetVersion: number | null
  lastHeartbeat: string | null
  lastSynchronized: string | null
  lastConfigApplied: string | null
  runtimeInfo: Record<string, string>
  activeRoutes: string[]
  inventory: GatewayInventory | null
}

export function getGateway(gatewayId: string, signal?: AbortSignal) {
  return apiRequest<GatewayDetail>(`/api/v1/gateways/${encodeURIComponent(gatewayId)}`, {
    signal,
    environmentScoped: true,
  })
}

export function getGatewayRuntime(gatewayId: string, signal?: AbortSignal) {
  return apiRequest<GatewayRuntimeDetail>(`/api/v1/runtime/gateways/${encodeURIComponent(gatewayId)}`, {
    signal,
    environmentScoped: true,
  })
}
