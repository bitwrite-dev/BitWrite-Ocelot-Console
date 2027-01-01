import { useQuery } from '@tanstack/react-query'

import { useApi } from '@/app-providers'
import { ApiError } from '@/api'

/**
 * Query hooks for the Overview page.
 *
 * Kept in one module because the Overview is the first consumer and the shape is
 * still settling; later pages get their own.
 */

/** Query keys, centralised so invalidation cannot drift from the fetch. */
export const overviewKeys = {
  currentPublication: ['overview', 'current-publication'] as const,
  gateways: ['overview', 'gateways'] as const,
  routeCount: ['overview', 'route-count'] as const,
  serviceCount: ['overview', 'service-count'] as const,
  snapshots: ['overview', 'snapshots'] as const,
}

export function useCurrentPublication() {
  const api = useApi()
  return useQuery({
    queryKey: overviewKeys.currentPublication,
    queryFn: ({ signal }) => api.resources.publications.current({ signal }),
  })
}

/**
 * Gateway runtime state.
 *
 * Uses `GET /api/v1/runtime/gateways` rather than `GET /api/v1/runtime/status`:
 * the latter requires a `gatewayId` that callers are never told about and
 * answers 400. See #450.
 */
export function useGateways() {
  const api = useApi()
  return useQuery({
    queryKey: overviewKeys.gateways,
    queryFn: ({ signal }) => api.resources.runtime.gateways({ signal }),
  })
}

/** Total route count, taken from `totalCount` rather than the page length. */
export function useRouteCount() {
  const api = useApi()
  return useQuery({
    queryKey: overviewKeys.routeCount,
    queryFn: ({ signal }) => api.resources.routes.list({ pageSize: 1, signal }),
    select: (data) => data.totalCount,
  })
}

export function useServiceCount() {
  const api = useApi()
  return useQuery({
    queryKey: overviewKeys.serviceCount,
    queryFn: ({ signal }) => api.resources.services.list({ pageSize: 1, signal }),
    select: (data) => data.totalCount,
  })
}

/** Snapshot history for the version chart, newest first. */
export function useSnapshotHistory(limit = 20) {
  const api = useApi()
  return useQuery({
    queryKey: [...overviewKeys.snapshots, limit],
    queryFn: ({ signal }) => api.resources.snapshots.list({ pageSize: limit, signal }),
  })
}

/** Number of draft items in each section that have not been captured by a snapshot. */
export function usePendingDraftsByType() {
  const api = useApi()
  const SOURCE_PAGE_SIZE = 100

  const routes = useQuery({
    queryKey: ['overview', 'routes-draft-count'],
    queryFn: async ({ signal }) => {
      const collected: Awaited<ReturnType<typeof api.resources.routes.list>>['routes'] = []
      let totalCount = 0

      for (let page = 1; ; page += 1) {
        const response = await api.resources.routes.list({
          page,
          pageSize: SOURCE_PAGE_SIZE,
          signal,
        })
        collected.push(...response.routes)
        totalCount = response.totalCount

        if (collected.length >= totalCount) return collected
        if (response.routes.length === 0) {
          throw new Error('Route pagination ended before all items could be read.')
        }
      }
    },
  })
  const services = useQuery({
    queryKey: ['overview', 'services-draft-count'],
    queryFn: async ({ signal }) => {
      const collected: Awaited<ReturnType<typeof api.resources.services.list>>['services'] = []
      let totalCount = 0

      for (let page = 1; ; page += 1) {
        const response = await api.resources.services.list({
          page,
          pageSize: SOURCE_PAGE_SIZE,
          signal,
        })
        collected.push(...response.services)
        totalCount = response.totalCount

        if (collected.length >= totalCount) return collected
        if (response.services.length === 0) {
          throw new Error('Service pagination ended before all items could be read.')
        }
      }
    },
  })
  const globalConfig = useQuery({
    queryKey: ['overview', 'global-config-draft-count'],
    queryFn: ({ signal }) => api.resources.globalConfiguration.get({ signal }),
  })

  // Do not show partial counts: a missing or failed source must not look like
  // a zero-draft result. This also waits for Global Configuration, which was
  // previously omitted from the readiness check.
  if (
    routes.isPending ||
    services.isPending ||
    globalConfig.isPending ||
    routes.isError ||
    services.isError ||
    globalConfig.isError ||
    routes.data === undefined ||
    services.data === undefined ||
    globalConfig.data === undefined
  ) {
    return null
  }

  return {
    routes: routes.data.filter((route) => route.isDraft).length,
    services: services.data.filter((service) => service.isDraft).length,
    globalConfig: globalConfig.data.isDraft ? 1 : 0,
  }
}

/** Total number of draft changes not yet captured in a snapshot. */
export function usePendingDraftsCount() {
  const byType = usePendingDraftsByType()
  if (!byType) return null
  return byType.routes + byType.services + byType.globalConfig
}

/**
 * Reduces any query to a single displayable failure.
 *
 * A network failure and an API error need different wording, and surfacing the
 * correlation id is what makes a bug report actionable.
 */
export function toDisplayError(error: unknown): {
  title: string
  message: string
  correlationId?: string
} {
  if (error instanceof ApiError) {
    if (error.isNetworkError) {
      return {
        title: 'Cannot reach the control plane API',
        message: error.message,
      }
    }
    return {
      title: `Request failed${error.status ? ` (${error.status})` : ''}`,
      message: error.message,
      correlationId: error.correlationId,
    }
  }

  return {
    title: 'Something went wrong',
    message: error instanceof Error ? error.message : String(error),
  }
}
