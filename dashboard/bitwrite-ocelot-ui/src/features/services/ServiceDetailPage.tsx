import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import type { FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  AlertCircle, ArrowLeft, Check, Clock3, Edit3,
  GitBranch, RefreshCw, Server, ShieldCheck, Trash2, X,
} from 'lucide-react'

import { deleteService, getService, getServicePluginBindings, getServiceRoutes, removeServicePluginBinding, setServicePluginBinding, updateService } from '../../api/services'
import type { CreateServiceRequest, ServiceEndpointRequest } from '../../api/services'
import { getAllPluginRegistrations, getPluginSettings } from '../../api/plugins'
import { PluginConfigurationEditor } from '../plugins/PluginConfigurationEditor'
import { environmentQueryKeys } from '../../api/query-keys'
import { useEnvironment } from '../../app/environment-context'

function dateLabel(value: string | null | undefined): string {
  if (!value) return '—'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return 'Unknown'
  return new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(date)
}

function ServiceState({ draft }: { draft: boolean }) {
  return <span className={`service-state-pill ${draft ? 'service-state-pill--draft' : 'service-state-pill--captured'}`}><i />{draft ? 'Draft changes' : 'Captured'}</span>
}

function DetailState({ title, message, retry }: { title: string; message: string; retry?: () => void }) {
  return <div className="service-detail-state" role="alert"><AlertCircle size={19} /><div><strong>{title}</strong><p>{message}</p>{retry && <button className="service-button service-button--secondary" type="button" onClick={retry}><RefreshCw size={14} />Retry</button>}</div></div>
}

type EndpointDraft = { host: string; port: string; weight: string }

function EditServiceDialog({
  name: initialName,
  description: initialDescription,
  endpoints: initialEndpoints,
  pending,
  error,
  onClose,
  onSubmit,
}: {
  name: string
  description: string
  endpoints: ServiceEndpointRequest[]
  pending: boolean
  error: string | null
  onClose: () => void
  onSubmit: (request: { name: string; description: string; downstreamTargets: ServiceEndpointRequest[] }) => void
}) {
  const [name, setName] = useState(initialName)
  const [description, setDescription] = useState(initialDescription)
  const [endpoints, setEndpoints] = useState<EndpointDraft[]>(initialEndpoints.map(endpoint => ({ host: endpoint.host, port: String(endpoint.port), weight: String(endpoint.weight) })))
  const [validation, setValidation] = useState<string | null>(null)

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const parsed: ServiceEndpointRequest[] = []
    const identities = new Set<string>()
    for (const [index, endpoint] of endpoints.entries()) {
      const port = Number(endpoint.port), weight = Number(endpoint.weight)
      if (!endpoint.host.trim()) return setValidation(`Endpoint ${index + 1}: host is required.`)
      if (!Number.isInteger(port) || port < 1 || port > 65535) return setValidation(`Endpoint ${index + 1}: port must be between 1 and 65535.`)
      if (!Number.isInteger(weight) || weight < 1 || weight > 1000) return setValidation(`Endpoint ${index + 1}: weight must be between 1 and 1000.`)
      const identity = `${endpoint.host.trim().toLowerCase()}:${port}`
      if (identities.has(identity)) return setValidation(`Endpoint ${index + 1}: this host and port already exist.`)
      identities.add(identity)
      parsed.push({ host: endpoint.host.trim(), port, weight })
    }
    if (initialEndpoints.length > 0 && parsed.length === 0) return setValidation('A Service with existing endpoints must retain at least one endpoint.')
    setValidation(null)
    onSubmit({ name: name.trim(), description: description.trim(), downstreamTargets: parsed })
  }

  return <div className="service-dialog-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget && !pending) onClose() }}>
    <section className="service-dialog" role="dialog" aria-modal="true" aria-labelledby="service-edit-title">
      <div className="service-dialog-heading"><div><span className="eyebrow">SERVICE MANAGEMENT</span><h2 id="service-edit-title">Edit Service</h2><p>Update the Service identity and downstream endpoint pool.</p></div><button className="service-icon-button" type="button" aria-label="Close dialog" disabled={pending} onClick={onClose}><X size={18} /></button></div>
      <form onSubmit={submit}>
        <div className="service-form-grid">
          <label className="service-field service-field--wide"><span>Service name <i>Required</i></span><input autoFocus required maxLength={200} value={name} onChange={event => setName(event.target.value)} /></label>
          <label className="service-field service-field--wide"><span>Description <i>Optional</i></span><textarea rows={3} maxLength={1000} value={description} onChange={event => setDescription(event.target.value)} placeholder="Describe this downstream Service" /></label>
        </div>
        <div className="service-endpoint-editor">
          <div className="service-endpoint-editor-heading"><div><strong>Downstream endpoints</strong><span>Host, port and load-balancing weight.</span></div><button className="service-button service-button--secondary service-button--small" type="button" onClick={() => setEndpoints(current => [...current, { host: '', port: '', weight: '1' }])}><span>+</span>Add endpoint</button></div>
          {endpoints.length === 0 ? <div className="service-endpoint-empty">No downstream endpoints configured.</div> : endpoints.map((endpoint, index) => <div className="service-endpoint-row" key={index}>
            <label className="service-field service-endpoint-host"><span>Host</span><input required maxLength={200} value={endpoint.host} onChange={event => setEndpoints(current => current.map((item, i) => i === index ? { ...item, host: event.target.value } : item))} /></label>
            <label className="service-field service-endpoint-port"><span>Port</span><input required type="number" min={1} max={65535} value={endpoint.port} onChange={event => setEndpoints(current => current.map((item, i) => i === index ? { ...item, port: event.target.value } : item))} /></label>
            <label className="service-field service-endpoint-weight"><span>Weight</span><input required type="number" min={1} max={1000} value={endpoint.weight} onChange={event => setEndpoints(current => current.map((item, i) => i === index ? { ...item, weight: event.target.value } : item))} /></label>
            <button className="service-icon-button service-endpoint-remove" type="button" aria-label={`Remove endpoint ${index + 1}`} disabled={endpoints.length === 1 && initialEndpoints.length > 0} onClick={() => setEndpoints(current => current.filter((_, i) => i !== index))}><X size={16} /></button>
          </div>)}
        </div>
        {initialEndpoints.length > 0 && <p className="service-form-hint">At least one endpoint must remain because the current Service API cannot remove its final endpoint.</p>}
        {(validation || error) && <div className="service-form-error" role="alert"><AlertCircle size={15} />{validation || error}</div>}
        <div className="service-dialog-actions"><button className="service-button service-button--secondary" type="button" disabled={pending} onClick={onClose}>Cancel</button><button className="service-button service-button--primary" type="submit" disabled={!name.trim() || pending}>{pending ? <span className="service-button-loader" /> : <Check size={15} />}Save changes</button></div>
      </form>
    </section>
  </div>
}

export function ServiceDetailPage() {
  const { serviceId = '' } = useParams()
  const navigate = useNavigate()
  const { environment } = useEnvironment()
  const queryClient = useQueryClient()
  const [editOpen, setEditOpen] = useState(false)
  const [deleteOpen, setDeleteOpen] = useState(false)
  const [mutationError, setMutationError] = useState<string | null>(null)

  const serviceQuery = useQuery({
    queryKey: environment ? environmentQueryKeys.services(environment, 'detail', serviceId) : ['environment', null, 'services', 'detail', serviceId],
    queryFn: ({ signal }) => getService(serviceId, signal),
    enabled: Boolean(environment && serviceId),
  })
  const routesQuery = useQuery({
    queryKey: environment ? environmentQueryKeys.services(environment, 'routes', serviceId) : ['environment', null, 'services', 'routes', serviceId],
    queryFn: ({ signal }) => getServiceRoutes(serviceId, signal),
    enabled: Boolean(environment && serviceId && serviceQuery.data),
  })

  const servicePluginBindingsKey = ['environment', environment, 'services', 'plugins', serviceId]
  const servicePluginBindingsQuery = useQuery({
    queryKey: servicePluginBindingsKey,
    queryFn: ({ signal }) => getServicePluginBindings(serviceId, signal),
    enabled: Boolean(environment && serviceId && serviceQuery.data),
  })
  const pluginRegistrationsQuery = useQuery({
    queryKey: ['plugin-registrations', environment, 'all', 100],
    queryFn: ({ signal }) => getAllPluginRegistrations(signal),
    enabled: Boolean(environment),
  })
  const pluginSettingsQuery = useQuery({
    queryKey: ['plugin-settings', environment],
    queryFn: ({ signal }) => getPluginSettings(signal),
    enabled: Boolean(environment),
  })

  const updateMutation = useMutation({
    mutationFn: (request: { name: string; description: string; downstreamTargets: ServiceEndpointRequest[] }) => updateService(serviceId, request),
    onSuccess: async () => {
      setEditOpen(false)
      setMutationError(null)
      if (environment) {
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: environmentQueryKeys.services(environment) }),
          queryClient.invalidateQueries({ queryKey: environmentQueryKeys.services(environment, 'detail', serviceId) }),
          queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] }),
        ])
      }
    },
    onError: error => setMutationError(error instanceof Error ? error.message : 'Service update failed.'),
  })

  const serviceActivationMutation = useMutation({
    mutationFn: ({ pluginId, activation }: { pluginId: string; activation: string }) => {
      const current = servicePluginBindingsQuery.data?.find(binding => binding.pluginId === pluginId)
      if (activation === 'NotBound') {
        return current
          ? removeServicePluginBinding(serviceId, pluginId)
          : Promise.resolve(servicePluginBindingsQuery.data ?? [])
      }
      return setServicePluginBinding(serviceId, pluginId, {
        required: current?.required ?? true,
        configuration: current?.configuration ?? null,
        activation,
      })
    },
    onSuccess: async bindings => {
      queryClient.setQueryData(servicePluginBindingsKey, bindings)
      if (environment) {
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: environmentQueryKeys.services(environment) }),
          queryClient.invalidateQueries({ queryKey: environmentQueryKeys.services(environment, 'detail', serviceId) }),
          queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] }),
        ])
      }
    },
    onError: async () => {
      await queryClient.invalidateQueries({ queryKey: servicePluginBindingsKey })
    },
  })
  const serviceConfigurationMutation = useMutation({
    mutationFn: ({ pluginId, configuration }: { pluginId: string; configuration: string }) => {
      const current = servicePluginBindingsQuery.data?.find(binding => binding.pluginId === pluginId)
      return setServicePluginBinding(serviceId, pluginId, {
        required: current?.required ?? true,
        configuration,
        activation: current?.activation ?? 'Inherit',
      })
    },
    onSuccess: async bindings => {
      queryClient.setQueryData(servicePluginBindingsKey, bindings)
      if (environment) {
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: environmentQueryKeys.services(environment) }),
          queryClient.invalidateQueries({ queryKey: environmentQueryKeys.services(environment, 'detail', serviceId) }),
          queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] }),
        ])
      }
    },
    onError: async () => {
      await queryClient.invalidateQueries({ queryKey: servicePluginBindingsKey })
    },
  })
  const deleteMutation = useMutation({
    mutationFn: () => deleteService(serviceId),
    onSuccess: async () => {
      if (environment) {
        await queryClient.invalidateQueries({ queryKey: environmentQueryKeys.services(environment) })
        queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] })
      }
      navigate('/services', { replace: true })
    },
    onError: error => setMutationError(error instanceof Error ? error.message : 'Service deletion failed.'),
  })

  const service = serviceQuery.data
  const routes = routesQuery.data?.routes ?? []

  return <div className="page-content service-detail-page">
    <div className="service-detail-back"><Link to="/services"><ArrowLeft size={15} />Service inventory</Link></div>
    {!environment ? <DetailState title="No Environment selected" message="Choose an Environment in Settings before loading Service details." /> :
      serviceQuery.isPending ? <div className="service-detail-loading" role="status"><span className="gateway-loader" />Loading Service…</div> :
      serviceQuery.isError || !service ? <DetailState title="Service could not be loaded" message={serviceQuery.error instanceof Error ? serviceQuery.error.message : 'The Service may not exist or you may not have permission to read it.'} retry={() => void serviceQuery.refetch()} /> :
      <>
        <div className="page-heading service-detail-heading">
          <div><div className="eyebrow">GATEWAY MANAGEMENT / SERVICE DETAILS</div><h1>{service.name}</h1><p>{service.description || 'No description provided'}</p></div>
          <div className="service-detail-actions"><ServiceState draft={service.isDraft} /><button className="service-button service-button--secondary" type="button" onClick={() => { setMutationError(null); setEditOpen(true) }}><Edit3 size={14} />Edit Service</button><button className="service-button service-button--danger" type="button" onClick={() => { setMutationError(null); setDeleteOpen(true) }}><Trash2 size={14} />Delete</button></div>
        </div>

        <section className="service-identity-panel">
          <div className="service-identity-icon"><Server size={21} /></div>
          <div className="service-identity-main"><span>SERVICE ID</span><strong className="font-mono">{service.id}</strong></div>
          <div className="service-identity-meta"><span>Created</span><strong>{dateLabel(service.createdAt)}</strong></div>
          <div className="service-identity-meta"><span>Last updated</span><strong>{dateLabel(service.updatedAt)}</strong></div>
        </section>

        <div className="service-detail-section-title"><div><span className="eyebrow">DOWNSTREAM TARGETS</span><h2>Endpoint pool</h2></div><span className="service-detail-source">{service.downstreamTargets.length} configured</span></div>
        <section className="service-detail-panel">
          {service.downstreamTargets.length ? <div className="service-endpoint-table-scroll"><table className="service-endpoint-table"><thead><tr><th>Host</th><th>Port</th><th>Weight</th><th>State</th></tr></thead><tbody>{service.downstreamTargets.map(endpoint => <tr key={`${endpoint.host}:${endpoint.port}`}><td><code>{endpoint.host}</code></td><td className="font-mono">{endpoint.port}</td><td className="font-mono">{endpoint.weight}</td><td><span className={`service-endpoint-status ${endpoint.isActive ? 'is-active' : 'is-inactive'}`}><i />{endpoint.isActive ? 'Active' : 'Inactive'}</span></td></tr>)}</tbody></table></div> : <div className="service-detail-empty"><Server size={18} /><span>No downstream endpoints are configured for this Service.</span></div>}
        </section>


        <div className="service-detail-section-title"><div><span className="eyebrow">PLUGIN ACTIVATION</span><h2>ServiceRoute Plugins</h2></div><span className="service-detail-source">{pluginRegistrationsQuery.data?.plugins.filter(plugin => String(plugin.manifest.group ?? '').toLowerCase().replaceAll(' ', '').replaceAll('_', '').replaceAll('-', '') === '2' || String(plugin.manifest.group ?? '').toLowerCase().replaceAll(' ', '').replaceAll('_', '').replaceAll('-', '') === 'serviceroute').length ?? '—'} registered</span></div>
        <section className="service-detail-panel service-plugin-activation-panel">
          <div className="service-plugin-activation-intro">
            <ShieldCheck size={17} />
            <p>Set the Service-scope decision for registered ServiceRoute Plugins. Inherit uses the Gateway or Global decision; a Route can override this Service setting. Existing Required and Configuration values are preserved.</p>
          </div>
          {servicePluginBindingsQuery.isPending || pluginRegistrationsQuery.isPending || pluginSettingsQuery.isPending ? (
            <div className="service-detail-loading service-detail-loading--compact"><span className="gateway-loader" />Loading Service Plugin activation…</div>
          ) : servicePluginBindingsQuery.isError || pluginRegistrationsQuery.isError || pluginSettingsQuery.isError ? (
            <DetailState title="Plugin activation could not be loaded" message="The Service Plugin bindings or Environment activation profile are unavailable." retry={() => { void servicePluginBindingsQuery.refetch(); void pluginRegistrationsQuery.refetch(); void pluginSettingsQuery.refetch() }} />
          ) : (() => {
            const registered = (pluginRegistrationsQuery.data?.plugins ?? []).filter(plugin => {
              const group = String(plugin.manifest.group ?? '').toLowerCase().replaceAll(' ', '').replaceAll('_', '').replaceAll('-', '')
              return group === '2' || group === 'serviceroute'
            })
            const bindings = servicePluginBindingsQuery.data ?? []
            const registeredIds = new Set(registered.map(plugin => plugin.pluginId))
            const unregisteredBindings = bindings.filter(binding => !registeredIds.has(binding.pluginId))
            if (registered.length === 0 && unregisteredBindings.length === 0) {
              return <div className="service-detail-empty"><GitBranch size={18} /><span>No registered ServiceRoute Plugins are available for this Service.</span></div>
            }
            return <div className="service-plugin-activation-list">
              {registered.map(plugin => {
                const binding = bindings.find(item => item.pluginId === plugin.pluginId)
                const local = binding?.activation ?? 'NotBound'
                const global = pluginSettingsQuery.data?.globalActivation.find(item => item.pluginId === plugin.pluginId)?.activation ?? 'Disabled'
                const gateway = pluginSettingsQuery.data?.gatewayActivation.find(item => item.pluginId === plugin.pluginId)?.activation ?? 'Inherit'
                const effective = !binding ? 'Not bound' : local !== 'Inherit' ? local : gateway !== 'Inherit' ? gateway : global
                return <div className="service-plugin-activation-row" key={plugin.pluginId}>
                  <div className="service-plugin-activation-identity">
                    <strong>{plugin.manifest.name || plugin.pluginId}</strong>
                    <code>{plugin.pluginId}</code>
                  </div>
                  <div className="service-plugin-activation-effective">
                    <span>{binding ? 'Effective on this Service' : 'Service binding'}</span>
                    <strong className={!binding ? 'is-unbound' : effective === 'Enabled' ? 'is-enabled' : 'is-disabled'}>{effective}</strong>
                  </div>
                  <label className="service-plugin-activation-control">
                    <span>{binding ? 'Service override' : 'Add Service binding'}</span>
                    <select value={local} disabled={serviceActivationMutation.isPending} onChange={event => serviceActivationMutation.mutate({ pluginId: plugin.pluginId, activation: event.target.value })}>
                      {!binding && <option value="NotBound">Not bound</option>}
                      {binding && <option value="NotBound">Remove binding</option>}
                      <option value="Inherit">Inherit</option><option value="Enabled">Enabled</option><option value="Disabled">Disabled</option>
                    </select>
                  </label>
                  <div className="service-plugin-configuration">
                    <PluginConfigurationEditor
                      entry={plugin}
                      configuration={binding?.configuration ?? null}
                      revision={-1}
                      onSaved={() => undefined}
                      embedded
                      scope="Service"
                      onConfigurationChange={configuration => serviceConfigurationMutation.mutate({ pluginId: plugin.pluginId, configuration })}
                    />
                  </div>
                </div>
              })}
              {unregisteredBindings.map(binding => (
                <div className="service-plugin-activation-row is-unregistered" key={binding.pluginId}>
                  <div className="service-plugin-activation-identity">
                    <strong>Unavailable ServiceRoute Plugin reference</strong>
                    <code>{binding.pluginId}</code>
                  </div>
                  <div className="service-plugin-activation-effective">
                    <span>Retained binding</span>
                    <strong className="is-unbound">{binding.activation}</strong>
                  </div>
                  <div className="service-plugin-activation-effective">
                    <span>Configuration</span>
                    <strong>{binding.configuration ? 'Override retained' : 'No override'}</strong>
                  </div>
                </div>
              ))}
            </div>
          })()}
          {serviceActivationMutation.isError && <div className="service-form-error" role="alert"><AlertCircle size={15} />{serviceActivationMutation.error instanceof Error ? serviceActivationMutation.error.message : 'Service Plugin activation could not be saved.'}</div>}
          {serviceConfigurationMutation.isError && <div className="service-form-error" role="alert"><AlertCircle size={15} />{serviceConfigurationMutation.error instanceof Error ? serviceConfigurationMutation.error.message : 'Service Plugin configuration could not be saved.'}</div>}
          <div className="service-plugin-activation-footnote"><Clock3 size={14} /><span>Changes update desired Service configuration only. A new Snapshot and Publication are required before Gateway Nodes apply them.</span></div>
        </section>

        <div className="service-detail-section-title"><div><span className="eyebrow">SERVICE ROUTES</span><h2>Associated Routes</h2></div><span className="service-detail-source">{routesQuery.data ? `${routes.length} associated` : 'Service ownership'}</span></div>
        <section className="service-detail-panel">
          {routesQuery.isPending ? <div className="service-detail-loading service-detail-loading--compact"><span className="gateway-loader" />Loading associated Routes…</div> :
            routesQuery.isError ? <DetailState title="Associated Routes could not be loaded" message={routesQuery.error instanceof Error ? routesQuery.error.message : 'Route summaries are unavailable.'} retry={() => void routesQuery.refetch()} /> :
            routes.length ? <div className="service-route-table-scroll"><table className="service-route-table"><thead><tr><th>Route key</th><th>Method</th><th>Upstream path</th><th>Route state</th><th>Configuration</th></tr></thead><tbody>{routes.map(route => <tr key={route.id}><td><code>{route.key || 'Not reported'}</code></td><td><span className="service-method">{route.method}</span></td><td><code>{route.upstreamPath}</code></td><td><span className={`service-route-status ${route.isEnabled ? 'is-enabled' : 'is-disabled'}`}><i />{route.isEnabled ? 'Enabled' : 'Disabled'}</span></td><td><ServiceState draft={route.isDraft} /></td></tr>)}</tbody></table></div> :
              <div className="service-detail-empty"><GitBranch size={18} /><span>No Routes are currently associated with this Service.</span></div>}
        </section>

        <div className="service-integrity-note"><Clock3 size={16} /><p><strong>Service changes require a new Snapshot and Publication.</strong> Saving this Service updates desired configuration only; Gateway Nodes continue to execute the Environment's currently published Snapshot.</p></div>
      </>
    }

    {editOpen && service && <EditServiceDialog name={service.name} description={service.description ?? ''} endpoints={service.downstreamTargets.map(({ host, port, weight }) => ({ host, port, weight }))} pending={updateMutation.isPending} error={mutationError} onClose={() => setEditOpen(false)} onSubmit={request => updateMutation.mutate(request)} />}
    {deleteOpen && service && <div className="service-dialog-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget && !deleteMutation.isPending) setDeleteOpen(false) }}><section className="service-confirm-dialog" role="alertdialog" aria-modal="true" aria-labelledby="service-delete-title"><div className="service-confirm-icon"><Trash2 size={20} /></div><h2 id="service-delete-title">Delete {service.name}?</h2><p>This permanently removes the Service record from the selected Environment. This action cannot be undone. Review its associated Routes before continuing.</p>{mutationError && <div className="service-form-error" role="alert"><AlertCircle size={15} />{mutationError}</div>}<div className="service-dialog-actions"><button className="service-button service-button--secondary" type="button" disabled={deleteMutation.isPending} onClick={() => setDeleteOpen(false)}>Cancel</button><button className="service-button service-button--danger" type="button" disabled={deleteMutation.isPending} onClick={() => deleteMutation.mutate()}>{deleteMutation.isPending ? <span className="service-button-loader" /> : <Trash2 size={14} />}Delete Service</button></div></section></div>}
  </div>
}
