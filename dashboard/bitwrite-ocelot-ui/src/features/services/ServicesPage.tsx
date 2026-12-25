import { useMemo, useState } from 'react'
import { Link } from 'react-router-dom'
import type { FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  AlertCircle, ArrowLeft, ArrowRight, Boxes, Check, Clock3, Plus,
  RefreshCw, Server, X,
} from 'lucide-react'

import { createService, getServices } from '../../api/services'
import type { CreateServiceRequest, ServiceEndpointRequest } from '../../api/services'
import { environmentQueryKeys } from '../../api/query-keys'
import { useEnvironment } from '../../app/environment-context'

const PAGE_SIZE = 10

function dateLabel(value: string | null | undefined): string {
  if (!value) return '—'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return 'Unknown'
  return new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(date)
}

function ServiceState({ draft }: { draft: boolean }) {
  return (
    <span className={`service-state-pill ${draft ? 'service-state-pill--draft' : 'service-state-pill--captured'}`}>
      <i />{draft ? 'Draft changes' : 'Captured'}
    </span>
  )
}

type EndpointDraft = { host: string; port: string; weight: string }

function ServiceFormDialog({
  title,
  description: intro,
  initialName = '',
  initialDescription = '',
  initialEndpoints = [],
  submitLabel,
  pending,
  error,
  onClose,
  onSubmit,
}: {
  title: string
  description: string
  initialName?: string
  initialDescription?: string
  initialEndpoints?: ServiceEndpointRequest[]
  submitLabel: string
  pending: boolean
  error: string | null
  onClose: () => void
  onSubmit: (request: CreateServiceRequest) => void
}) {
  const [name, setName] = useState(initialName)
  const [description, setDescription] = useState(initialDescription)
  const [endpoints, setEndpoints] = useState<EndpointDraft[]>(initialEndpoints.map(endpoint => ({
    host: endpoint.host, port: String(endpoint.port), weight: String(endpoint.weight),
  })))
  const [validation, setValidation] = useState<string | null>(null)

  function updateEndpoint(index: number, field: keyof EndpointDraft, value: string) {
    setEndpoints(current => current.map((endpoint, item) => item === index ? { ...endpoint, [field]: value } : endpoint))
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const parsed: ServiceEndpointRequest[] = []
    const identities = new Set<string>()
    for (const [index, endpoint] of endpoints.entries()) {
      const port = Number(endpoint.port)
      const weight = Number(endpoint.weight)
      if (!endpoint.host.trim()) {
        setValidation(`Endpoint ${index + 1}: host is required.`)
        return
      }
      if (!Number.isInteger(port) || port < 1 || port > 65535) {
        setValidation(`Endpoint ${index + 1}: port must be between 1 and 65535.`)
        return
      }
      if (!Number.isInteger(weight) || weight < 1 || weight > 1000) {
        setValidation(`Endpoint ${index + 1}: weight must be between 1 and 1000.`)
        return
      }
      const identity = `${endpoint.host.trim().toLowerCase()}:${port}`
      if (identities.has(identity)) {
        setValidation(`Endpoint ${index + 1}: this host and port already exist.`)
        return
      }
      identities.add(identity)
      parsed.push({ host: endpoint.host.trim(), port, weight })
    }
    setValidation(null)
    onSubmit({ name: name.trim(), description: description.trim() || null, downstreamTargets: parsed })
  }

  return (
    <div className="service-dialog-backdrop" role="presentation" onMouseDown={event => {
      if (event.target === event.currentTarget && !pending) onClose()
    }}>
      <section className="service-dialog" role="dialog" aria-modal="true" aria-labelledby="service-dialog-title">
        <div className="service-dialog-heading">
          <div><span className="eyebrow">SERVICE MANAGEMENT</span><h2 id="service-dialog-title">{title}</h2><p>{intro}</p></div>
          <button className="service-icon-button" type="button" aria-label="Close dialog" disabled={pending} onClick={onClose}><X size={18} /></button>
        </div>
        <form onSubmit={submit}>
          <div className="service-form-grid">
            <label className="service-field service-field--wide">
              <span>Service name <i>Required</i></span>
              <input autoFocus required maxLength={200} value={name} onChange={event => setName(event.target.value)} placeholder="e.g. Payments API" />
            </label>
            <label className="service-field service-field--wide">
              <span>Description <i>Optional</i></span>
              <textarea rows={3} maxLength={1000} value={description} onChange={event => setDescription(event.target.value)} placeholder="What this downstream service is responsible for" />
            </label>
          </div>
          <div className="service-endpoint-editor">
            <div className="service-endpoint-editor-heading">
              <div><strong>Downstream endpoints</strong><span>Host, port and load-balancing weight.</span></div>
              <button className="service-button service-button--secondary service-button--small" type="button" onClick={() => setEndpoints(current => [...current, { host: '', port: '', weight: '1' }])}><Plus size={14} /> Add endpoint</button>
            </div>
            {endpoints.length === 0 ? (
              <div className="service-endpoint-empty">No endpoints added. You can add downstream endpoints now or create the Service without them.</div>
            ) : endpoints.map((endpoint, index) => (
              <div className="service-endpoint-row" key={index}>
                <label className="service-field service-endpoint-host"><span>Host</span><input required maxLength={200} value={endpoint.host} onChange={event => updateEndpoint(index, 'host', event.target.value)} placeholder="api.internal.local" /></label>
                <label className="service-field service-endpoint-port"><span>Port</span><input required inputMode="numeric" type="number" min={1} max={65535} value={endpoint.port} onChange={event => updateEndpoint(index, 'port', event.target.value)} placeholder="8080" /></label>
                <label className="service-field service-endpoint-weight"><span>Weight</span><input required inputMode="numeric" type="number" min={1} max={1000} value={endpoint.weight} onChange={event => updateEndpoint(index, 'weight', event.target.value)} /></label>
                <button className="service-icon-button service-endpoint-remove" type="button" aria-label={`Remove endpoint ${index + 1}`} onClick={() => setEndpoints(current => current.filter((_, item) => item !== index))}><X size={16} /></button>
              </div>
            ))}
          </div>
          {(validation || error) && <div className="service-form-error" role="alert"><AlertCircle size={15} />{validation || error}</div>}
          <div className="service-dialog-actions">
            <button className="service-button service-button--secondary" type="button" disabled={pending} onClick={onClose}>Cancel</button>
            <button className="service-button service-button--primary" type="submit" disabled={!name.trim() || pending}>
              {pending ? <span className="service-button-loader" /> : <Check size={15} />}{submitLabel}
            </button>
          </div>
        </form>
      </section>
    </div>
  )
}

export function ServicesPage() {
  const queryClient = useQueryClient()
  const { environment } = useEnvironment()
  const [page, setPage] = useState(1)
  const [createOpen, setCreateOpen] = useState(false)
  const [formError, setFormError] = useState<string | null>(null)

  const servicesQuery = useQuery({
    queryKey: environment ? environmentQueryKeys.services(environment, page, PAGE_SIZE) : ['environment', null, 'services', page, PAGE_SIZE],
    queryFn: ({ signal }) => getServices({ page, pageSize: PAGE_SIZE }, signal),
    enabled: Boolean(environment),
  })

  const createMutation = useMutation({
    mutationFn: createService,
    onSuccess: async () => {
      setCreateOpen(false)
      setFormError(null)
      setPage(1)
      if (environment) await Promise.all([
        queryClient.invalidateQueries({ queryKey: environmentQueryKeys.services(environment) }),
        queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] }),
      ])
    },
    onError: error => setFormError(error instanceof Error ? error.message : 'Service creation failed.'),
  })

  const result = servicesQuery.data
  const totalPages = Math.max(1, Math.ceil((result?.totalCount ?? 0) / PAGE_SIZE))
  const visibleRange = useMemo(() => {
    if (!result || result.totalCount === 0) return '0'
    const first = (result.page - 1) * result.pageSize + 1
    return `${first}–${first + result.services.length - 1}`
  }, [result])

  return (
    <div className="page-content services-page">
      <div className="page-heading services-heading">
        <div><div className="eyebrow">GATEWAY MANAGEMENT</div><h1>Services</h1><p>Manage logical downstream services, their endpoints and the Routes that belong to them.</p></div>
        <div className="services-heading-actions">
          <button className="service-button service-button--secondary" type="button" onClick={() => void servicesQuery.refetch()} disabled={!environment || servicesQuery.isFetching}><RefreshCw size={14} className={servicesQuery.isFetching ? 'service-spin' : ''} />Refresh</button>
          <button className="service-button service-button--primary" type="button" onClick={() => { setFormError(null); setCreateOpen(true) }} disabled={!environment} title={!environment ? 'Select an Environment in Settings first' : undefined}><Plus size={15} />Create Service</button>
        </div>
      </div>

      <section className="service-summary-strip">
        <div className="service-summary-icon"><Boxes size={18} /></div>
        <div className="service-summary-copy"><strong>{result ? result.totalCount.toLocaleString() : '—'} Services</strong><span>Environment service registry</span></div>
        <div className="service-summary-divider" />
        <div className="service-summary-meta"><span>Showing</span><strong>{visibleRange}{result ? ` of ${result.totalCount.toLocaleString()}` : ''}</strong></div>
        <div className="service-summary-meta service-summary-meta--right"><span>Page</span><strong>{result?.page ?? page} / {totalPages}</strong></div>
      </section>

      <section className="service-table-panel">
        <div className="service-panel-heading"><div><h2>Service inventory</h2><p>Services are Environment-scoped and can own multiple downstream endpoints.</p></div>{result && <span className="service-count">{result.totalCount.toLocaleString()} total</span>}</div>
        {!environment ? (
          <div className="service-state"><div className="service-state-icon"><AlertCircle size={20} /></div><strong>No Environment selected</strong><span>Choose an Environment in Settings before loading Services.</span><Link className="service-button service-button--primary" to="/settings">Open Settings</Link></div>
        ) : servicesQuery.isPending ? (
          <div className="service-state" role="status"><span className="gateway-loader" /><strong>Loading Services</strong><span>Retrieving the Environment service inventory…</span></div>
        ) : servicesQuery.isError ? (
          <div className="service-state service-state--error" role="alert"><div className="service-state-icon"><AlertCircle size={20} /></div><strong>Services could not be loaded</strong><span>{servicesQuery.error instanceof Error ? servicesQuery.error.message : 'An unexpected error occurred.'}</span><button className="service-button service-button--secondary" type="button" onClick={() => void servicesQuery.refetch()}><RefreshCw size={14} />Try again</button></div>
        ) : result && result.services.length === 0 ? (
          <div className="service-state"><div className="service-state-icon"><Server size={21} /></div><strong>No Services yet</strong><span>Create a Service to organize downstream endpoints and associate Routes with it.</span><button className="service-button service-button--primary" type="button" onClick={() => setCreateOpen(true)}><Plus size={15} />Create first Service</button></div>
        ) : (
          <>
            <div className="service-table-scroll">
              <table className="service-table">
                <thead><tr><th scope="col">Service</th><th scope="col">Downstream endpoints</th><th scope="col">Configuration</th><th scope="col">Created</th><th scope="col">Last updated</th><th scope="col"><span className="sr-only">Actions</span></th></tr></thead>
                <tbody>{result?.services.map(service => (
                  <tr key={service.id}>
                    <td><div className="service-name-cell"><span className="service-row-icon"><Server size={16} /></span><span className="service-name-copy"><Link to={`/services/${encodeURIComponent(service.id)}`}><strong>{service.name}</strong></Link><span>{service.description || 'No description provided'}</span><code>{service.id}</code></span></div></td>
                    <td><div className="service-endpoint-count"><strong>{service.downstreamTargets.length}</strong><span>{service.downstreamTargets.length === 1 ? 'endpoint' : 'endpoints'}</span></div>{service.downstreamTargets.length > 0 && <div className="service-endpoint-preview">{service.downstreamTargets.slice(0, 2).map(endpoint => <code key={`${endpoint.host}:${endpoint.port}`}>{endpoint.host}:{endpoint.port}</code>)}{service.downstreamTargets.length > 2 && <span>+{service.downstreamTargets.length - 2} more</span>}</div>}</td>
                    <td><ServiceState draft={service.isDraft} /></td>
                    <td><span className="service-date">{dateLabel(service.createdAt)}</span></td>
                    <td><span className="service-date">{dateLabel(service.updatedAt)}</span></td>
                    <td><Link className="service-row-action" to={`/services/${encodeURIComponent(service.id)}`}>View <ArrowRight size={14} /></Link></td>
                  </tr>
                ))}</tbody>
              </table>
            </div>
            <div className="service-table-footer"><span>Showing {visibleRange} of {result?.totalCount.toLocaleString() ?? 0} Services</span><div className="service-pagination"><button className="service-page-button" type="button" aria-label="Previous page" disabled={page <= 1 || servicesQuery.isFetching} onClick={() => setPage(current => Math.max(1, current - 1))}><ArrowLeft size={15} /></button><span>Page <strong>{result?.page ?? page}</strong> of <strong>{totalPages}</strong></span><button className="service-page-button" type="button" aria-label="Next page" disabled={page >= totalPages || servicesQuery.isFetching} onClick={() => setPage(current => Math.min(totalPages, current + 1))}><ArrowRight size={15} /></button></div></div>
          </>
        )}
      </section>

      <div className="service-integrity-note"><Clock3 size={16} /><p><strong>Draft is not published state.</strong> A Service marked as Draft has changes not yet captured by a Snapshot. Gateway Nodes continue to execute the Environment's published Snapshot.</p></div>

      {createOpen && <ServiceFormDialog title="Create Service" description="Define a logical downstream Service and its endpoint pool." submitLabel="Create Service" pending={createMutation.isPending} error={formError} onClose={() => setCreateOpen(false)} onSubmit={request => createMutation.mutate(request)} />}
    </div>
  )
}
