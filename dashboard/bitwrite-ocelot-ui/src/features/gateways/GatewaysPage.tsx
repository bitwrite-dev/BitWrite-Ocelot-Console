import { useMemo, useState } from 'react'
import { Link } from 'react-router-dom'
import type { FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  AlertCircle, ArrowLeft, ArrowRight, Clock3, Plus, RadioTower,
  RefreshCw, Server, X,
} from 'lucide-react'

import { createGateway, getGateways } from '../../api/gateways'
import { environmentQueryKeys } from '../../api/query-keys'
import { useEnvironment } from '../../app/environment-context'

const PAGE_SIZE = 10

function formatDate(value: string | null): string {
  if (!value) return 'Never reported'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return 'Unknown'
  return new Intl.DateTimeFormat(undefined, {
    dateStyle: 'medium',
    timeStyle: 'short',
  }).format(date)
}

function GatewayStatus({ status }: { status: string }) {
  return (
    <span className="gateway-status">
      <span className="gateway-status__dot" />
      {status || 'Unknown'}
    </span>
  )
}

export function GatewaysPage() {
  const queryClient = useQueryClient()
  const { environment } = useEnvironment()
  const [page, setPage] = useState(1)
  const [registerOpen, setRegisterOpen] = useState(false)
  const [name, setName] = useState('')
  const [gatewayId, setGatewayId] = useState('')
  const [description, setDescription] = useState('')
  const [formError, setFormError] = useState<string | null>(null)

  const gatewaysQuery = useQuery({
    queryKey: environment ? [...environmentQueryKeys.gateways(environment), page, PAGE_SIZE] : ['environment', null, 'gateways', page, PAGE_SIZE],
    queryFn: ({ signal }) => getGateways({ page, pageSize: PAGE_SIZE }, signal),
    enabled: Boolean(environment),
  })

  const createMutation = useMutation({
    mutationFn: createGateway,
    onSuccess: async () => {
      setRegisterOpen(false)
      setName('')
      setGatewayId('')
      setDescription('')
      setFormError(null)
      setPage(1)
      if (environment) await queryClient.invalidateQueries({ queryKey: environmentQueryKeys.gateways(environment) })
    },
    onError: (error) => {
      setFormError(error instanceof Error ? error.message : 'Gateway registration failed.')
    },
  })

  const result = gatewaysQuery.data
  const totalPages = Math.max(1, Math.ceil((result?.totalCount ?? 0) / PAGE_SIZE))
  const visibleRange = useMemo(() => {
    if (!result || result.totalCount === 0) return '0'
    const first = (result.page - 1) * result.pageSize + 1
    const last = first + result.gateways.length - 1
    return `${first}–${last}`
  }, [result])

  function submitRegistration(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setFormError(null)
    createMutation.mutate({
      name: name.trim(),
      gatewayId: gatewayId.trim() || null,
      description: description.trim() || null,
    })
  }

  return (
    <div className="page-content gateways-page">
      <div className="page-heading gateways-heading">
        <div>
          <div className="eyebrow">GATEWAY MANAGEMENT</div>
          <h1>Gateways</h1>
          <p>Registered Gateway Node identities and their latest reported status.</p>
        </div>
        <div className="gateways-heading-actions">
          <button
            className="gateway-button gateway-button--secondary"
            type="button"
            onClick={() => void gatewaysQuery.refetch()}
            disabled={gatewaysQuery.isFetching}
          >
            <RefreshCw size={15} className={gatewaysQuery.isFetching ? 'gateway-spin' : ''} />
            Refresh
          </button>
          <button
            className="gateway-button gateway-button--primary"
            type="button"
            onClick={() => setRegisterOpen(true)}
            disabled={!environment}
            title={!environment ? 'Select an Environment in Settings first' : undefined}
          >
            <Plus size={16} />
            Register Gateway
          </button>
        </div>
      </div>

      <section className="gateway-overview-strip" aria-label="Gateway inventory summary">
        <div className="gateway-overview-icon"><RadioTower size={18} /></div>
        <div className="gateway-overview-copy">
          <strong>{result ? result.totalCount.toLocaleString() : '—'} Gateway identities</strong>
          <span>Control Plane registry</span>
        </div>
        <div className="gateway-overview-divider" />
        <div className="gateway-overview-meta">
          <span>Showing</span>
          <strong>{visibleRange}{result ? ` of ${result.totalCount.toLocaleString()}` : ''}</strong>
        </div>
        <div className="gateway-overview-meta gateway-overview-meta--right">
          <span>Page</span>
          <strong>{result?.page ?? page} / {totalPages}</strong>
        </div>
      </section>

      <section className="gateway-table-panel">
        <div className="gateway-panel-heading">
          <div>
            <h2>Gateway inventory</h2>
            <p>Each record represents one provisioned Gateway Node identity.</p>
          </div>
          {result && <span className="gateway-count">{result.totalCount.toLocaleString()} total</span>}
        </div>

        {!environment ? (
          <div className="gateway-state">
            <div className="gateway-state-icon"><AlertCircle size={20} /></div>
            <strong>No Environment selected</strong>
            <span>Choose an Environment in Settings before loading Gateway inventory.</span>
            <Link className="gateway-button gateway-button--primary" to="/settings">Open Settings</Link>
          </div>
        ) : gatewaysQuery.isPending ? (
          <div className="gateway-state" role="status">
            <span className="gateway-loader" />
            <strong>Loading Gateway inventory</strong>
            <span>Retrieving registered Gateway identities…</span>
          </div>
        ) : gatewaysQuery.isError ? (
          <div className="gateway-state gateway-state--error" role="alert">
            <div className="gateway-state-icon"><AlertCircle size={20} /></div>
            <strong>Gateway inventory could not be loaded</strong>
            <span>{gatewaysQuery.error instanceof Error ? gatewaysQuery.error.message : 'An unexpected error occurred.'}</span>
            <button className="gateway-button gateway-button--secondary" type="button" onClick={() => void gatewaysQuery.refetch()}>
              <RefreshCw size={14} /> Try again
            </button>
          </div>
        ) : result && result.gateways.length === 0 ? (
          <div className="gateway-state">
            <div className="gateway-state-icon"><Server size={21} /></div>
            <strong>No Gateway identities yet</strong>
            <span>Register a Gateway identity to begin managing this Gateway Node.</span>
            <button className="gateway-button gateway-button--primary" type="button" onClick={() => setRegisterOpen(true)} disabled={!environment}>
              <Plus size={15} /> Register Gateway
            </button>
          </div>
        ) : (
          <>
            <div className="gateway-table-scroll">
              <table className="gateway-table">
                <thead>
                  <tr>
                    <th scope="col">Gateway</th>
                    <th scope="col">Gateway ID</th>
                    <th scope="col">Reported status</th>
                    <th scope="col">Last heartbeat</th>
                    <th scope="col">Registered</th>
                  </tr>
                </thead>
                <tbody>
                  {result?.gateways.map((gateway) => (
                    <tr key={gateway.id}>
                      <td>
                        <div className="gateway-name-cell">
                          <span className="gateway-row-icon"><RadioTower size={16} /></span>
                          <span className="gateway-name-copy">
                            <Link className="gateway-detail-link" to={`/gateways/${encodeURIComponent(gateway.id)}`}><strong>{gateway.name}</strong></Link>
                            <span>{gateway.description || 'No description provided'}</span>
                          </span>
                        </div>
                      </td>
                      <td><code className="gateway-id">{gateway.id}</code></td>
                      <td><GatewayStatus status={gateway.status} /></td>
                      <td>
                        <span className={gateway.lastHeartbeat ? 'gateway-heartbeat' : 'gateway-heartbeat gateway-heartbeat--empty'}>
                          <Clock3 size={13} />
                          {formatDate(gateway.lastHeartbeat)}
                        </span>
                      </td>
                      <td><span className="gateway-date">{formatDate(gateway.createdAt)}</span></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div className="gateway-table-footer">
              <span>Showing {visibleRange} of {result?.totalCount.toLocaleString() ?? 0} Gateway identities</span>
              <div className="gateway-pagination">
                <button
                  className="gateway-page-button"
                  type="button"
                  aria-label="Previous page"
                  disabled={page <= 1 || gatewaysQuery.isFetching}
                  onClick={() => setPage((current) => Math.max(1, current - 1))}
                >
                  <ArrowLeft size={15} />
                </button>
                <span>Page <strong>{result?.page ?? page}</strong> of <strong>{totalPages}</strong></span>
                <button
                  className="gateway-page-button"
                  type="button"
                  aria-label="Next page"
                  disabled={page >= totalPages || gatewaysQuery.isFetching}
                  onClick={() => setPage((current) => Math.min(totalPages, current + 1))}
                >
                  <ArrowRight size={15} />
                </button>
              </div>
            </div>
          </>
        )}
      </section>

      <div className="gateway-integrity-note">
        <div className="gateway-integrity-mark"><Clock3 size={15} /></div>
        <p><strong>Reported state is not a health guarantee.</strong> Status and heartbeat are the values reported by the Gateway API. A missing heartbeat is shown as “Never reported”; no health or synchronization state is inferred here.</p>
      </div>

      {registerOpen && environment && (
        <div className="gateway-dialog-backdrop" role="presentation" onMouseDown={(event) => {
          if (event.target === event.currentTarget && !createMutation.isPending) setRegisterOpen(false)
        }}>
          <section className="gateway-dialog" role="dialog" aria-modal="true" aria-labelledby="gateway-dialog-title">
            <div className="gateway-dialog-heading">
              <div>
                <span className="eyebrow">GATEWAY MANAGEMENT</span>
                <h2 id="gateway-dialog-title">Register Gateway</h2>
                <p>Create a retained identity for one provisioned Gateway Node.</p>
              </div>
              <button className="gateway-dialog-close" type="button" aria-label="Close dialog" disabled={createMutation.isPending} onClick={() => setRegisterOpen(false)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={submitRegistration}>
              <label className="gateway-field">
                <span>Gateway name <i>Required</i></span>
                <input autoFocus required maxLength={200} value={name} onChange={(event) => setName(event.target.value)} placeholder="e.g. payments-gateway-01" />
              </label>
              <label className="gateway-field">
                <span>Gateway ID <i>Optional</i></span>
                <input maxLength={200} value={gatewayId} onChange={(event) => setGatewayId(event.target.value)} placeholder="Generated if left empty" />
                <small>Provide a stable identity only when it is provisioned externally.</small>
              </label>
              <label className="gateway-field">
                <span>Description <i>Optional</i></span>
                <textarea maxLength={1000} rows={3} value={description} onChange={(event) => setDescription(event.target.value)} placeholder="Purpose or deployment location" />
              </label>
              {formError && <div className="gateway-form-error" role="alert"><AlertCircle size={15} />{formError}</div>}
              <div className="gateway-dialog-actions">
                <button className="gateway-button gateway-button--secondary" type="button" disabled={createMutation.isPending} onClick={() => setRegisterOpen(false)}>Cancel</button>
                <button className="gateway-button gateway-button--primary" type="submit" disabled={!name.trim() || createMutation.isPending}>
                  {createMutation.isPending ? <span className="gateway-button-loader" /> : <Plus size={15} />}
                  Register Gateway
                </button>
              </div>
            </form>
          </section>
        </div>
      )}
    </div>
  )
}
