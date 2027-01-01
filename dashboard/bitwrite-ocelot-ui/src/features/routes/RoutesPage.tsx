import { useState } from 'react'
import type { FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  AlertCircle, ArrowLeft, ArrowRight, Check, ChevronDown, CircleHelp, Clock3,
  GitBranch, Plus, RefreshCw, Search, ShieldCheck, Trash2, X,
} from 'lucide-react'

import { createRoute, deleteRoute, getEffectiveRoute, getRoute, getRoutePreview, getRoutes, setRouteEnabled, updateRoute, validateRoute } from '../../api/routes'
import { formatOcelotJson, resolveLoadBalancerOptions, targetsFromServiceEndpoints, toCreateRequest } from './route-model'
import type { RouteRecord, RouteWriteRequest, RouteValidationResponse } from '../../api/routes'
import { getServices } from '../../api/services'
import type { ServiceRecord } from '../../api/services'
import { getAllPluginRegistrations } from '../../api/plugins'
import { PluginConfigurationEditor } from '../plugins/PluginConfigurationEditor'
import { environmentQueryKeys } from '../../api/query-keys'
import { useEnvironment } from '../../app/environment-context'

const PAGE_SIZE = 10
const methods = ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'HEAD', 'OPTIONS', '*']

function jsonLineTokens(line: string) {
  const tokens: { text: string; kind: 'key' | 'string' | 'number' | 'literal' | null }[] = []
  const pattern = /"(?:\\.|[^"\\])*"(?=\\s*:)|"(?:\\.|[^"\\])*"|\\b(?:true|false|null)\\b|-?\\d+(?:\\.\\d+)?/g
  let cursor = 0
  for (const match of line.matchAll(pattern)) {
    const index = match.index ?? 0
    if (index > cursor) tokens.push({ text: line.slice(cursor, index), kind: null })
    const value = match[0]
    const isKey = value.startsWith('"') && /^\\s*:/.test(line.slice(index + value.length))
    const kind = isKey ? 'key' : value.startsWith('"') ? 'string' : /^(true|false|null)$/.test(value) ? 'literal' : 'number'
    tokens.push({ text: value, kind })
    cursor = index + value.length
  }
  if (cursor < line.length) tokens.push({ text: line.slice(cursor), kind: null })
  return tokens
}

function dateLabel(value: string | null | undefined) {
  if (!value) return '—'
  const date = new Date(value)
  return Number.isNaN(date.getTime()) ? 'Unknown' : new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(date)
}

function RouteState({ enabled, draft }: { enabled: boolean; draft: boolean }) {
  return <div className="route-state-stack">
    <span className={`route-status ${enabled ? 'is-enabled' : 'is-disabled'}`}><i />{enabled ? 'Enabled' : 'Disabled'}</span>
    <span className={`service-state-pill ${draft ? 'service-state-pill--draft' : 'service-state-pill--captured'}`}><i />{draft ? 'Draft changes' : 'Captured'}</span>
  </div>
}

function emptyRequest(serviceId: string, endpoints: ServiceRecord['downstreamTargets'] = []): RouteWriteRequest {
  return {
    key: '', method: 'GET', upstreamPath: '/', host: null, serviceId,
    downstreamTargets: targetsFromServiceEndpoints(endpoints).map(target => ({ ...target, port: Number(target.port) })),
    authenticationOptions: null, authorizationOptions: null, rateLimitOptions: null, qosOptions: null, cacheOptions: null,
    loadBalancerOptions: null, headerTransformations: null, claimTransformations: null, queryTransformations: null,
    priority: 0, routeIsCaseSensitive: false, downstreamMethod: null, downstreamPathTemplate: null,
    downstreamHttpVersion: null, downstreamHttpVersionPolicy: null, dangerousAcceptAnyServerCertificateValidator: false,
    delegatingHandlers: [], httpClientOptions: null, timeoutSeconds: null, pluginBindings: [],
  }
}

function fromRoute(route: RouteRecord): RouteWriteRequest {
  return {
    key: route.key, method: route.method, upstreamPath: route.upstreamPath, host: route.host, serviceId: route.serviceId,
    downstreamTargets: route.downstreamTargets, authenticationOptions: route.authenticationOptions,
    authorizationOptions: route.authorizationOptions ? { policies: [], scopes: [], requirements: route.authorizationOptions.requirements ?? {} } : null, rateLimitOptions: route.rateLimitOptions, qosOptions: route.qosOptions,
    cacheOptions: route.cacheOptions, loadBalancerOptions: route.loadBalancerOptions,
    headerTransformations: route.headerTransformations, claimTransformations: route.claimTransformations,
    queryTransformations: route.queryTransformations, priority: route.priority, routeIsCaseSensitive: route.routeIsCaseSensitive,
    downstreamMethod: route.downstreamMethod, downstreamPathTemplate: route.downstreamPathTemplate,
    downstreamHttpVersion: route.downstreamHttpVersion, downstreamHttpVersionPolicy: route.downstreamHttpVersionPolicy,
    dangerousAcceptAnyServerCertificateValidator: route.dangerousAcceptAnyServerCertificateValidator,
    delegatingHandlers: route.delegatingHandlers, httpClientOptions: route.httpClientOptions,
    timeoutSeconds: route.timeoutSeconds, pluginBindings: route.pluginBindings.map(binding => ({
      pluginId: binding.pluginId, required: binding.required, configuration: binding.configuration, activation: binding.activation,
    })),
  }
}

function RouteForm({ initial, validationRouteId, services, pending, error, onClose, onSubmit, standalone = false }: {
  initial: RouteWriteRequest
  validationRouteId?: string
  services: Pick<ServiceRecord, 'id' | 'name' | 'downstreamTargets'>[]
  pending: boolean
  error: string | null
  onClose: () => void
  onSubmit: (request: RouteWriteRequest) => void
  standalone?: boolean
}) {
  const [form, setForm] = useState(initial)
  const { environment } = useEnvironment()
  const pluginRegistrationsQuery = useQuery({
    queryKey: ['plugin-registrations', environment, 'all', 100],
    queryFn: ({ signal }) => getAllPluginRegistrations(signal),
    enabled: Boolean(environment),
  })
  const serviceRoutePlugins = (pluginRegistrationsQuery.data?.plugins ?? []).filter(plugin => {
    const group = String(plugin.manifest.group ?? '').toLowerCase().replaceAll(' ', '').replaceAll('_', '').replaceAll('-', '')
    return group === '2' || group === 'serviceroute'
  })
  const [selectedMethods, setSelectedMethods] = useState<string[]>(initial.method === '*' ? ['*'] : [initial.method])
  const [targets, setTargets] = useState(initial.downstreamTargets.map(target => ({ ...target, port: String(target.port) })))
  const [localError, setLocalError] = useState<string | null>(null)
  const [validationResult, setValidationResult] = useState<RouteValidationResponse | null>(null)
  const [validating, setValidating] = useState(false)
  const isEdit = Boolean(validationRouteId)

  function set<K extends keyof RouteWriteRequest>(key: K, value: RouteWriteRequest[K]) {
    setForm(current => ({ ...current, [key]: value }))
    setValidationResult(null)
    setLocalError(null)
  }

  function toggleMethod(method: string) {
    setSelectedMethods(current => {
      if (method === '*') return current.includes('*') ? [] : ['*']
      const withoutWildcard = current.filter(value => value !== '*')
      return withoutWildcard.includes(method)
        ? withoutWildcard.filter(value => value !== method)
        : [...withoutWildcard, method]
    })
    setValidationResult(null)
    setLocalError(null)
  }

  function buildRequest(): RouteWriteRequest | null {
    if (selectedMethods.length === 0) {
      setLocalError('Select at least one HTTP method.')
      return null
    }
    if (selectedMethods.length > 1) {
      setLocalError('Multiple methods can be selected in the UI, but the current Route API only supports one method. Multi-method saving will be enabled after the backend update.')
      return null
    }
    if (!form.key.trim() || !form.upstreamPath.trim() || !form.serviceId) {
      setLocalError('Route key, upstream path and Service are required.')
      return null
    }
    const invalidTargetIndex = targets.findIndex(target => {
      const port = Number(target.port)
      return !target.host.trim() || !Number.isInteger(port) || port < 1 || port > 65535
    })
    if (invalidTargetIndex >= 0) {
      setLocalError(`Downstream target ${invalidTargetIndex + 1} needs a host and a valid port.`)
      return null
    }
    setLocalError(null)
    return toCreateRequest({
      ...form,
      loadBalancerOptions: resolveLoadBalancerOptions(form.loadBalancerOptions, targets.length),
      authorizationOptions: form.authorizationOptions ? { ...form.authorizationOptions, requirements: Object.fromEntries(Object.entries(form.authorizationOptions.requirements).filter(([key]) => key.trim() && !key.startsWith('__draft_claim_'))) } : null,
    }, selectedMethods[0], targets)
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const request = buildRequest()
    if (!request) return
    setValidating(true)
    setValidationResult(null)
    try {
      const result = await validateRoute(request, undefined, validationRouteId)
      setValidationResult(result)
      if (!result.isValid) {
        setLocalError(result.errors.map(item => item.message).join(' '))
        return
      }
      onSubmit(request)
    } catch (reason) {
      setLocalError(reason instanceof Error ? reason.message : 'Route validation failed.')
    } finally {
      setValidating(false)
    }
  }

  const selectedService = services.find(service => service.id === form.serviceId)?.name ?? 'Select a Service'
  const methodColor = selectedMethods.length === 1 && selectedMethods[0] === 'GET' ? 'get' : selectedMethods.length === 1 && selectedMethods[0] === 'POST' ? 'post' : 'other'
  const routeJson = {
    key: form.key || 'route-key',
    upstream: `${selectedMethods.join(', ') || 'Select method'} ${form.upstreamPath || '/'}`,
    service: selectedService,
    downstream: targets.map(target => `${target.scheme}://${target.host || 'host'}:${target.port || 'port'}${target.path || '/'}`),
  }
  // Mirror the RouteConfigurationMapper / ConfigurationBuilder output using
  // Ocelot's native property names. This is intentionally not the API write DTO.
  const ocelotRoutePreview: Record<string, unknown> = {
    UpstreamPathTemplate: form.upstreamPath || '/',
    UpstreamHttpMethod: selectedMethods,
    ...(form.host?.trim() ? { UpstreamHost: form.host.trim() } : {}),
    DownstreamPathTemplate: form.downstreamPathTemplate?.trim() || '/{everything}',
    DownstreamScheme: targets[0]?.scheme || 'http',
    DownstreamHostAndPorts: targets.map(target => ({
      Host: target.host || 'host',
      Port: Number(target.port) || 0,
    })),
    ...(form.key.trim() ? { Key: form.key.trim() } : {}),
    Priority: form.priority,
    RouteIsCaseSensitive: form.routeIsCaseSensitive,
    ...(form.authenticationOptions ? {
      AuthenticationOptions: {
        AuthenticationProviderKey: form.authenticationOptions.scheme || '',
        AllowedScopes: form.authenticationOptions.allowedScopes,
      },
    } : {}),
    ...(form.authorizationOptions && Object.keys(form.authorizationOptions.requirements).some(key => key.trim() && !key.startsWith('__draft_claim_'))
      ? { RouteClaimsRequirement: Object.fromEntries(Object.entries(form.authorizationOptions.requirements).filter(([key]) => key.trim() && !key.startsWith('__draft_claim_'))) }
      : {}),
    ...(form.rateLimitOptions ? {
      RateLimitOptions: {
        EnableRateLimiting: true,
        Period: form.rateLimitOptions.period,
        Limit: form.rateLimitOptions.limit,
      },
    } : {}),
    ...(form.qosOptions ? {
      QoSOptions: {
        TimeoutValue: form.qosOptions.timeoutSeconds * 1000,
        DurationOfBreak: (form.qosOptions.circuitBreakerTimeoutSeconds ?? 30) * 1000,
      },
    } : {}),
    ...(form.cacheOptions ? { FileCacheOptions: { TtlSeconds: form.cacheOptions.ttlSeconds } } : {}),
    ...(form.loadBalancerOptions || targets.length > 1 ? {
      LoadBalancerOptions: { Type: form.loadBalancerOptions?.algorithm || 'RoundRobin' },
    } : {}),
    ...(form.claimTransformations?.add.length ? {
      AddClaimsToRequest: Object.fromEntries(form.claimTransformations.add.map(item => [item.key, item.value])),
    } : {}),
    ...(form.headerTransformations?.transform.length ? {
      UpstreamHeaderTransform: Object.fromEntries(form.headerTransformations.transform.map(item => [item.key, item.value])),
    } : {}),
    ...(form.headerTransformations?.add.length ? {
      DownstreamHeaderTransform: Object.fromEntries(form.headerTransformations.add.map(item => [item.key, item.value])),
    } : {}),
    ...(form.downstreamMethod ? { DownstreamHttpMethod: form.downstreamMethod } : {}),
    ...(form.downstreamHttpVersion ? { DownstreamHttpVersion: form.downstreamHttpVersion } : {}),
    ...(form.downstreamHttpVersionPolicy ? { DownstreamHttpVersionPolicy: form.downstreamHttpVersionPolicy } : {}),
    ...(form.dangerousAcceptAnyServerCertificateValidator ? { DangerousAcceptAnyServerCertificateValidator: true } : {}),
    ...(form.delegatingHandlers.length ? { DelegatingHandlers: form.delegatingHandlers } : {}),
    ...(form.httpClientOptions ? {
      HttpHandlerOptions: {
        AllowAutoRedirect: form.httpClientOptions.allowAutoRedirect,
        MaxConnectionsPerServer: form.httpClientOptions.maxConnectionsPerServer,
        PooledConnectionLifetime: 120,
        UseCookieContainer: form.httpClientOptions.useCookieContainer,
        UseProxy: form.httpClientOptions.useProxy,
        UseTracing: form.httpClientOptions.useTracing,
      },
    } : {}),
    ...(form.timeoutSeconds !== null ? { Timeout: form.timeoutSeconds } : {}),
  }

  return <div className={standalone ? "route-editor-backdrop route-editor-backdrop--standalone" : "route-editor-backdrop"}>
    <section className="route-editor" aria-labelledby="route-form-title">
      <div className="route-editor-topline">
        <button className="route-editor-back" type="button" onClick={onClose} disabled={pending || validating}><ArrowLeft size={16} /> Routes</button>
      </div>
      <header className="route-editor-header">
        <div className="route-editor-heading">
          <div className="eyebrow">GATEWAY MANAGEMENT / ROUTE CONFIGURATION</div>
          <h1 id="route-form-title">{isEdit ? 'Edit route' : 'Create a route'}</h1>
          <p>Define how incoming requests are matched and forwarded to your downstream service.</p>
        </div>
        <div className="route-editor-header-actions">
          <span className="route-editor-unsaved"><i /> {isEdit ? 'Editing configuration' : 'New configuration'}</span>
        </div>
      </header>

      <form id="route-editor-form" className="route-editor-layout" onSubmit={submit}>
        <div className="route-editor-main">
          <section className="route-editor-section">
            <div className="route-editor-section-title"><span className="route-editor-index">01</span><div><h2>Route identity</h2><p>Name the route and choose which requests it should match.</p></div></div>
            <div className="route-editor-fields route-editor-fields--identity">
              <label className="service-field"><span>Route key <i>Required</i></span><input required maxLength={100} value={form.key} onChange={event => set('key', event.target.value)} placeholder="orders-get" /></label>
              <div className="service-field route-editor-method-picker">
                <span>HTTP methods <i>Required</i></span>
                <div className="route-editor-method-options" role="group" aria-label="HTTP methods">
                  {methods.map(method => <label key={method} className={selectedMethods.includes(method) ? 'is-selected' : ''}>
                    <input type="checkbox" checked={selectedMethods.includes(method)} onChange={() => toggleMethod(method)} />
                    <span>{method}</span>
                  </label>)}
                </div>
                <small>Select one or more methods. The current API still accepts a single method, so saving is temporarily limited to one selection.</small>
              </div>
              <label className="service-field route-editor-span-2"><span>Upstream path <i>Required</i></span><input required maxLength={500} value={form.upstreamPath} onChange={event => set('upstreamPath', event.target.value)} placeholder="/api/orders/{id}" /><small>Path exposed by the Gateway to incoming clients.</small></label>
              <label className="service-field"><span className="gc-field-label-row"><span>Incoming host match</span><i>Optional</i><span className="gc-help-wrap"><button className="gc-help-trigger" type="button" aria-label="What is incoming host match?" aria-describedby="route-host-match-help"><CircleHelp size={15} /></button><span className="gc-help-tooltip" id="route-host-match-help" role="tooltip">Matches the HTTP Host header sent by the client. Enter a domain such as api.example.com to apply this route only to requests for that host. Leave it empty to match requests from any host.</span></span></span><input maxLength={200} value={form.host ?? ''} onChange={event => set('host', event.target.value || null)} placeholder="api.example.com" /><small>Optional: restrict this route to requests sent to a specific host.</small></label>
              <label className="service-field"><span>Priority</span><input type="number" min={0} max={1000} value={form.priority} onChange={event => set('priority', Number(event.target.value))} /></label>
              <label className="route-editor-toggle route-editor-span-2"><input type="checkbox" checked={form.routeIsCaseSensitive} onChange={event => set('routeIsCaseSensitive', event.target.checked)} /><span><b>Case-sensitive path matching</b><small>Distinguish uppercase and lowercase characters in the upstream path.</small></span></label>
            </div>
          </section>

          <section className="route-editor-section">
            <div className="route-editor-section-title"><span className="route-editor-index">02</span><div><h2>Service & downstream</h2><p>Select the Service and configure the destination endpoint or endpoints.</p></div></div>
            <div className="route-editor-fields">
              <label className="service-field route-editor-span-2"><span>Service <i>Required</i></span><select required value={form.serviceId} onChange={event => {
                const serviceId = event.target.value
                const selected = services.find(service => service.id === serviceId)
                set('serviceId', serviceId)
                setTargets(selected ? targetsFromServiceEndpoints(selected.downstreamTargets) : [])
              }}><option value="">Select a Service</option>{services.map(service => <option key={service.id} value={service.id}>{service.name}</option>)}</select></label>
            </div>
            <div className="route-editor-target-head"><div><h3>Downstream targets</h3><p>Active endpoints are copied from the selected Service. This Route keeps its own target list; later Service edits do not silently change existing Routes.</p></div><button className="route-editor-add-target" type="button" onClick={() => setTargets(current => [...current, { host: '', port: '8080', scheme: 'http', path: '/' }])}><Plus size={15} aria-hidden="true" /><span>Add target</span></button></div>
            {targets.length === 0 && <p className="route-editor-empty-targets">The selected Service has no active endpoints. Add an active endpoint to the Service or add a Route-specific target.</p>}
            <div className="route-editor-targets">
              {targets.map((target, index) => <div className="route-editor-target" key={index}>
                <div className="route-editor-target-number">{String(index + 1).padStart(2, '0')}</div>
                <div className="service-field route-editor-scheme-field gc-scheme-field">
                  <span id={`downstream-scheme-label-${index}`}>Downstream scheme</span>
                  <div className="gc-scheme-picker" role="group" aria-labelledby={`downstream-scheme-label-${index}`}>
                    {['http', 'https', 'grpc', 'grpcs'].map(scheme => (
                      <button
                        key={scheme}
                        type="button"
                        className={`gc-scheme-option ${target.scheme === scheme ? 'is-selected' : ''}`}
                        aria-pressed={target.scheme === scheme}
                        onClick={() => setTargets(current => current.map((item, i) => i === index ? { ...item, scheme } : item))}
                      >
                        <span className="gc-scheme-indicator" />
                        {scheme.toUpperCase()}
                      </button>
                    ))}
                  </div>
                </div>
                <label className="service-field"><span>Host</span><input required maxLength={200} value={target.host} onChange={event => setTargets(current => current.map((item, i) => i === index ? {...item, host: event.target.value} : item))} placeholder="orders.internal"/></label>
                <label className="service-field"><span>Port</span><input required type="number" min={1} max={65535} value={target.port} onChange={event => setTargets(current => current.map((item, i) => i === index ? {...item, port: event.target.value} : item))}/></label>
                <label className="service-field"><span>Path</span><input maxLength={500} value={target.path} onChange={event => setTargets(current => current.map((item, i) => i === index ? {...item, path: event.target.value} : item))} placeholder="/"/></label>
                <button className="route-editor-remove" type="button" aria-label={`Remove target ${index + 1}`} disabled={targets.length === 1} onClick={() => setTargets(current => current.filter((_, i) => i !== index))}><X size={15}/></button>
              </div>)}
            </div>
          </section>

          <section className="route-editor-section">
            <div className="route-editor-section-title"><span className="route-editor-index">03</span><div><h2>Request & transport</h2><p>Optional forwarding behavior applied when the Gateway calls the downstream service.</p></div></div>
            <div className="route-editor-fields">
              <label className="service-field"><span>Downstream HTTP method</span><select value={form.downstreamMethod ?? ''} onChange={event => set('downstreamMethod', event.target.value || null)}><option value="">Keep upstream method</option>{methods.filter(method => method !== '*').map(method => <option key={method}>{method}</option>)}</select></label>
              <label className="service-field"><span>Downstream path template</span><input value={form.downstreamPathTemplate ?? ''} onChange={event => set('downstreamPathTemplate', event.target.value || null)} placeholder="/v2/orders/{id}"/></label>
              <label className="service-field"><span>HTTP version</span><select value={form.downstreamHttpVersion ?? ''} onChange={event => set('downstreamHttpVersion', event.target.value || null)}><option value="">Framework default</option><option value="1.0">1.0</option><option value="1.1">1.1</option><option value="2">2</option><option value="3">3</option></select></label>
              <label className="service-field"><span>HTTP version policy</span><select value={form.downstreamHttpVersionPolicy ?? ''} onChange={event => set('downstreamHttpVersionPolicy', event.target.value || null)}><option value="">Default</option><option value="RequestVersionOrLower">Request version or lower</option><option value="RequestVersionOrHigher">Request version or higher</option><option value="RequestVersionExact">Exact version</option></select></label>
              <label className="service-field"><span>Request timeout (seconds)</span><input type="number" min={1} value={form.timeoutSeconds ?? ''} onChange={event => set('timeoutSeconds', event.target.value ? Number(event.target.value) : null)} placeholder="Use default"/></label>
              <label className="service-field"><span>Delegating handlers</span><input value={form.delegatingHandlers.join(', ')} onChange={event => set('delegatingHandlers', event.target.value.split(',').map(value => value.trim()).filter(Boolean))} placeholder="HandlerOne, HandlerTwo"/><small>Comma-separated registered handler names.</small></label>
              <label className="route-editor-toggle route-editor-span-2"><input type="checkbox" checked={form.dangerousAcceptAnyServerCertificateValidator} onChange={event => set('dangerousAcceptAnyServerCertificateValidator', event.target.checked)}/><span><b>Accept any downstream TLS certificate</b><small>Disables certificate validation. Use only in controlled environments.</small></span></label>
            </div>
          </section>

          <section className="route-editor-section">
            <div className="route-editor-section-title"><span className="route-editor-index">04</span><div><h2>Policies</h2><p>Configure optional request policies. Leave a policy disabled to use the default behavior.</p></div></div>
            <div className="route-editor-policy-grid">
              <div className="route-editor-policy">
                <label className="route-editor-policy-toggle"><input type="checkbox" checked={Boolean(form.rateLimitOptions)} onChange={event => set('rateLimitOptions', event.target.checked ? {enableRateLimiting:true,period:'1m',limit:100} : null)}/><span><b>Rate limiting</b><small>Limit incoming requests.</small></span></label>
                {form.rateLimitOptions && <div className="route-editor-fields"><label className="service-field"><span>Limit</span><input type="number" min={1} value={form.rateLimitOptions.limit} onChange={event => set('rateLimitOptions',{...form.rateLimitOptions!,limit:Number(event.target.value)})}/></label><label className="service-field"><span>Period</span><select value={form.rateLimitOptions.period} onChange={event => set('rateLimitOptions',{...form.rateLimitOptions!,period:event.target.value})}>{['1s','10s','1m','5m','15m','1h','1d'].map(value=><option key={value}>{value}</option>)}</select></label></div>}
              </div>
              <div className="route-editor-policy">
                <label className="route-editor-policy-toggle"><input type="checkbox" checked={Boolean(form.qosOptions)} onChange={event => set('qosOptions',event.target.checked?{timeoutSeconds:30,circuitBreakerTimeoutSeconds:null}:null)}/><span><b>Quality of service</b><small>Set timeout and circuit-breaker behavior.</small></span></label>
                {form.qosOptions && <div className="route-editor-fields"><label className="service-field"><span>Timeout (seconds)</span><input type="number" min={1} value={form.qosOptions.timeoutSeconds} onChange={event=>set('qosOptions',{...form.qosOptions!,timeoutSeconds:Number(event.target.value)})}/></label><label className="service-field"><span>Circuit breaker (seconds)</span><input type="number" min={1} value={form.qosOptions.circuitBreakerTimeoutSeconds ?? ''} onChange={event=>set('qosOptions',{...form.qosOptions!,circuitBreakerTimeoutSeconds:event.target.value?Number(event.target.value):null})} placeholder="Not set"/></label></div>}
              </div>
              <div className="route-editor-policy">
                <label className="route-editor-policy-toggle"><input type="checkbox" checked={Boolean(form.cacheOptions)} onChange={event=>set('cacheOptions',event.target.checked?{ttlSeconds:60}:null)}/><span><b>Response cache</b><small>Cache successful downstream responses.</small></span></label>
                {form.cacheOptions && <label className="service-field"><span>Time to live (seconds)</span><input type="number" min={1} value={form.cacheOptions.ttlSeconds} onChange={event=>set('cacheOptions',{ttlSeconds:Number(event.target.value)})}/></label>}
              </div>
              <div className="route-editor-policy">
                <label className="route-editor-policy-toggle"><input type="checkbox" checked={Boolean(form.loadBalancerOptions) || targets.length > 1} disabled={targets.length > 1} onChange={event=>set('loadBalancerOptions',event.target.checked?{algorithm:'RoundRobin'}:null)}/><span><b>Load balancing</b><small>{targets.length > 1 ? 'Automatically enabled because this Route has multiple downstream targets.' : 'Select how requests are distributed across downstream targets.'}</small></span></label>
                {(form.loadBalancerOptions || targets.length > 1) && <label className="service-field"><span>Algorithm</span><select value={form.loadBalancerOptions?.algorithm ?? 'RoundRobin'} onChange={event=>set('loadBalancerOptions',{algorithm:event.target.value})}>{['RoundRobin','LeastConnection','NoLoadBalancer','CookieStickySessions','LeastResponseTime'].map(value=><option key={value}>{value}</option>)}</select></label>}
              </div>
            </div>
          </section>

          <section className="route-editor-section">
            <div className="route-editor-section-title"><span className="route-editor-index">05</span><div><h2>Security & authorization</h2><p>Configure Ocelot 20 route authentication and claims-based access checks.</p></div></div>
            <div className="route-editor-fields">
              <label className="route-editor-toggle route-editor-span-2"><input type="checkbox" checked={Boolean(form.authenticationOptions)} onChange={event=>set('authenticationOptions',event.target.checked?{scheme:'Bearer',allowedScopes:[]}:null)}/><span><b>Require authentication</b><small>Requests must be authenticated by an ASP.NET Core authentication scheme registered on this Gateway. Unauthenticated requests receive 401.</small></span></label>
              {form.authenticationOptions && <>
                <label className="service-field"><span>Authentication provider key <i>Required</i></span><input required maxLength={100} value={form.authenticationOptions.scheme ?? ''} onChange={event=>set('authenticationOptions',{...form.authenticationOptions!,scheme:event.target.value})} placeholder="Bearer"/><small>The scheme name registered in the Gateway, for example Bearer. It must match the Gateway's authentication registration exactly.</small></label>
                <label className="service-field"><span>Allowed scopes</span><input value={form.authenticationOptions.allowedScopes.join(', ')} onChange={event=>set('authenticationOptions',{...form.authenticationOptions!,allowedScopes:event.target.value.split(',').map(value=>value.trim()).filter(Boolean)})} placeholder="orders.read, profile"/><small>Optional. The authenticated token must contain at least one of these scope values.</small></label>
              </>}
              <div className="route-editor-span-2 route-editor-claims">
                <div className="route-editor-claims-heading"><div><b>Route claims requirements</b><small>Ocelot checks these claims after authentication. Every listed claim type and value must match; a failed check returns 403.</small></div><button className="route-editor-add-target" type="button" onClick={()=>{const existing=form.authorizationOptions?.requirements ?? {};let index=Object.keys(existing).length+1;while(existing[`__draft_claim_${index}`]!==undefined)index++;set('authorizationOptions',{policies:[],scopes:[],requirements:{...existing,[`__draft_claim_${index}`]:''}})}}><Plus size={15}/><span>Add claim</span></button></div>
                {Object.entries(form.authorizationOptions?.requirements ?? {}).map(([claimType,claimValue],index)=><div className="route-editor-claim-row" key={index}>
                  <label className="service-field"><span>Claim type</span><input value={claimType} placeholder="role" onChange={event=>{const entries=Object.entries(form.authorizationOptions?.requirements ?? {});entries[index]=[event.target.value,entries[index][1]];set('authorizationOptions',{policies:[],scopes:[],requirements:Object.fromEntries(entries)})}}/></label>
                  <label className="service-field"><span>Expected value</span><input value={claimValue} placeholder="administrator" onChange={event=>{const entries=Object.entries(form.authorizationOptions?.requirements ?? {});entries[index]=[entries[index][0],event.target.value];set('authorizationOptions',{policies:[],scopes:[],requirements:Object.fromEntries(entries)})}}/></label>
                  <button type="button" className="route-editor-remove" aria-label="Remove claim requirement" onClick={()=>{const entries=Object.entries(form.authorizationOptions?.requirements ?? {}).filter((_,i)=>i!==index);set('authorizationOptions',entries.length?{policies:[],scopes:[],requirements:Object.fromEntries(entries)}:null)}}><X size={15}/></button>
                </div>)}
                {Object.keys(form.authorizationOptions?.requirements ?? {}).length===0 && <p className="route-editor-hint">No claim requirements. Add a claim to restrict access based on authenticated user claims.</p>}
              </div>
            </div>
          </section>

          <section className="route-editor-section">
            <div className="route-editor-section-title"><span className="route-editor-index">06</span><div><h2>Plugin bindings</h2><p>Attach ServiceRoute Plugins, configure route-level activation and edit each Plugin's declared Route configuration schema.</p></div></div>
            <div className="route-editor-plugin-list">
              {form.pluginBindings.length === 0 && <p className="route-editor-hint">No Plugin bindings. Add a binding when this Route needs a ServiceRoute Plugin.</p>}
              {pluginRegistrationsQuery.isError && <p className="route-editor-hint">Registered Plugins could not be loaded. Retry after refreshing the page before adding a binding.</p>}

              {form.pluginBindings.map((binding,index)=><div className="route-editor-plugin" key={index}>
                <label className="service-field"><span>Registered ServiceRoute Plugin</span><select value={binding.pluginId} disabled={pluginRegistrationsQuery.isPending || pluginRegistrationsQuery.isError} onChange={event=>set('pluginBindings',form.pluginBindings.map((item,i)=>i===index?{...item,pluginId:event.target.value}:item))}><option value="">Select Plugin…</option>{binding.pluginId && !serviceRoutePlugins.some(plugin=>plugin.pluginId===binding.pluginId) && <option value={binding.pluginId}>{binding.pluginId} (not available as ServiceRoute)</option>}{serviceRoutePlugins.map(plugin=><option key={plugin.pluginId} value={plugin.pluginId}>{plugin.manifest.name || plugin.pluginId} · {plugin.pluginId}</option>)}</select></label>
                <label className="service-field"><span>Activation</span><select value={binding.activation ?? 'Inherit'} onChange={event=>set('pluginBindings',form.pluginBindings.map((item,i)=>i===index?{...item,activation:event.target.value}:item))}><option>Inherit</option><option>Enabled</option><option>Disabled</option></select></label>
                <label className="route-editor-toggle"><input type="checkbox" checked={binding.required} onChange={event=>set('pluginBindings',form.pluginBindings.map((item,i)=>i===index?{...item,required:event.target.checked}:item))}/><span><b>Required</b></span></label>
                <button type="button" className="route-editor-remove" aria-label="Remove Plugin binding" onClick={()=>set('pluginBindings',form.pluginBindings.filter((_,i)=>i!==index))}><X size={15}/></button>
                {binding.pluginId && (() => {
                  const registeredPlugin = serviceRoutePlugins.find(plugin => plugin.pluginId === binding.pluginId)
                  return registeredPlugin ? <div className="route-editor-span-2">
                    <PluginConfigurationEditor
                      entry={{ pluginId: registeredPlugin.pluginId, manifest: registeredPlugin.manifest, discoveryState: 'Available', registered: true, diagnostics: [] }}
                      configuration={binding.configuration}
                      revision={-1}
                      onSaved={() => undefined}
                      embedded
                      scope="Route"
                      onConfigurationChange={configuration => set('pluginBindings', form.pluginBindings.map((item, i) => i === index ? { ...item, configuration } : item))}
                    />
                  </div> : <label className="service-field route-editor-span-2"><span>Configuration override (JSON fallback)</span><textarea rows={3} value={binding.configuration ?? ''} onChange={event=>set('pluginBindings',form.pluginBindings.map((item,i)=>i===index?{...item,configuration:event.target.value || null}:item))} placeholder='{"option": true}'/></label>
                })()}
              </div>)}
              <button type="button" className="service-button service-button--secondary service-button--small" disabled={pluginRegistrationsQuery.isPending || pluginRegistrationsQuery.isError || serviceRoutePlugins.length === 0} onClick={()=>set('pluginBindings',[...form.pluginBindings,{pluginId:'',required:true,configuration:null,activation:'Inherit'}])}><Plus size={14}/> Add Plugin binding</button>
            </div>
          </section>

          {(localError || error || (validationResult && validationResult.warnings.length>0)) && <div className="route-editor-feedback" role="status">
            {(localError || error) && <p className="route-editor-feedback-error"><AlertCircle size={16}/>{localError || error}</p>}
            {validationResult?.warnings.map((warning,index)=><p className="route-editor-feedback-warning" key={index}><AlertCircle size={15}/>{warning.message}</p>)}
          </div>}
          
        </div>

        <aside className="route-editor-aside">
          <div className="route-editor-preview-card">
            <div className="route-editor-preview-head"><div><span className="eyebrow">LIVE SUMMARY</span><h2>Request overview</h2></div><span className="route-editor-live"><i/> LIVE</span></div>
            <div className="route-editor-method-line"><span className={`route-editor-method route-editor-method--${methodColor}`}>{selectedMethods.length ? selectedMethods.join(' · ') : 'METHOD'}</span><code>{form.upstreamPath || '/your/path'}</code></div>
            <div className="route-editor-summary-row"><span>Route key</span><strong>{form.key || 'Not named yet'}</strong></div>
            <div className="route-editor-summary-row"><span>Service</span><strong>{selectedService}</strong></div>
            <div className="route-editor-summary-row"><span>Host</span><strong>{form.host || 'Any host'}</strong></div>
            <div className="route-editor-summary-row"><span>Priority</span><strong>{form.priority}</strong></div>
            <div className="route-editor-summary-row"><span>Downstream targets</span><strong>{targets.length}</strong></div>
            <div className="route-editor-target-preview">{routeJson.downstream.map((target,index)=><div key={index}><span>{String(index+1).padStart(2,'0')}</span><code>{target}</code></div>)}</div>
          </div>
          <div className="route-editor-code-preview">
            <div className="route-editor-code-header">
              <span>DRAFT PREVIEW</span>
              <span>ocelot.json</span>
            </div>
            <pre>{JSON.stringify(ocelotRoutePreview, null, 2).split('\n').map((line, lineIndex) => (
              <span className="route-editor-code-line" key={lineIndex}>
                {jsonLineTokens(line).map((token, tokenIndex) => (
                  <span className={token.kind ? `route-editor-json-${token.kind}` : undefined} key={tokenIndex}>{token.text}</span>
                ))}
              </span>
            ))}</pre>
          </div>
          <div className="route-editor-aside-note"><ShieldCheck size={17}/><p>This preview shows the native Ocelot route configuration. Plugin contributions are resolved by the backend when the Draft and Snapshot are built.</p></div>
        </aside>
        <div className="gc-savebar route-editor-savebar">
          <div><strong>Save Route as Draft</strong><small>Save this configuration as a Draft. It will not affect running Gateway Nodes until a Snapshot is published.</small></div>
          <div>
            <button type="button" className="gc-button gc-button--secondary" onClick={onClose} disabled={pending || validating}>Cancel</button>
            <button type="submit" className="gc-button gc-button--primary" disabled={pending || validating}>
              {validating ? 'Validating…' : pending ? 'Saving…' : 'Save to draft'} <Check size={14}/>
            </button>
          </div>
        </div>
      </form>
    </section>
  </div>
}

function RouteError({ title, message, retry }: { title: string; message: string; retry?: () => void }) {
  return <div className="route-empty-state"><AlertCircle size={20} /><strong>{title}</strong><p>{message}</p>{retry && <button className="service-button service-button--secondary" onClick={retry}><RefreshCw size={14} />Try again</button>}</div>
}

export function RoutesPage() {
  const { environment } = useEnvironment()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [status, setStatus] = useState('all')
  const [serviceId, setServiceId] = useState('')
  const servicesQuery = useQuery({
    queryKey: environment ? environmentQueryKeys.services(environment, 'route-filter') : ['environment', null, 'services', 'route-filter'],
    queryFn: ({ signal }) => getServices({ page: 1, pageSize: 100 }, signal),
    enabled: Boolean(environment),
  })
  const routesQuery = useQuery({
    queryKey: ['environment', environment, 'routes', page, PAGE_SIZE, search, status, serviceId],
    queryFn: ({ signal }) => getRoutes({ page, pageSize: PAGE_SIZE, search: search || undefined, serviceId: serviceId || undefined, isEnabled: status === 'all' ? undefined : status === 'enabled' }, signal),
    enabled: Boolean(environment),
  })
  const result = routesQuery.data
  const totalPages = Math.max(1, Math.ceil((result?.totalCount ?? 0) / PAGE_SIZE))
  const services = servicesQuery.data?.services.map(service => ({ id: service.id, name: service.name })) ?? []

  return <div className="page-content routes-page">
    <div className="page-heading routes-heading">
      <div><div className="eyebrow">GATEWAY MANAGEMENT</div><h1>Routes</h1><p>Define request matching and forwarding rules across your downstream Services.</p></div>
      <button className="service-button service-button--primary" disabled={!environment || !services.length} onClick={() => navigate('/routes/new')}><Plus size={16} />Create Route</button>
    </div>
    {!environment ? <RouteError title="No Environment selected" message="Select an Environment in Settings before managing Routes." /> :
      <section className="route-inventory-panel">
        <div className="route-toolbar">
          <label className="route-search"><Search size={16} /><input value={search} onChange={event => { setSearch(event.target.value); setPage(1) }} placeholder="Search route key or path…" /></label>
          <label className="route-filter"><span>Service</span><select value={serviceId} onChange={event => { setServiceId(event.target.value); setPage(1) }}><option value="">All Services</option>{services.map(service => <option key={service.id} value={service.id}>{service.name}</option>)}</select><ChevronDown size={14} /></label>
          <label className="route-filter"><span>Status</span><select value={status} onChange={event => { setStatus(event.target.value); setPage(1) }}><option value="all">All states</option><option value="enabled">Enabled</option><option value="disabled">Disabled</option></select><ChevronDown size={14} /></label>
        </div>
        {routesQuery.isPending ? <div className="route-loading"><span className="gateway-loader" />Loading Routes…</div> :
          routesQuery.isError ? <RouteError title="Routes could not be loaded" message={routesQuery.error instanceof Error ? routesQuery.error.message : 'The Route inventory is unavailable.'} retry={() => void routesQuery.refetch()} /> :
          result?.routes.length ? <>
            <div className="route-table-scroll"><table className="route-table"><thead><tr><th>Route</th><th>Service</th><th>Downstream</th><th>State</th><th>Configuration</th><th /></tr></thead><tbody>
              {result.routes.map(route => <tr key={route.id}>
                <td><Link className="route-name-link" to={`/routes/${encodeURIComponent(route.id)}`}><strong>{route.key}</strong><span>{route.method} · {route.upstreamPath}</span></Link></td>
                <td><span className="route-service-id">{services.find(service => service.id === route.serviceId)?.name ?? route.serviceId}</span></td>
                <td><code>{route.downstreamTargets.map(target => `${target.host}:${target.port}`).join(', ') || '—'}</code></td>
                <td><span className={`route-status ${route.isEnabled ? 'is-enabled' : 'is-disabled'}`}><i />{route.isEnabled ? 'Enabled' : 'Disabled'}</span></td>
                <td><span className={`service-state-pill ${route.isDraft ? 'service-state-pill--draft' : 'service-state-pill--captured'}`}><i />{route.isDraft ? 'Draft changes' : 'Captured'}</span></td>
                <td><Link className="route-open-link" to={`/routes/${encodeURIComponent(route.id)}`}>Details <ArrowRight size={14} /></Link></td>
              </tr>)}
            </tbody></table></div>
            <div className="route-pagination"><span>Showing {Math.min((page - 1) * PAGE_SIZE + 1, result.totalCount)}–{Math.min(page * PAGE_SIZE, result.totalCount)} of {result.totalCount} Routes</span><div><button className="service-button service-button--secondary service-button--small" disabled={page <= 1} onClick={() => setPage(current => current - 1)}>Previous</button><span>Page {page} of {totalPages}</span><button className="service-button service-button--secondary service-button--small" disabled={page >= totalPages} onClick={() => setPage(current => current + 1)}>Next</button></div></div>
          </> : <div className="route-empty-state"><GitBranch size={22} /><strong>No Routes found</strong><p>{search || serviceId || status !== 'all' ? 'Try adjusting the filters.' : 'Create your first Route to connect an incoming request to a downstream Service.'}</p><button className="service-button service-button--primary" disabled={!services.length} onClick={() => navigate('/routes/new')}><Plus size={15} />Create Route</button></div>}
      </section>}
  </div>
}

export function RouteCreatePage() {
  const { environment } = useEnvironment()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const servicesQuery = useQuery({
    queryKey: environment ? environmentQueryKeys.services(environment, 'route-create') : ['environment', null, 'services', 'route-create'],
    queryFn: ({ signal }) => getServices({ page: 1, pageSize: 100 }, signal),
    enabled: Boolean(environment),
  })
  const createMutation = useMutation({
    mutationFn: createRoute,
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['environment', environment, 'routes'] }),
        queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] }),
      ])
      navigate('/routes', { replace: true })
    },
  })
  const services = servicesQuery.data?.services ?? []

  if (!environment) return <div className="page-content"><RouteError title="No Environment selected" message="Select an Environment in Settings before creating a Route." /></div>
  if (servicesQuery.isPending) return <div className="page-content"><div className="route-loading"><span className="gateway-loader" />Loading Services…</div></div>
  if (servicesQuery.isError) return <div className="page-content"><RouteError title="Services could not be loaded" message={servicesQuery.error instanceof Error ? servicesQuery.error.message : 'The Service list is unavailable.'} retry={() => void servicesQuery.refetch()} /></div>
  if (!services.length) return <div className="page-content"><RouteError title="A Service is required" message="Create a Service before adding a Route." /></div>

  return <RouteForm
    initial={emptyRequest(services[0].id, services[0].downstreamTargets)}
    services={services}
    pending={createMutation.isPending}
    error={createMutation.error instanceof Error ? createMutation.error.message : null}
    standalone
    onClose={() => navigate('/routes')}
    onSubmit={request => createMutation.mutate(request)}
  />
}

export function RouteEditPage() {
  const { routeId = '' } = useParams()
  const navigate = useNavigate()
  const { environment } = useEnvironment()
  const queryClient = useQueryClient()
  const routeQuery = useQuery({
    queryKey: ['environment', environment, 'routes', 'detail', routeId],
    queryFn: ({ signal }) => getRoute(routeId, signal),
    enabled: Boolean(environment && routeId),
  })
  const servicesQuery = useQuery({
    queryKey: environment ? environmentQueryKeys.services(environment, 'route-edit') : ['environment', null, 'services', 'route-edit'],
    queryFn: ({ signal }) => getServices({ page: 1, pageSize: 100 }, signal),
    enabled: Boolean(environment),
  })
  const updateMutation = useMutation({
    mutationFn: (request: RouteWriteRequest) => updateRoute(routeId, request),
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['environment', environment, 'routes'] }),
        queryClient.invalidateQueries({ queryKey: ['environment', environment, 'routes', 'detail', routeId] }),
        queryClient.invalidateQueries({ queryKey: ['environment', environment, 'routes', routeId] }),
        queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] }),
      ])
      navigate(`/routes/${encodeURIComponent(routeId)}`, { replace: true })
    },
  })
  const route = routeQuery.data
  const services = servicesQuery.data?.services ?? []

  if (!environment) return <div className="page-content"><RouteError title="No Environment selected" message="Select an Environment in Settings before editing a Route." /></div>
  if (routeQuery.isPending || servicesQuery.isPending) return <div className="page-content"><div className="route-loading"><span className="gateway-loader" />Loading Route editor…</div></div>
  if (routeQuery.isError || !route) return <div className="page-content"><RouteError title="Route could not be loaded" message={routeQuery.error instanceof Error ? routeQuery.error.message : 'The Route may not exist or you may not have permission to read it.'} retry={() => void routeQuery.refetch()} /></div>
  if (servicesQuery.isError) return <div className="page-content"><RouteError title="Services could not be loaded" message={servicesQuery.error instanceof Error ? servicesQuery.error.message : 'The Service list is unavailable.'} retry={() => void servicesQuery.refetch()} /></div>

  return <RouteForm
    initial={fromRoute(route)}
    validationRouteId={routeId}
    services={services}
    pending={updateMutation.isPending}
    error={updateMutation.error instanceof Error ? updateMutation.error.message : null}
    standalone
    onClose={() => navigate(`/routes/${encodeURIComponent(routeId)}`)}
    onSubmit={request => updateMutation.mutate(request)}
  />
}

export function RouteDetailPage() {
  const { routeId = '' } = useParams()
  const navigate = useNavigate()
  const { environment } = useEnvironment()
  const queryClient = useQueryClient()
  const [actionError, setActionError] = useState<string | null>(null)
  const [deleteConfirm, setDeleteConfirm] = useState(false)
  const [jsonMode, setJsonMode] = useState<'preview' | 'effective'>('preview')
  const routeQuery = useQuery({
    queryKey: ['environment', environment, 'routes', 'detail', routeId],
    queryFn: ({ signal }) => getRoute(routeId, signal),
    enabled: Boolean(environment && routeId),
  })
  const servicesQuery = useQuery({
    queryKey: environment ? environmentQueryKeys.services(environment, 'route-filter') : ['environment', null, 'services', 'route-filter'],
    queryFn: ({ signal }) => getServices({ page: 1, pageSize: 100 }, signal),
    enabled: Boolean(environment),
  })
  const jsonQuery = useQuery({
    queryKey: ['environment', environment, 'routes', routeId, jsonMode],
    queryFn: ({ signal }) => jsonMode === 'preview' ? getRoutePreview(routeId, signal) : getEffectiveRoute(routeId, signal),
    enabled: Boolean(environment && routeId),
  })
  const refresh = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['environment', environment, 'routes'] }),
      queryClient.invalidateQueries({ queryKey: ['environment', environment, 'routes', 'detail', routeId] }),
      queryClient.invalidateQueries({ queryKey: ['environment', environment, 'routes', routeId] }),
    ])
  }
  const actionMutation = useMutation({
    mutationFn: (action: 'enable' | 'disable' | 'delete') => action === 'delete' ? deleteRoute(routeId) : setRouteEnabled(routeId, action === 'enable'),
    onSuccess: async (_result, action) => {
      setActionError(null)
      await queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] })
      if (action === 'delete') { await queryClient.invalidateQueries({ queryKey: ['environment', environment, 'routes'] }); navigate('/routes', { replace: true }) }
      else await refresh()
    },
    onError: error => setActionError(error instanceof Error ? error.message : 'Route operation failed.'),
  })
  const route = routeQuery.data
  const services = servicesQuery.data?.services.map(service => ({ id: service.id, name: service.name })) ?? []

  return <div className="page-content route-detail-page">
    <div className="route-detail-back"><Link to="/routes"><ArrowLeft size={15} />Route inventory</Link></div>
    {!environment ? <RouteError title="No Environment selected" message="Select an Environment in Settings before loading Route details." /> :
      routeQuery.isPending ? <div className="route-loading"><span className="gateway-loader" />Loading Route…</div> :
      routeQuery.isError || !route ? <RouteError title="Route could not be loaded" message={routeQuery.error instanceof Error ? routeQuery.error.message : 'The Route may not exist or you may not have permission to read it.'} retry={() => void routeQuery.refetch()} /> :
      <>
        <div className="page-heading route-detail-heading"><div><div className="eyebrow">GATEWAY MANAGEMENT / ROUTE DETAILS</div><h1>{route.key}</h1><p>{route.method} · {route.upstreamPath}{route.host ? ` · ${route.host}` : ''}</p></div>
          <div className="route-detail-actions"><RouteState enabled={route.isEnabled} draft={route.isDraft} /><button className="service-button service-button--secondary" onClick={() => navigate(`/routes/${encodeURIComponent(routeId)}/edit`)}>Edit Route</button><button className={`service-button ${route.isEnabled ? 'service-button--danger' : 'service-button--primary'}`} disabled={actionMutation.isPending} onClick={() => actionMutation.mutate(route.isEnabled ? 'disable' : 'enable')}>{route.isEnabled ? 'Disable' : 'Enable'}</button><button className="service-button service-button--danger" onClick={() => setDeleteConfirm(true)}><Trash2 size={14} />Delete</button></div>
        </div>
        <section className="route-identity-panel"><div className="route-identity-icon"><GitBranch size={21} /></div><div><span>ROUTE ID</span><strong className="font-mono">{route.id}</strong></div><div><span>SERVICE</span><strong>{services.find(service => service.id === route.serviceId)?.name ?? route.serviceId}</strong></div><div><span>Created</span><strong>{dateLabel(route.createdAt)}</strong></div><div><span>Last updated</span><strong>{dateLabel(route.updatedAt)}</strong></div></section>
        {actionError && <div className="service-form-error" role="alert"><AlertCircle size={15} />{actionError}</div>}
        <div className="route-detail-grid">
          <section className="route-detail-card"><div className="route-detail-card-head"><div><span className="eyebrow">REQUEST MATCHING</span><h2>Upstream</h2></div></div><dl><div><dt>HTTP method</dt><dd><span className="route-method">{route.method}</span></dd></div><div><dt>Path</dt><dd><code>{route.upstreamPath}</code></dd></div><div><dt>Host</dt><dd>{route.host || 'Any host'}</dd></div><div><dt>Priority</dt><dd>{route.priority}</dd></div><div><dt>Case sensitive</dt><dd>{route.routeIsCaseSensitive ? 'Yes' : 'No'}</dd></div></dl></section>
          <section className="route-detail-card"><div className="route-detail-card-head"><div><span className="eyebrow">FORWARDING</span><h2>Downstream targets</h2></div><span>{route.downstreamTargets.length} target(s)</span></div><div className="route-target-list">{route.downstreamTargets.map((target, index) => <div key={index}><span>{target.scheme.toUpperCase()}</span><strong>{target.host}:{target.port}</strong><code>{target.path}</code></div>)}</div></section>
          <section className="route-detail-card"><div className="route-detail-card-head"><div><span className="eyebrow">SERVICE ROUTE PLUGINS</span><h2>Plugin bindings</h2></div><span>{route.pluginBindings.length} binding(s)</span></div>{route.pluginBindings.length ? <div className="route-plugin-list">{route.pluginBindings.map(binding => <div key={binding.pluginId}><strong>{binding.pluginId}</strong><span>{binding.required ? 'Required' : 'Optional'}</span><small>{binding.activation}</small></div>)}</div> : <p className="route-muted">No Plugin bindings are configured on this Route.</p>}</section>
          <section className="route-detail-card route-json-card"><div className="route-detail-card-head"><div><span className="eyebrow">OC ELOT CONFIGURATION</span><h2>{jsonMode === 'preview' ? 'Route preview' : 'Effective route'}</h2></div><div className="route-json-tabs"><button className={jsonMode === 'preview' ? 'is-active' : ''} onClick={() => setJsonMode('preview')}>Preview</button><button className={jsonMode === 'effective' ? 'is-active' : ''} onClick={() => setJsonMode('effective')}>Effective</button></div></div>{jsonQuery.isPending ? <div className="route-loading"><span className="gateway-loader" />Building configuration…</div> : jsonQuery.isError ? <RouteError title="Configuration unavailable" message={jsonQuery.error instanceof Error ? jsonQuery.error.message : 'The API could not build this configuration.'} retry={() => void jsonQuery.refetch()} /> : <pre className="route-json-code"><code>{formatOcelotJson(jsonQuery.data?.ocelotJson)}</code></pre>}</section>
        </div>
        <div className="service-integrity-note"><Clock3 size={16} /><p><strong>Route changes require a new Snapshot and Publication.</strong> Saving desired configuration does not change the Release currently executed by Gateway Nodes.</p></div>
      </>}
    {deleteConfirm && route && <div className="route-dialog-backdrop"><section className="service-confirm-dialog" role="alertdialog" aria-modal="true"><div className="service-confirm-icon"><Trash2 size={20} /></div><h2>Delete {route.key}?</h2><p>This permanently removes the Route from the selected Environment. Gateway Nodes continue executing the currently published Snapshot until a new Publication is applied.</p><div className="service-dialog-actions"><button className="service-button service-button--secondary" onClick={() => setDeleteConfirm(false)}>Cancel</button><button className="service-button service-button--danger" disabled={actionMutation.isPending} onClick={() => actionMutation.mutate('delete')}>Delete Route</button></div></section></div>}
  </div>
}
