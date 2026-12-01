import type { HttpClient, RequestOptions } from './http'
import type {
  AssignUserRoleRequest,
  AuditListResponse,
  AuditStatsResponse,
  AuditResponse,
  CacheOptionsResponse,
  CreatePublicationRequest,
  CreatePublicationResponse,
  CreateRoleRequest,
  CreateSnapshotRequest,
  CreateServiceRequest,
  CreateUserRequest,
  CurrentPublicationResponse,
  DeliveryMetricsResponse,
  ExecutePublicationRequest,
  ExecutePublicationResponse,
  GatewayDeletionEligibility,
  GatewayListResponse,
  GatewayRequest,
  GatewayResponse,
  GlobalConfigurationRequest,
  GlobalConfigurationResponse,
  HttpClientOptionsResponse,
  LicenseListResponse,
  LicenseResponse,
  ListUsersResponse,
  PermissionDefinitionResponse,
  AvailablePluginListResponse,
  PluginListResponse,
  PluginResponse,
  PublicationListResponse,
  PublicationProgressResponse,
  PublicationResponse,
  QoSConfigRequest,
  QoSConfigResponse,
  QoSOptionsResponse,
  RateLimitConfigRequest,
  RateLimitConfigResponse,
  RateLimitOptionsResponse,
  ReconcileResponse,
  RemovePermissionFromRoleResponse,
  AssignPermissionToRoleResponse,
  RoleAssignmentResponse,
  RolePermissionRequest,
  RoleResponse,
  RouteEffectiveResponse,
  RouteHistoryResponse,
  RouteListResponse,
  RoutePreviewResponse,
  RouteValidationResponse,
  RouteResponse,
  RuntimeGatewaysResponse,
  RuntimeStatusResponse,
  ServiceEndpointRequest,
  ServiceListResponse,
  ServiceResponse,
  ServiceRoutesResponse,
  SnapshotCompareResponse,
  SnapshotDeploymentResponse,
  SnapshotListResponse,
  SnapshotPublishRequest,
  SnapshotResponse,
  SnapshotRollbackRequest,
  SnapshotValidationResponse,
  TransformEntryResponse,
  TransformationsResponse,
  UpdateRoleRequest,
  UpdateServiceRequest,
  UpdateSystemSettingsRequest,
  UserResponse,
  ValidationErrorResponse,
  GetUserSessionsResponse,
  RevokeSessionResponse,
} from './types'

/** Shared paging parameters accepted by the list endpoints. */
export interface PageParams {
  page?: number
  pageSize?: number
  search?: string
  signal?: AbortSignal
}

type Options = Omit<RequestOptions, 'method' | 'body'>

export interface RouteListParams extends PageParams {
  serviceId?: string
  isEnabled?: boolean
}

/**
 * The audit log's filters.
 *
 * Part of the request rather than something the page applies afterwards: the log
 * grows without bound, so a total computed from one page is wrong as soon as
 * there is more than one page.
 */
/**
 * The range to report delivery metrics over.
 *
 * Part of the request rather than something the page filters afterwards: the API
 * counts what is in the range, so a count computed from what arrived would
 * disagree with itself as soon as the read limit was reached.
 */
export interface DeliveryMetricsParams {
  from?: string
  to?: string
  limit?: number
  signal?: AbortSignal
}

export interface AuditListParams extends PageParams {
  actor?: string
  action?: string
  resourceType?: string
  resourceId?: string
  from?: string
  to?: string
}

export function createResources(http: HttpClient) {
  const routes = {
    list: ({ signal, ...query }: RouteListParams = {}) =>
      http.get<RouteListResponse>('/api/v1/routes', { query, signal }),
    get: (id: string, o?: Options) => http.get<RouteResponse>(`/api/v1/routes/${id}`, o),
    create: (body: unknown, o?: Options) => http.post<RouteResponse>('/api/v1/routes', body, o),
    update: (id: string, body: unknown, o?: Options) =>
      http.put<RouteResponse>(`/api/v1/routes/${id}`, body, o),
    enable: (id: string, o?: Options) => http.patch<RouteResponse>(`/api/v1/routes/${id}/enable`, {}, o),
    disable: (id: string, o?: Options) => http.patch<RouteResponse>(`/api/v1/routes/${id}/disable`, {}, o),
    remove: (id: string, o?: Options) => http.delete<void>(`/api/v1/routes/${id}`, o),
    /** Validates a route that has not been saved, so a wizard can check a draft. */
    validateDraft: (body: unknown, o?: Options) =>
      http.post<RouteValidationResponse>('/api/v1/routes/validate', body, o),
    validate: (id: string, o?: Options) =>
      http.post<RouteValidationResponse>(`/api/v1/routes/${id}/validate`, {}, o),
    preview: (id: string, o?: Options) =>
      http.get<RoutePreviewResponse>(`/api/v1/routes/${id}/preview`, o),
    effective: (id: string, o?: Options) =>
      http.get<RouteEffectiveResponse>(`/api/v1/routes/${id}/effective`, o),
    history: (id: string, o?: Options) =>
      http.get<RouteHistoryResponse>(`/api/v1/routes/${id}/history`, o),
  }

  const services = {
    list: ({ signal, ...query }: PageParams = {}) =>
      http.get<ServiceListResponse>('/api/v1/services', { query, signal }),
    get: (id: string, o?: Options) => http.get<ServiceResponse>(`/api/v1/services/${id}`, o),
    create: (body: CreateServiceRequest, o?: Options) =>
      http.post<ServiceResponse>('/api/v1/services', body, o),
    update: (id: string, body: UpdateServiceRequest, o?: Options) =>
      http.put<ServiceResponse>(`/api/v1/services/${id}`, body, o),
    remove: (id: string, o?: Options) => http.delete<void>(`/api/v1/services/${id}`, o),
    routes: (id: string, o?: Options) =>
      http.get<ServiceRoutesResponse>(`/api/v1/services/${id}/routes`, o),
  }

  const users = {
    list: ({ signal, ...query }: PageParams = {}) =>
      http.get<ListUsersResponse>('/api/v1/users', { query, signal }),
    get: (id: string, o?: Options) => http.get<UserResponse>(`/api/v1/users/${id}`, o),
    create: (body: CreateUserRequest, o?: Options) =>
      http.post<UserResponse>('/api/v1/users', body, o),
    update: (id: string, body: UpdateUserRequest, o?: Options) =>
      http.put<UserResponse>(`/api/v1/users/${id}`, body, o),
    enable: (id: string, o?: Options) =>
      http.post<UserResponse>(`/api/v1/users/${id}/enable`, {}, o),
    disable: (id: string, o?: Options) =>
      http.post<UserResponse>(`/api/v1/users/${id}/disable`, {}, o),
    assignRole: (id: string, body: AssignUserRoleRequest, o?: Options) =>
      http.post<RoleAssignmentResponse>(`/api/v1/users/${id}/roles`, body, o),
    removeRole: (id: string, roleId: string, o?: Options) =>
      http.delete<RoleAssignmentResponse>(`/api/v1/users/${id}/roles/${roleId}`, o),
  }

  const sessions = {
    list: (userId: string, o?: Options) =>
      http.get<GetUserSessionsResponse>(`/api/v1/auth/users/${userId}/sessions`, o),
    revoke: (sessionId: string, o?: Options) =>
      http.post<RevokeSessionResponse>(`/api/v1/auth/sessions/${sessionId}/revoke`, {}, o),
  }

  const roles = {
    list: ({ signal }: { signal?: AbortSignal } = {}) =>
      http.get<RoleResponse[]>('/api/v1/roles', { signal }),
    catalog: ({ signal }: { signal?: AbortSignal } = {}) =>
      http.get<PermissionDefinitionResponse[]>('/api/v1/roles/permissions/catalog', { signal }),
    get: (id: string, o?: Options) => http.get<RoleResponse>(`/api/v1/roles/${id}`, o),
    create: (body: CreateRoleRequest, o?: Options) =>
      http.post<RoleResponse>('/api/v1/roles', body, o),
    update: (id: string, body: UpdateRoleRequest, o?: Options) =>
      http.put<RoleResponse>(`/api/v1/roles/${id}`, body, o),
    activate: (id: string, o?: Options) =>
      http.post<RoleResponse>(`/api/v1/roles/${id}/activate`, {}, o),
    deactivate: (id: string, o?: Options) =>
      http.post<RoleResponse>(`/api/v1/roles/${id}/deactivate`, {}, o),
    assignPermission: (id: string, body: RolePermissionRequest, o?: Options) =>
      http.post<AssignPermissionToRoleResponse>(`/api/v1/roles/${id}/permissions`, body, o),
    removePermission: (id: string, permissionCode: string, o?: Options) =>
      http.delete<RemovePermissionFromRoleResponse>(
        `/api/v1/roles/${id}/permissions/${encodeURIComponent(permissionCode)}`,
        o,
      ),
  }

  const gateways = {
    list: ({ signal, ...query }: PageParams = {}) =>
      http.get<GatewayListResponse>('/api/v1/gateways', { query, signal }),
    get: (id: string, o?: Options) => http.get<GatewayResponse>(`/api/v1/gateways/${id}`, o),
    create: (body: GatewayRequest, o?: Options) =>
      http.post<GatewayResponse>('/api/v1/gateways', body, o),
    update: (id: string, body: GatewayRequest, o?: Options) =>
      http.put<GatewayResponse>(`/api/v1/gateways/${id}`, body, o),
    remove: (id: string, o?: Options) => http.delete<unknown>(`/api/v1/gateways/${id}`, o),
    updateStatus: (id: string, status: string, o?: Options) =>
      http.patch<GatewayResponse>(`/api/v1/gateways/${id}/status`, { status }, o),
    /**
     * Asked before a delete is confirmed, so the operator learns the
     * never-published rule up front rather than from the refusal afterwards.
     */
    deletionEligibility: (id: string, o?: Options) =>
      http.get<GatewayDeletionEligibility>(`/api/v1/gateways/${id}/deletion-eligibility`, o),
  }

  const snapshots = {
    list: ({ signal, ...query }: PageParams = {}) =>
      http.get<SnapshotListResponse>('/api/v1/snapshots', { query, signal }),
    get: (version: number, o?: Options) => http.get<SnapshotResponse>(`/api/v1/snapshots/${version}`, o),
    // Resolves and validates the artifact without storing it, so the create page
    // can show the state before it becomes immutable.
    preview: (o?: Options) => http.post<PreviewSnapshotResponse>('/api/v1/snapshots/preview', {}, o),
    create: (body: CreateSnapshotRequest, o?: Options) =>
      http.post<SnapshotResponse>('/api/v1/snapshots', body, o),
    validate: (body: unknown, o?: Options) =>
      http.post<SnapshotValidationResponse>('/api/v1/snapshots/validate', body, o),
    // The API takes the version to compare *against* as a query parameter, so
    // without it there is nothing to diff.
    compare: (version: number, compareWith: number, o?: Options) =>
      http.get<SnapshotCompareResponse>(`/api/v1/snapshots/${version}/compare`, {
        ...o,
        query: { compareWith },
      }),
    clone: (version: number, body: unknown, o?: Options) =>
      http.post<SnapshotResponse>(`/api/v1/snapshots/${version}/clone`, body, o),
    export: (version: number, o?: Options) =>
      http.get<string>(`/api/v1/snapshots/${version}/export`, o),
    publish: (version: number, body: SnapshotPublishRequest, o?: Options) =>
      http.post<SnapshotDeploymentResponse>(`/api/v1/snapshots/${version}/publish`, body, o),
    // The outcome, not just success or failure: a rollback can be refused, and
    // the reason is what an operator needs.
    rollback: (version: number, body: SnapshotRollbackRequest, o?: Options) =>
      http.post<SnapshotDeploymentResponse>(`/api/v1/snapshots/${version}/rollback`, body, o),
    deployment: (version: number, o?: Options) =>
      http.get<SnapshotDeploymentResponse>(`/api/v1/snapshots/${version}/deployment`, o),
  }

  const publications = {
    list: ({ signal, ...query }: PageParams = {}) =>
      http.get<PublicationListResponse>('/api/v1/publications', { query, signal }),
    current: (o?: Options) =>
      http.get<CurrentPublicationResponse>('/api/v1/publications/current', o),
    history: (o?: Options) =>
      http.get<PublicationListResponse>('/api/v1/publications/history', o),
    detail: (id: string, o?: Options) =>
      http.get<PublicationResponse>(`/api/v1/publications/${id}`, o),
    create: (body: CreatePublicationRequest, o?: Options) =>
      http.post<CreatePublicationResponse>('/api/v1/publications/create', body, o),
    execute: (id: string, body: ExecutePublicationRequest, o?: Options) =>
      http.post<ExecutePublicationResponse>(`/api/v1/publications/${id}/execute`, body, o),
    cancel: (id: string, body: CancelPublicationRequest, o?: Options) =>
      http.post<void>(`/api/v1/publications/${id}/cancel`, body, o),
    progress: (id: string, o?: Options) =>
      http.get<PublicationProgressResponse>(`/api/v1/publications/${id}/progress`, o),
    diff: ({ signal, ...query }: { targetSnapshotVersion: string; currentSnapshotVersion?: string; environment?: string; signal?: AbortSignal } = {}) =>
      http.get<PublicationDiffResponse>('/api/v1/publications/diff', { query, signal }),
  }

  const plugins = {
    list: ({ signal, ...query }: PageParams = {}) =>
      http.get<PluginListResponse>('/api/v1/plugins', { query, signal }),
    available: (o?: Options) =>
      http.get<AvailablePluginListResponse>('/api/v1/plugins/available', o),
    get: (id: string, o?: Options) => http.get<PluginResponse>(`/api/v1/plugins/${id}`, o),
    install: (body: unknown, o?: Options) => http.post<PluginResponse>('/api/v1/plugins', body, o),
    enable: (id: string, o?: Options) => http.patch<PluginResponse>(`/api/v1/plugins/${id}/enable`, {}, o),
    disable: (id: string, o?: Options) => http.patch<PluginResponse>(`/api/v1/plugins/${id}/disable`, {}, o),
    upgrade: (id: string, body: unknown, o?: Options) =>
      http.put<PluginResponse>(`/api/v1/plugins/${id}/upgrade`, body, o),
    updateConfiguration: (id: string, body: { configuration: string | null }, o?: Options) =>
      http.put<PluginResponse>(`/api/v1/plugins/${id}/configuration`, body, o),
    uninstall: (id: string, o?: Options) => http.delete<void>(`/api/v1/plugins/${id}`, o),
  }

  const licenses = {
    list: ({ signal, ...query }: PageParams = {}) =>
      http.get<LicenseListResponse>('/api/v1/licenses', { query, signal }),
    get: (id: string, o?: Options) => http.get<LicenseResponse>(`/api/v1/licenses/${id}`, o),
    create: (body: unknown, o?: Options) => http.post<LicenseResponse>('/api/v1/licenses', body, o),
    update: (id: string, body: unknown, o?: Options) =>
      http.put<LicenseResponse>(`/api/v1/licenses/${id}`, body, o),
    activate: (body: unknown, o?: Options) => http.post<LicenseResponse>('/api/v1/licenses/activate', body, o),
    renew: (id: string, body: unknown, o?: Options) =>
      http.put<LicenseResponse>(`/api/v1/licenses/${id}/renew`, body, o),
    revoke: (id: string, o?: Options) => http.delete<void>(`/api/v1/licenses/${id}/revoke`, o),
  }

  const audit = {
    list: ({ signal, ...query }: AuditListParams = {}) =>
      http.get<AuditListResponse>('/api/v1/audit', { query, signal }),
    get: (id: string, o?: Options) => http.get<AuditResponse>(`/api/v1/audit/${id}`, o),
    /**
     * Counts for the cards. Typed, because it used to be `unknown` and the
     * endpoint returned `{"result":{},"value":null}` — a valid-looking response
     * carrying nothing.
     */
    stats: (o?: Options) => http.get<AuditStatsResponse>('/api/v1/audit/stats', o),
  }

  const runtime = {
    gateways: (o?: Options) => http.get<RuntimeGatewaysResponse>('/api/v1/runtime/gateways', o),
    gateway: (id: string, o?: Options) =>
      http.get<RuntimeStatusResponse>(`/api/v1/runtime/gateways/${id}`, o),
    reconcile: (body: unknown, o?: Options) =>
      http.post<ReconcileResponse>('/api/v1/runtime/reconcile', body, o),
    /**
     * How configuration delivery has been going. Optional `from`/`to` narrow the
     * range server-side, so the count reflects everything in it rather than the
     * page in hand.
     */
    deliveryMetrics: ({ signal, ...query }: DeliveryMetricsParams = {}) =>
      http.get<DeliveryMetricsResponse>('/api/v1/runtime/delivery-metrics', { query, signal }),
  }

  const settings = {
    get: (o?: Options) => http.get<SystemSettingsResponse>('/api/v1/settings', o),
    /**
     * The one-time choice of Ocelot version. Separate from `update` because it
     * is the only request that can set it, and the API treats them differently.
     */
    completeFirstRun: (body: CompleteFirstRunRequest, o?: Options) =>
      http.post<SystemSettingsResponse>('/api/v1/settings/first-run', body, o),
    update: (body: UpdateSystemSettingsRequest, o?: Options) =>
      http.put<SystemSettingsResponse>('/api/v1/settings', body, o),
  }

  const globalConfiguration = {
    get: (o?: Options) => http.get<GlobalConfigurationResponse>('/api/v1/global-configuration', o),
    // Typed rather than `unknown`, so a field the API stopped accepting is a
    // compile error instead of a 400 at save time.
    update: (body: GlobalConfigurationRequest, o?: Options) =>
      http.put<GlobalConfigurationResponse>('/api/v1/global-configuration', body, o),
  }

  return {
    routes,
    services,
    gateways,
    snapshots,
    publications,
    plugins,
    licenses,
    audit,
    runtime,
    globalConfiguration,
    users,
    sessions,
    roles,
    settings,
  }
}

export type ApiResources = ReturnType<typeof createResources>
