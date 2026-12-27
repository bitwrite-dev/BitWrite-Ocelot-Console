import { apiRequest } from './client'

export interface SnapshotValidationResult {
  rule: string
  isValid: boolean
  message: string | null
}

export interface SnapshotRecord {
  version: number
  hash: string
  content: string
  status: string
  createdBy: string
  createdAt: string
  publishedAt: string | null
  archivedAt: string | null
  routeCount: number | null
  serviceCount: number | null
  pluginVersions: string[]
  validationResults: SnapshotValidationResult[]
  artifactHash: string | null
}

export interface SnapshotListResponse {
  snapshots: SnapshotRecord[]
  totalCount: number
  page: number
  pageSize: number
}

export interface SnapshotArtifact {
  fileName: string
  sha256: string
  byteLength: number
  content: string
}

export interface SnapshotArtifactSet {
  formatVersion: number
  aggregateHash: string
  ocelotJson: SnapshotArtifact
  extensionsJson: SnapshotArtifact
  manifestJson: SnapshotArtifact
}

export interface SnapshotPreview {
  content: string | null
  hash: string | null
  routeCount: number
  serviceCount: number
  pluginVersions: string[]
  validationResults: SnapshotValidationResult[]
  isValid: boolean
  ocelotVersion: string
  nextVersion: number
  artifacts?: SnapshotArtifactSet | null
}

export interface SnapshotExport {
  version: number
  hash: string
  content: string
  format: string
  artifactHash: string | null
  artifacts: SnapshotArtifactSet | null
}

export interface SnapshotDeployment {
  publicationId: string
  snapshotVersion: number
  status: string
  startedAt: string
  completedAt: string | null
  failureReason: string | null
}

export interface SnapshotCompare {
  versionA: number
  versionB: number
  differences: string[]
}

export interface CurrentPublicationSummary {
  current: { id: string; snapshotVersion: number; status: string; startedAt: string; completedAt: string | null } | null
  history: { id: string; snapshotVersion: number; status: string; startedAt: string; completedAt: string | null }[]
}

export function getCurrentPublication(signal?: AbortSignal) {
  return apiRequest<CurrentPublicationSummary>('/api/v1/publications/current', { signal, environmentScoped: true })
}

export interface SnapshotPageParams {
  page: number
  pageSize: number
  status?: string
}

export function getSnapshots({ page, pageSize, status }: SnapshotPageParams, signal?: AbortSignal) {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
  if (status) params.set('status', status)
  return apiRequest<SnapshotListResponse>(`/api/v1/snapshots?${params.toString()}`, { signal, environmentScoped: true })
}

export function previewSnapshot(initiatedBy: string, signal?: AbortSignal) {
  const params = new URLSearchParams({ initiatedBy })
  return apiRequest<SnapshotPreview>(`/api/v1/snapshots/preview?${params.toString()}`, {
    method: 'POST',
    signal,
    environmentScoped: true,
  })
}

export function createSnapshot(initiatedBy: string) {
  return apiRequest<SnapshotRecord>('/api/v1/snapshots', {
    method: 'POST', environmentScoped: true,
    body: JSON.stringify({ initiatedBy }),
  })
}

export function getSnapshot(version: number, signal?: AbortSignal) {
  return apiRequest<SnapshotRecord>(`/api/v1/snapshots/${version}`, { signal, environmentScoped: true })
}

export function exportSnapshot(version: number, signal?: AbortSignal) {
  return apiRequest<SnapshotExport>(`/api/v1/snapshots/${version}/export`, { signal, environmentScoped: true })
}

export function compareSnapshots(version: number, compareWith: number, signal?: AbortSignal) {
  const params = new URLSearchParams({ compareWith: String(compareWith) })
  return apiRequest<SnapshotCompare>(`/api/v1/snapshots/${version}/compare?${params.toString()}`, { signal, environmentScoped: true })
}

export function cloneSnapshot(version: number, initiatedBy: string, newName: string) {
  return apiRequest<SnapshotRecord>(`/api/v1/snapshots/${version}/clone`, {
    method: 'POST', environmentScoped: true,
    body: JSON.stringify({ initiatedBy, newName }),
  })
}

export function getSnapshotDeployment(version: number, signal?: AbortSignal) {
  return apiRequest<SnapshotDeployment>(`/api/v1/snapshots/${version}/deployment`, { signal, environmentScoped: true })
}

export function publishSnapshot(version: number, initiatedBy: string, environment: string) {
  return apiRequest<SnapshotDeployment>(`/api/v1/snapshots/${version}/publish`, {
    method: 'POST', environmentScoped: true,
    body: JSON.stringify({ initiatedBy, environment }),
  })
}

export function rollbackSnapshot(version: number, initiatedBy: string, environment: string, reason: string) {
  return apiRequest<SnapshotDeployment>(`/api/v1/snapshots/${version}/rollback`, {
    method: 'POST', environmentScoped: true,
    body: JSON.stringify({ initiatedBy, environment, targetVersion: version, reason }),
  })
}
