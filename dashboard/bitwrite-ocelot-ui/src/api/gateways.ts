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
