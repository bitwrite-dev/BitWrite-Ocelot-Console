import { apiRequest } from './client'

export interface ServiceEndpoint {
  host: string
  port: number
  weight: number
  isActive: boolean
}

export interface ServiceRecord {
  id: string
  name: string
  description: string | null
  downstreamTargets: ServiceEndpoint[]
  createdAt: string
  updatedAt: string
  isDraft: boolean
}

export interface ServiceListResponse {
  services: ServiceRecord[]
  totalCount: number
  page: number
  pageSize: number
}

export interface ServiceEndpointRequest {
  host: string
  port: number
  weight: number
}

export interface CreateServiceRequest {
  name: string
  description: string | null
  downstreamTargets: ServiceEndpointRequest[]
}

export interface UpdateServiceRequest {
  name: string
  description: string
  downstreamTargets: ServiceEndpointRequest[]
}

export interface ServiceRouteSummary {
  id: string
  key: string
  method: string
  upstreamPath: string
  isEnabled: boolean
  isDraft: boolean
}

export interface ServiceRoutesResponse {
  routes: ServiceRouteSummary[]
}

export interface ServicePageParams {
  page: number
  pageSize: number
}

export function getServices({ page, pageSize }: ServicePageParams, signal?: AbortSignal) {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
  return apiRequest<ServiceListResponse>(`/api/v1/services?${params.toString()}`, {
    signal,
    environmentScoped: true,
  })
}

export function getService(serviceId: string, signal?: AbortSignal) {
  return apiRequest<ServiceRecord>(`/api/v1/services/${encodeURIComponent(serviceId)}`, {
    signal,
    environmentScoped: true,
  })
}

export function getServiceRoutes(serviceId: string, signal?: AbortSignal) {
  return apiRequest<ServiceRoutesResponse>(`/api/v1/services/${encodeURIComponent(serviceId)}/routes`, {
    signal,
    environmentScoped: true,
  })
}

export interface ServicePluginBinding {
  pluginId: string
  required: boolean
  configuration: string | null
  activation: string
}

export function getServicePluginBindings(serviceId: string, signal?: AbortSignal) {
  return apiRequest<ServicePluginBinding[]>(
    `/api/v1/services/${encodeURIComponent(serviceId)}/plugins`,
    { signal, environmentScoped: true },
  )
}

export function setServicePluginBinding(
  serviceId: string,
  pluginId: string,
  binding: Omit<ServicePluginBinding, 'pluginId'>,
) {
  return apiRequest<ServicePluginBinding[]>(
    `/api/v1/services/${encodeURIComponent(serviceId)}/plugins/${encodeURIComponent(pluginId)}`,
    {
      method: 'PUT',
      environmentScoped: true,
      body: JSON.stringify(binding),
    },
  )
}

export function removeServicePluginBinding(serviceId: string, pluginId: string) {
  return apiRequest<ServicePluginBinding[]>(
    `/api/v1/services/${encodeURIComponent(serviceId)}/plugins/${encodeURIComponent(pluginId)}`,
    { method: 'DELETE', environmentScoped: true },
  )
}

export function createService(request: CreateServiceRequest) {
  return apiRequest<ServiceRecord>('/api/v1/services', {
    method: 'POST',
    environmentScoped: true,
    body: JSON.stringify(request),
  })
}

export function updateService(serviceId: string, request: UpdateServiceRequest) {
  return apiRequest<ServiceRecord>(`/api/v1/services/${encodeURIComponent(serviceId)}`, {
    method: 'PUT',
    environmentScoped: true,
    body: JSON.stringify(request),
  })
}

export function deleteService(serviceId: string) {
  return apiRequest<void>(`/api/v1/services/${encodeURIComponent(serviceId)}`, {
    method: 'DELETE',
    environmentScoped: true,
  })
}
