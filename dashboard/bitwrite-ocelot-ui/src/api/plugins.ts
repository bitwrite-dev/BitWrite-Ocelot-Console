import { apiRequest } from './client'

export interface PluginManifest {
  manifestVersion?: string | null
  id?: string | null
  name?: string | null
  version?: string | null
  description?: string | null
  icon?: string | null
  publisher?: string | null
  license?: string | null
  documentationUrl?: string | null
  sourceRepository?: string | null
  packageId?: string | null
  packageDigest?: string | null
  compatibility?: {
    minimumBitWriteVersion?: string | null
    supportedTargetFrameworks?: string[] | null
    supportedOcelotVersions?: string[] | null
  } | null
  group?: string | number | null
  provides?: string[] | null
  requires?: string[] | null
  dependencies?: Array<{
    pluginId?: string | null
    minimumVersion?: string | null
    isOptional?: boolean
  }> | null
  deprecation?: Record<string, unknown> | null
}

export interface PluginDiagnostic {
  code: string
  severity: string
  stage: string
  message: string
  pluginId?: string | null
  path?: string | null
}

export interface PluginCatalogEntry {
  pluginId: string | null
  manifest: PluginManifest | null
  discoveryState: string
  registered: boolean | null
  diagnostics: PluginDiagnostic[]
}

export interface PluginCatalogResponse {
  plugins: PluginCatalogEntry[]
  totalCount: number
  page: number
  pageSize: number
}

export interface PluginPackageMetadata {
  packageId: string
  packageVersion: string
  pluginId: string
  pluginName: string
  group: string | number
  contentDigest: string
  packageSize: number
  importedBy: string
  importedAt: string
  manifest: PluginManifest
  runtime: {
    schemaVersion: string | null
    runtimeContractVersion: string | null
    targetFramework: string | null
    entryAssembly: string | null
    entryType: string | null
  }
}

export interface PluginCatalogParams {
  page: number
  pageSize: number
  state?: string
  registered?: boolean
}

export function getPluginCatalog(
  { page, pageSize, state, registered }: PluginCatalogParams,
  signal?: AbortSignal,
) {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
  if (state) params.set('state', state)
  if (registered !== undefined) params.set('registered', String(registered))
  return apiRequest<PluginCatalogResponse>(`/api/v1/plugin-catalog?${params.toString()}`, { signal, environmentScoped: true })
}

export function getPluginPackages(signal?: AbortSignal) {
  return apiRequest<PluginPackageMetadata[]>('/api/v1/plugin-packages', { signal, environmentScoped: true })
}

export function importPluginPackage(file: File) {
  const form = new FormData()
  form.append('package', file)
  return apiRequest<PluginPackageMetadata>('/api/v1/plugin-packages', {
    method: 'POST',
    body: form,
    environmentScoped: true,
  })
}


export interface PluginRuntimeObservation {
  gatewayId: string
  environmentId: string
  sessionId: string | null
  reportId: string | null
  sequence: number | null
  collectedAtUtc: string | null
  acceptedAtUtc: string | null
  observationState: string
  freshness: string
  isStale: boolean
  packagePresence: string
  runtimeRegistration: string
  initialization: string
  compatibility: string
  health: string
  active: string
  activePublicationId: string | null
  activeSnapshotId: string | null
  activeRouteKeys: string[]
  diagnosticCodes: string[]
}

export interface PluginObservationsResponse {
  pluginId: string
  observations: PluginRuntimeObservation[]
}

export function getPluginObservations(pluginId: string, signal?: AbortSignal) {
  return apiRequest<PluginObservationsResponse>(
    `/api/v1/plugin-observations?pluginId=${encodeURIComponent(pluginId)}`,
    { signal },
  )
}

export interface PluginReference {
  type: string
  id: string
  environment: string | null
  location: string | null
  state: string | null
}

export interface PluginReferencesResponse {
  pluginId: string
  references: PluginReference[]
}

export function getPluginReferences(pluginId: string, signal?: AbortSignal) {
  return apiRequest<PluginReferencesResponse>(
    `/api/v1/plugin-registrations/${encodeURIComponent(pluginId)}/references`,
    { signal },
  )
}


export interface PluginConfigurationSchema {
  pluginId: string
  scope: 'Gateway' | 'Service' | 'Route'
  schemaVersion: string | null
  jsonSchema: string
  defaultConfiguration: string | null
  configurationRequirement: string
  isValid: boolean
  diagnostics: PluginDiagnostic[]
}

export interface PluginSettings {
  revision: number
  gatewayActivation: { pluginId: string; activation: string }[]
  gatewayConfiguration: { pluginId: string; configuration: string }[]
  gatewayPluginOrder: string[]
  serviceRoutePluginOrder: string[]
  isDraft: boolean
  updatedAt: string
}

export function getPluginConfigurationSchema(
  pluginId: string,
  scope: PluginConfigurationSchema['scope'],
  signal?: AbortSignal,
) {
  const query = new URLSearchParams({ scope })
  return apiRequest<PluginConfigurationSchema>(
    `/api/v1/plugin-settings/configuration-schema/${encodeURIComponent(pluginId)}?${query.toString()}`,
    { signal, environmentScoped: true },
  )
}

export function getPluginSettings(signal?: AbortSignal) {
  return apiRequest<PluginSettings>('/api/v1/plugin-settings', { signal, environmentScoped: true })
}

export type PluginActivationState = 'Inherit' | 'Enabled' | 'Disabled'
export type PluginOrderList = 'gateway' | 'service-route'

export function setPluginActivation(
  pluginId: string,
  activation: Exclude<PluginActivationState, 'Inherit'>,
  revision: number,
) {
  return apiRequest<PluginSettings>(
    `/api/v1/plugin-settings/activation/gateway/${encodeURIComponent(pluginId)}`,
    {
      method: 'PUT',
      environmentScoped: true,
      headers: { 'If-Match': `"rev-${revision}"` },
      body: JSON.stringify({ activation }),
    },
  )
}

export function removePluginActivation(pluginId: string, revision: number) {
  return apiRequest<PluginSettings>(
    `/api/v1/plugin-settings/activation/gateway/${encodeURIComponent(pluginId)}`,
    {
      method: 'DELETE',
      environmentScoped: true,
      headers: { 'If-Match': `"rev-${revision}"` },
    },
  )
}

export function savePluginOrder(
  list: PluginOrderList,
  pluginIds: string[],
  revision: number,
) {
  return apiRequest<PluginSettings>(
    `/api/v1/plugin-settings/order/${list}`,
    {
      method: 'PUT',
      environmentScoped: true,
      headers: { 'If-Match': `"rev-${revision}"` },
      body: JSON.stringify({ pluginIds }),
    },
  )
}

export function saveGatewayPluginConfiguration(
  pluginId: string,
  configuration: unknown,
  revision: number,
) {
  return apiRequest<PluginSettings>(
    `/api/v1/plugin-settings/configuration/gateway/${encodeURIComponent(pluginId)}`,
    {
      method: 'PUT',
      environmentScoped: true,
      headers: { 'If-Match': `"rev-${revision}"` },
      body: JSON.stringify({ configuration }),
    },
  )
}


export interface PluginRegistration {
  pluginId: string
  registrationIncarnation: number
  registrationRevision: number
  manifest: PluginManifest
  registeredAt: string
  updatedAt: string
  catalogAvailability: string
  deprecated: boolean
}

export interface PluginRegistrationList {
  plugins: PluginRegistration[]
  totalCount: number
  page: number
  pageSize: number
}

export function getPluginRegistrations(page = 1, pageSize = 50, signal?: AbortSignal) {
  return apiRequest<PluginRegistrationList>(
    `/api/v1/plugin-registrations?page=${page}&pageSize=${pageSize}`,
    { signal, environmentScoped: true },
  )
}

export async function getAllPluginRegistrations(signal?: AbortSignal, pageSize = 100) {
  const first = await getPluginRegistrations(1, pageSize, signal)
  const pageCount = Math.ceil(first.totalCount / pageSize)
  if (pageCount <= 1) return first

  const remaining = await Promise.all(
    Array.from({ length: pageCount - 1 }, (_, index) =>
      getPluginRegistrations(index + 2, pageSize, signal),
    ),
  )
  return {
    ...first,
    plugins: [...first.plugins, ...remaining.flatMap(page => page.plugins)],
  }
}

export function registerPlugin(pluginId: string, environment: string | null) {
  return apiRequest<PluginRegistration>('/api/v1/plugin-registrations', {
    method: 'POST',
    body: JSON.stringify({ pluginId }),
    environmentScoped: true,
    environment,
  })
}

export function replacePluginRegistration(registration: PluginRegistration) {
  return apiRequest<PluginRegistration>(`/api/v1/plugin-registrations/${encodeURIComponent(registration.pluginId)}`, {
    method: 'PUT',
    headers: { 'If-Match': `"inc-${registration.registrationIncarnation}:rev-${registration.registrationRevision}"` },
    body: JSON.stringify({ pluginId: registration.pluginId }),
    environmentScoped: true,
  })
}

export function unregisterPlugin(registration: PluginRegistration) {
  return apiRequest<void>(`/api/v1/plugin-registrations/${encodeURIComponent(registration.pluginId)}`, {
    method: 'DELETE',
    headers: { 'If-Match': `"inc-${registration.registrationIncarnation}:rev-${registration.registrationRevision}"` },
    environmentScoped: true,
  })
}


export interface PluginDefaultConfiguration {
  pluginId: string
  schemaVersion: number
  registrationIncarnation: number
  revision: number
  configuration: string
}

export function getPluginDefaultConfiguration(pluginId: string, signal?: AbortSignal) {
  return apiRequest<PluginDefaultConfiguration>(
    `/api/v1/plugin-registrations/${encodeURIComponent(pluginId)}/default-configuration`,
    { signal, environmentScoped: true },
  )
}

export function savePluginDefaultConfiguration(
  pluginId: string,
  registrationIncarnation: number,
  revision: number,
  configuration: unknown,
) {
  return apiRequest<PluginDefaultConfiguration>(
    `/api/v1/plugin-registrations/${encodeURIComponent(pluginId)}/default-configuration`,
    {
      method: 'PUT',
      environmentScoped: true,
      headers: { 'If-Match': `"inc-${registrationIncarnation}:rev-${revision}"` },
      body: JSON.stringify({ configuration }),
    },
  )
}

export function deletePluginDefaultConfiguration(
  pluginId: string,
  registrationIncarnation: number,
  revision: number,
) {
  return apiRequest<void>(
    `/api/v1/plugin-registrations/${encodeURIComponent(pluginId)}/default-configuration`,
    {
      method: 'DELETE',
      environmentScoped: true,
      headers: { 'If-Match': `"inc-${registrationIncarnation}:rev-${revision}"` },
    },
  )
}
