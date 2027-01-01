import type { RouteWriteRequest } from '../../api/routes'

export interface DownstreamTargetDraft {
  host: string
  port: string
  scheme: string
  path: string
}

export interface ServiceEndpointSource {
  host: string
  port: number
  isActive: boolean
}

/** Copies every active Service endpoint into a Route's editable target list. */
export function resolveLoadBalancerOptions(
  current: RouteWriteRequest['loadBalancerOptions'],
  targetCount: number,
): RouteWriteRequest['loadBalancerOptions'] {
  return current ?? (targetCount > 1 ? { algorithm: 'RoundRobin' } : null)
}

export function targetsFromServiceEndpoints(endpoints: ServiceEndpointSource[]): DownstreamTargetDraft[] {
  return endpoints
    .filter(endpoint => endpoint.isActive)
    .map(endpoint => ({
      host: endpoint.host,
      port: String(endpoint.port),
      scheme: 'http',
      path: '/',
    }))
}

/**
 * Builds the wire request from the current editor state.
 *
 * The exact same returned object is sent to draft validation and, when valid,
 * to POST /api/v1/routes. Keeping normalization here prevents the two paths
 * from gradually acquiring different payload rules.
 */
export function toCreateRequest(
  form: RouteWriteRequest,
  method: string,
  targets: DownstreamTargetDraft[],
): RouteWriteRequest {
  return {
    ...form,
    key: form.key.trim(),
    method,
    upstreamPath: form.upstreamPath.trim(),
    host: form.host?.trim() || null,
    downstreamTargets: targets.map(target => ({
      host: target.host.trim(),
      port: Number(target.port),
      scheme: target.scheme,
      path: target.path.trim() || '/',
    })),
    delegatingHandlers: form.delegatingHandlers.map(handler => handler.trim()).filter(Boolean),
    pluginBindings: form.pluginBindings.map(binding => ({
      ...binding,
      pluginId: binding.pluginId.trim(),
      configuration: binding.configuration?.trim() || null,
    })),
  }
}


/** Formats the API-provided Ocelot document for readable inspection. */
export function formatOcelotJson(value: string | null | undefined): string {
  if (!value) return ''
  try {
    return JSON.stringify(JSON.parse(value), null, 2)
  } catch {
    // Preserve the original payload when the API returns non-JSON diagnostic text.
    return value
  }
}
