import { apiRequest } from './client'

export interface SystemSettings {
  id: string
  ocelotVersion: string | null
  ocelotVersionSelectedAt: string | null
  ocelotVersionSelectedBy: string | null
  pollIntervalSeconds: number
  auditLogRetentionDays: number
  snapshotRetentionCount: number
  isInitialised: boolean
  availableOcelotVersions: string[]
  createdAt: string
  updatedAt: string
}

export interface UpdateSystemSettingsRequest {
  pollIntervalSeconds?: number | null
  auditLogRetentionDays?: number | null
  snapshotRetentionCount?: number | null
}

export interface CompleteFirstRunRequest extends UpdateSystemSettingsRequest {
  ocelotVersion: string
  initiatedBy?: string | null
}

export function getSystemSettings(signal?: AbortSignal) {
  return apiRequest<SystemSettings>('/api/v1/settings', { signal })
}

export function updateSystemSettings(request: UpdateSystemSettingsRequest) {
  return apiRequest<SystemSettings>('/api/v1/settings', {
    method: 'PUT',
    body: JSON.stringify(request),
  })
}

export function completeFirstRun(request: CompleteFirstRunRequest) {
  return apiRequest<SystemSettings>('/api/v1/settings/first-run', {
    method: 'POST',
    body: JSON.stringify(request),
  })
}
