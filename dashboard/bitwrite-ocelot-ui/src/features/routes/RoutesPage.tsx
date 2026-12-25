import { useMemo, useState } from 'react'
import type { FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  AlertCircle, ArrowLeft, ArrowRight, Check, ChevronDown, Clock3, Code2,
  GitBranch, Plus, RefreshCw, Search, Server, Trash2, X,
} from 'lucide-react'

import { createRoute, deleteRoute, getEffectiveRoute, getRoute, getRoutePreview, getRoutes, setRouteEnabled, updateRoute, validateRoute } from '../../api/routes'
import type { RouteRecord, RouteWriteRequest, RouteValidationResponse } from '../../api/routes'
import { getServices } from '../../api/services'
import { environmentQueryKeys } from '../../api/query-keys'
import { useEnvironment } from '../../app/environment-context'

const PAGE_SIZE = 10
const methods = ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'HEAD', 'OPTIONS', '*']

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

function emptyRequest(serviceId: string): RouteWriteRequest {
  return {
    key: '', method: 'GET', upstreamPath: '/', host: null, serviceId, downstreamTargets: [{ host: '', port: 8080, scheme: 'http', path: '/' }],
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
    authorizationOptions: route.authorizationOptions, rateLimitOptions: route.rateLimitOptions, qosOptions: route.qosOptions,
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

function RouteForm({ initial, services, pending, error, onClose, onSubmit }: {
  initial: RouteWriteRequest
  services: { id: string; name: string }[]
  pending: boolean
  error: string | null
  onClose: () => void
  onSubmit: (request: RouteWriteRequest) => void
}) {
  const [form, setForm] = useState(initial)
  const [validation, setValidation] = useState<string | null>(null)
  const [step, setStep] = useState(0)
  const [targets, setTargets] = useState(initial.downstreamTargets.map(target => ({ ...target, port: String(target.port) })))
  const [validationResult, setValidationResult] = useState<RouteValidationResponse | null>(null)
  const [validating, setValidating] = useState(false)

  function set<K extends keyof RouteWriteRequest>(key: K, value: RouteWriteRequest[K]) {
    setForm(current => ({ ...current, [key]: value }))
  }

  function buildRequest(): RouteWriteRequest | null {
    const parsedTargets = targets.map((target, index) => {
      const port = Number(target.port)
      if (!target.host.trim() || !Number.isInteger(port) || port < 1 || port > 65535) {
        setValidation(`Downstream target ${index + 1} needs a host and a valid port.`)
        return null
      }
      return { host: target.host.trim(), port, scheme: target.scheme, path: target.path || '/' }
    })
    if (parsedTargets.some(target => target === null)) return null
    if (!form.key.trim() || !form.upstreamPath.trim() || !form.serviceId) {
      setValidation('Route key, upstream path and Service are required.')
      return null
    }
    setValidation(null)
    return { ...form, key: form.key.trim(), upstreamPath: form.upstreamPath.trim(), host: form.host?.trim() || null, downstreamTargets: parsedTargets as NonNullable<(typeof parsedTargets)[number]>[] }
  }

  async function checkDraft() {
    const request = buildRequest()
    if (!request) return
    setValidating(true)
    setValidationResult(null)
    try {
      const result = await validateRoute(request)
      setValidationResult(result)
      if (result.isValid) setStep(2)
    } catch (reason) {
      setValidation(reason instanceof Error ? reason.message : 'Route validation failed.')
    } finally {
      setValidating(false)
    }
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (step < 2) {
      if (step === 0) setStep(1)
      else void checkDraft()
      return
    }
    const request = buildRequest()
    if (request) onSubmit(request)
  }

  return <div className="route-dialog-backdrop" role="presentation" onMouseDown={event => {
    if (event.target === event.currentTarget && !pending && !validating) onClose()
  }}>
    <section className="route-dialog" role="dialog" aria-modal="true" aria-labelledby="route-form-title">
      <div className="route-dialog-head">
        <div><span className="eyebrow">ROUTE CONFIGURATION</span><h2 id="route-form-title">{initial.key ? 'Edit Route' : 'Create Route'}</h2><p>Define how an incoming request is matched and forwarded to its downstream Service.</p></div>
        <button className="service-icon-button" type="button" aria-label="Close" disabled={pending || validating} onClick={onClose}><X size={18} /></button>
      </div>
      <div className="route-steps"><span className={step >= 0 ? 'is-current' : ''}>01 <b>Route identity</b></span><i /><span className={step >= 1 ? 'is-current' : ''}>02 <b>Downstream</b></span><i /><span className={step >= 2 ? 'is-current' : ''}>03 <b>Validation</b></span></div>
      <form onSubmit={submit}>
        {step === 0 && <div className="route-form-grid">
          <label className="service-field"><span>Route key <i>Required</i></span><input required maxLength={100} value={form.key} onChange={event => set('key', event.target.value)} placeholder="orders-get" /></label>
          <label className="service-field"><span>HTTP method <i>Required</i></span><select value={form.method} onChange={event => set('method', event.target.value)}>{methods.map(method => <option key={method}>{method}</option>)}</select></label>
          <label className="service-field"><span>Upstream path <i>Required</i></span><input required maxLength={500} value={form.upstreamPath} onChange={event => set('upstreamPath', event.target.value)} placeholder="/api/orders/{id}" /></label>
          <label className="service-field"><span>Host <i>Optional</i></span><input maxLength={100} value={form.host ?? ''} onChange={event => set('host', event.target.value || null)} placeholder="api.example.com" /></label>
          <label className="service-field route-field-wide"><span>Service <i>Required</i></span><select required value={form.serviceId} onChange={event => set('serviceId', event.target.value)}><option value="">Select a Service</option>{services.map(service => <option key={service.id} value={service.id}>{service.name}</option>)}</select></label>
          <label className="service-field"><span>Priority</span><input type="number" min={0} max={1000} value={form.priority} onChange={event => set('priority', Number(event.target.value))} /></label>
          <label className="route-checkbox"><input type="checkbox" checked={form.routeIsCaseSensitive} onChange={event => set('routeIsCaseSensitive', event.target.checked)} /><span>Case-sensitive upstream path</span></label>
        </div>}
        {step === 1 && <div className="route-target-editor">
          <div className="route-target-heading"><div><strong>Downstream targets</strong><p>At least one target is required. The target host and port are resolved by the selected Service configuration.</p></div><button className="service-button service-button--secondary service-button--small" type="button" onClick={() => setTargets(current => [...current, { host: '', port: '8080', scheme: 'http', path: '/' }])}><Plus size={14} />Add target</button></div>
          {targets.map((target, index) => <div className="route-target-row" key={index}>
            <label className="service-field"><span>Scheme</span><select value={target.scheme} onChange={event => setTargets(current => current.map((item, i) => i === index ? { ...item, scheme: event.target.value } : item))}>{['http', 'https', 'grpc', 'grpcs'].map(scheme => <option key={scheme}>{scheme}</option>)}</select></label>
            <label className="service-field"><span>Host</span><input required maxLength={200} value={target.host} onChange={event => setTargets(current => current.map((item, i) => i === index ? { ...item, host: event.target.value } : item))} placeholder="orders.internal" /></label>
            <label className="service-field"><span>Port</span><input required type="number" min={1} max={65535} value={target.port} onChange={event => setTargets(current => current.map((item, i) => i === index ? { ...item, port: event.target.value } : item))} /></label>
            <label className="service-field"><span>Path</span><input maxLength={500} value={target.path} onChange={event => setTargets(current => current.map((item, i) => i === index ? { ...item, path: event.target.value } : item))} /></label>
            <button className="service-icon-button" type="button" aria-label={`Remove target ${index + 1}`} disabled={targets.length === 1} onClick={() => setTargets(current => current.filter((_, i) => i !== index))}><X size={15} /></button>
          </div>)}
        </div>}
        {step === 2 && <div className="route-validation-panel">
          <div className="route-validation-intro"><Check size={18} /><div><strong>Route draft checked</strong><p>The API validated the unsaved route using the same validation rules used by the persisted route.</p></div></div>
          {validationResult?.errors.length ? <div className="route-validation-errors">{validationResult.errors.map((item, i) => <p key={i}><b>{item.field || 'Route'}:</b> {item.message}</p>)}</div> : <p className="route-validation-ok">No validation errors reported.</p>}
          {validationResult?.warnings.map((item, i) => <p className="route-validation-warning" key={i}><b>{item.field || 'Route'}:</b> {item.message}</p>)}
        </div>}
        {(validation || error) && <div className="service-form-error" role="alert"><AlertCircle size={15} />{validation || error}</div>}
        <div className="service-dialog-actions">
          <button className="service-button service-button--secondary" type="button" disabled={pending || validating} onClick={() => step === 0 ? onClose() : setStep(current => current - 1)}>{step === 0 ? 'Cancel' : 'Back'}</button>
          {step < 2 ? <button className="service-button service-button--primary" type="submit" disabled={pending || validating}>{step === 1 ? (validating ? 'Validating…' : 'Validate route') : 'Continue'}<ArrowRight size={15} /></button> :
            <button className="service-button service-button--primary" type="submit" disabled={pending || Boolean(validationResult && !validationResult.isValid)}>{pending ? 'Saving…' : initial.key ? 'Save changes' : 'Create Route'}<Check size={15} /></button>}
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
  const queryClient = useQueryClient()
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [status, setStatus] = useState('all')
  const [serviceId, setServiceId] = useState('')
  const [createOpen, setCreateOpen] = useState(false)
  const [formError, setFormError] = useState<string | null>(null)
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
  const createMutation = useMutation({
    mutationFn: createRoute,
    onSuccess: async () => {
      setCreateOpen(false); setFormError(null); setPage(1)
      await queryClient.invalidateQueries({ queryKey: ['environment', environment, 'routes'] })
    },
    onError: error => setFormError(error instanceof Error ? error.message : 'Route creation failed.'),
  })
  const result = routesQuery.data
  const totalPages = Math.max(1, Math.ceil((result?.totalCount ?? 0) / PAGE_SIZE))
  const services = servicesQuery.data?.services.map(service => ({ id: service.id, name: service.name })) ?? []

  return <div className="page-content routes-page">
    <div className="page-heading routes-heading">
      <div><div className="eyebrow">GATEWAY MANAGEMENT</div><h1>Routes</h1><p>Define request matching and forwarding rules across your downstream Services.</p></div>
      <button className="service-button service-button--primary" disabled={!environment || !services.length} onClick={() => { setFormError(null); setCreateOpen(true) }}><Plus size={16} />Create Route</button>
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
                <td><Link className="route-name-link" to={`/routes/${encodeURIComponent(route.id)}`}><strong>{route.key}</strong><span>{route.method} · {route.upstreamPath}{route.host ? ` · ${route.host}` : ''}</span></Link></td>
                <td><span className="route-service-id">{services.find(service => service.id === route.serviceId)?.name ?? route.serviceId}</span></td>
                <td><code>{route.downstreamTargets.map(target => `${target.host}:${target.port}`).join(', ') || '—'}</code></td>
                <td><span className={`route-status ${route.isEnabled ? 'is-enabled' : 'is-disabled'}`}><i />{route.isEnabled ? 'Enabled' : 'Disabled'}</span></td>
                <td><span className={`service-state-pill ${route.isDraft ? 'service-state-pill--draft' : 'service-state-pill--captured'}`}><i />{route.isDraft ? 'Draft changes' : 'Captured'}</span></td>
                <td><Link className="route-open-link" to={`/routes/${encodeURIComponent(route.id)}`}>Details <ArrowRight size={14} /></Link></td>
              </tr>)}
            </tbody></table></div>
            <div className="route-pagination"><span>Showing {Math.min((page - 1) * PAGE_SIZE + 1, result.totalCount)}–{Math.min(page * PAGE_SIZE, result.totalCount)} of {result.totalCount} Routes</span><div><button className="service-button service-button--secondary service-button--small" disabled={page <= 1} onClick={() => setPage(current => current - 1)}>Previous</button><span>Page {page} of {totalPages}</span><button className="service-button service-button--secondary service-button--small" disabled={page >= totalPages} onClick={() => setPage(current => current + 1)}>Next</button></div></div>
          </> : <div className="route-empty-state"><GitBranch size={22} /><strong>No Routes found</strong><p>{search || serviceId || status !== 'all' ? 'Try adjusting the filters.' : 'Create your first Route to connect an incoming request to a downstream Service.'}</p><button className="service-button service-button--primary" disabled={!services.length} onClick={() => setCreateOpen(true)}><Plus size={15} />Create Route</button></div>}
      </section>}
    {createOpen && <RouteForm initial={emptyRequest(services[0]?.id ?? '')} services={services} pending={createMutation.isPending} error={formError} onClose={() => setCreateOpen(false)} onSubmit={request => createMutation.mutate(request)} />}
  </div>
}

export function RouteDetailPage() {
  const { routeId = '' } = useParams()
  const navigate = useNavigate()
  const { environment } = useEnvironment()
  const queryClient = useQueryClient()
  const [editOpen, setEditOpen] = useState(false)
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
      if (action === 'delete') { await queryClient.invalidateQueries({ queryKey: ['environment', environment, 'routes'] }); navigate('/routes', { replace: true }) }
      else await refresh()
    },
    onError: error => setActionError(error instanceof Error ? error.message : 'Route operation failed.'),
  })
  const updateMutation = useMutation({
    mutationFn: (request: RouteWriteRequest) => updateRoute(routeId, request),
    onSuccess: async () => { setEditOpen(false); await refresh() },
    onError: error => setActionError(error instanceof Error ? error.message : 'Route update failed.'),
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
          <div className="route-detail-actions"><RouteState enabled={route.isEnabled} draft={route.isDraft} /><button className="service-button service-button--secondary" onClick={() => { setActionError(null); setEditOpen(true) }}>Edit Route</button><button className={`service-button ${route.isEnabled ? 'service-button--danger' : 'service-button--primary'}`} disabled={actionMutation.isPending} onClick={() => actionMutation.mutate(route.isEnabled ? 'disable' : 'enable')}>{route.isEnabled ? 'Disable' : 'Enable'}</button><button className="service-button service-button--danger" onClick={() => setDeleteConfirm(true)}><Trash2 size={14} />Delete</button></div>
        </div>
        <section className="route-identity-panel"><div className="route-identity-icon"><GitBranch size={21} /></div><div><span>ROUTE ID</span><strong className="font-mono">{route.id}</strong></div><div><span>SERVICE</span><strong>{services.find(service => service.id === route.serviceId)?.name ?? route.serviceId}</strong></div><div><span>Created</span><strong>{dateLabel(route.createdAt)}</strong></div><div><span>Last updated</span><strong>{dateLabel(route.updatedAt)}</strong></div></section>
        {actionError && <div className="service-form-error" role="alert"><AlertCircle size={15} />{actionError}</div>}
        <div className="route-detail-grid">
          <section className="route-detail-card"><div className="route-detail-card-head"><div><span className="eyebrow">REQUEST MATCHING</span><h2>Upstream</h2></div></div><dl><div><dt>HTTP method</dt><dd><span className="route-method">{route.method}</span></dd></div><div><dt>Path</dt><dd><code>{route.upstreamPath}</code></dd></div><div><dt>Host</dt><dd>{route.host || 'Any host'}</dd></div><div><dt>Priority</dt><dd>{route.priority}</dd></div><div><dt>Case sensitive</dt><dd>{route.routeIsCaseSensitive ? 'Yes' : 'No'}</dd></div></dl></section>
          <section className="route-detail-card"><div className="route-detail-card-head"><div><span className="eyebrow">FORWARDING</span><h2>Downstream targets</h2></div><span>{route.downstreamTargets.length} target(s)</span></div><div className="route-target-list">{route.downstreamTargets.map((target, index) => <div key={index}><span>{target.scheme.toUpperCase()}</span><strong>{target.host}:{target.port}</strong><code>{target.path}</code></div>)}</div></section>
          <section className="route-detail-card"><div className="route-detail-card-head"><div><span className="eyebrow">SERVICE ROUTE PLUGINS</span><h2>Plugin bindings</h2></div><span>{route.pluginBindings.length} binding(s)</span></div>{route.pluginBindings.length ? <div className="route-plugin-list">{route.pluginBindings.map(binding => <div key={binding.pluginId}><strong>{binding.pluginId}</strong><span>{binding.required ? 'Required' : 'Optional'}</span><small>{binding.activation}</small></div>)}</div> : <p className="route-muted">No Plugin bindings are configured on this Route.</p>}</section>
          <section className="route-detail-card route-json-card"><div className="route-detail-card-head"><div><span className="eyebrow">OC ELOT CONFIGURATION</span><h2>{jsonMode === 'preview' ? 'Route preview' : 'Effective route'}</h2></div><div className="route-json-tabs"><button className={jsonMode === 'preview' ? 'is-active' : ''} onClick={() => setJsonMode('preview')}>Preview</button><button className={jsonMode === 'effective' ? 'is-active' : ''} onClick={() => setJsonMode('effective')}>Effective</button></div></div>{jsonQuery.isPending ? <div className="route-loading"><span className="gateway-loader" />Building configuration…</div> : jsonQuery.isError ? <RouteError title="Configuration unavailable" message={jsonQuery.error instanceof Error ? jsonQuery.error.message : 'The API could not build this configuration.'} retry={() => void jsonQuery.refetch()} /> : <pre>{jsonQuery.data?.ocelotJson}</pre>}</section>
        </div>
        <div className="service-integrity-note"><Clock3 size={16} /><p><strong>Route changes require a new Snapshot and Publication.</strong> Saving desired configuration does not change the Release currently executed by Gateway Nodes.</p></div>
      </>}
    {editOpen && route && <RouteForm initial={fromRoute(route)} services={services} pending={updateMutation.isPending} error={actionError} onClose={() => setEditOpen(false)} onSubmit={request => updateMutation.mutate(request)} />}
    {deleteConfirm && route && <div className="route-dialog-backdrop"><section className="service-confirm-dialog" role="alertdialog" aria-modal="true"><div className="service-confirm-icon"><Trash2 size={20} /></div><h2>Delete {route.key}?</h2><p>This permanently removes the Route from the selected Environment. Gateway Nodes continue executing the currently published Snapshot until a new Publication is applied.</p><div className="service-dialog-actions"><button className="service-button service-button--secondary" onClick={() => setDeleteConfirm(false)}>Cancel</button><button className="service-button service-button--danger" disabled={actionMutation.isPending} onClick={() => actionMutation.mutate('delete')}>Delete Route</button></div></section></div>}
  </div>
}
