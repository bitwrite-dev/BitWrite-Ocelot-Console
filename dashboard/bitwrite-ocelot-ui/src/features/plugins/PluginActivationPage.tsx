import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  Activity, AlertCircle, ArrowDown, ArrowUp, Check, ChevronDown,
  CircleHelp, Info, Layers3, RefreshCw, ShieldCheck, SlidersHorizontal, X,
} from 'lucide-react'

import {
  getPluginRegistrations, getPluginSettings, removePluginActivation,
  savePluginOrder, setPluginActivation,
} from '../../api/plugins'
import type {
  PluginActivationState, PluginOrderList, PluginRegistration,
} from '../../api/plugins'
import { useEnvironment } from '../../app/environment-context'

type Scope = 'global' | 'gateway'

function normalizedGroup(value: string | number | null | undefined): 'Gateway' | 'ServiceRoute' | 'Unknown' {
  const normalized = String(value ?? '').toLowerCase().replace(/[\s_-]/g, '')
  if (normalized === '1' || normalized === 'gateway') return 'Gateway'
  if (normalized === '2' || normalized === 'serviceroute') return 'ServiceRoute'
  return 'Unknown'
}

function pluginName(plugin: PluginRegistration): string {
  return plugin.manifest.name?.trim() || plugin.pluginId
}

function activationFor(
  entries: { pluginId: string; activation: string }[] | undefined,
  pluginId: string,
  fallback: PluginActivationState,
): PluginActivationState {
  const value = entries?.find(item => item.pluginId === pluginId)?.activation
  return value === 'Enabled' || value === 'Disabled' || value === 'Inherit' ? value : fallback
}

function effectiveActivation(global: PluginActivationState, gateway: PluginActivationState): 'Enabled' | 'Disabled' {
  return gateway === 'Inherit' ? (global === 'Enabled' ? 'Enabled' : 'Disabled') : gateway
}

function OrderEditor({
  title,
  description,
  group,
  savedOrder,
  registeredPlugins,
  disabled,
  onSave,
}: {
  title: string
  description: string
  group: 'Gateway' | 'ServiceRoute'
  savedOrder: string[]
  registeredPlugins: PluginRegistration[]
  disabled: boolean
  onSave: (order: string[]) => void
}) {
  const [draft, setDraft] = useState(savedOrder)
  const [selectedPluginId, setSelectedPluginId] = useState('')

  const savedOrderKey = JSON.stringify(savedOrder)
  useEffect(() => {
    setDraft(JSON.parse(savedOrderKey) as string[])
  }, [savedOrderKey])

  const byId = useMemo(
    () => new Map(registeredPlugins.map(plugin => [plugin.pluginId, plugin])),
    [registeredPlugins],
  )
  const available = registeredPlugins.filter(plugin => !draft.includes(plugin.pluginId))
  const dirty = draft.length !== savedOrder.length || draft.some((id, index) => id !== savedOrder[index])

  function move(index: number, direction: -1 | 1) {
    const target = index + direction
    if (target < 0 || target >= draft.length) return
    setDraft(current => {
      const next = [...current]
      ;[next[index], next[target]] = [next[target], next[index]]
      return next
    })
  }

  return (
    <section className="activation-order-card">
      <div className="activation-order-heading">
        <div>
          <span className="activation-eyebrow">{group === 'Gateway' ? 'GATEWAY PLUGINS' : 'SERVICE & ROUTE PLUGINS'}</span>
          <h3>{title}</h3>
          <p>{description}</p>
        </div>
        <span className="activation-order-count">{draft.length} ordered</span>
      </div>

      <label className="activation-order-add">
        <span>Add a registered Plugin to the end of this order</span>
        <div>
          <select
            value={selectedPluginId}
            onChange={event => {
              const pluginId = event.target.value
              setSelectedPluginId('')
              if (pluginId) setDraft(current => [...current, pluginId])
            }}
            disabled={disabled || available.length === 0}
          >
            <option value="">Select Plugin to add…</option>
            {available.map(plugin => (
              <option key={plugin.pluginId} value={plugin.pluginId}>
                {pluginName(plugin)} · {plugin.pluginId}
              </option>
            ))}
          </select>
          <ChevronDown size={15} aria-hidden="true" />
        </div>
      </label>

      {draft.length === 0 ? (
        <div className="activation-order-empty">
          <Layers3 size={18} />
          <span>No execution order has been saved. Add Plugins explicitly; the platform will not infer an order.</span>
        </div>
      ) : (
        <ol className="activation-order-list">
          {draft.map((pluginId, index) => {
            const plugin = byId.get(pluginId)
            return (
              <li key={pluginId}>
                <span className="activation-order-position">{String(index + 1).padStart(2, '0')}</span>
                <span className="activation-order-plugin">
                  <strong>{plugin ? pluginName(plugin) : 'Registration unavailable'}</strong>
                  <code>{pluginId}</code>
                </span>
                <div className="activation-order-actions">
                  <button type="button" aria-label={`Move ${pluginId} up`} title="Move up" disabled={disabled || index === 0} onClick={() => move(index, -1)}><ArrowUp size={14} /></button>
                  <button type="button" aria-label={`Move ${pluginId} down`} title="Move down" disabled={disabled || index === draft.length - 1} onClick={() => move(index, 1)}><ArrowDown size={14} /></button>
                  <button type="button" aria-label={`Remove ${pluginId} from order`} title="Remove from order" disabled={disabled} onClick={() => setDraft(current => current.filter(id => id !== pluginId))}><X size={14} /></button>
                </div>
              </li>
            )
          })}
        </ol>
      )}

      <div className="activation-order-footer">
        <span>Order is maintained independently from Activation state.</span>
        <button
          type="button"
          className="activation-save-button"
          disabled={disabled || !dirty}
          onClick={() => onSave(draft)}
        >
          <Check size={15} /> Save order
        </button>
      </div>
    </section>
  )
}

export function PluginActivationPage() {
  const { environment } = useEnvironment()
  const queryClient = useQueryClient()
  const [scope, setScope] = useState<Scope>('global')

  const registrationsQuery = useQuery({
    queryKey: ['plugin-registrations', environment, 'all', 100],
    queryFn: ({ signal }) => getPluginRegistrations(1, 100, signal),
    enabled: Boolean(environment),
  })
  const settingsQuery = useQuery({
    queryKey: ['plugin-settings', environment],
    queryFn: ({ signal }) => getPluginSettings(signal),
    enabled: Boolean(environment),
  })

  const registrations = registrationsQuery.data?.plugins ?? []
  const settings = settingsQuery.data
  const sortedPlugins = useMemo(
    () => [...registrations].sort((a, b) => pluginName(a).localeCompare(pluginName(b))),
    [registrations],
  )
  const gatewayPlugins = useMemo(() => sortedPlugins.filter(plugin => normalizedGroup(plugin.manifest.group) === 'Gateway'), [sortedPlugins])
  const serviceRoutePlugins = useMemo(() => sortedPlugins.filter(plugin => normalizedGroup(plugin.manifest.group) === 'ServiceRoute'), [sortedPlugins])

  const activationMutation = useMutation({
    mutationFn: async (change: { scope: Scope; pluginId: string; activation: PluginActivationState }) => {
      if (!settings) throw new Error('Plugin settings are not available.')
      if (change.scope === 'gateway' && change.activation === 'Inherit') {
        return removePluginActivation(change.scope, change.pluginId, settings.revision)
      }
      if (change.activation === 'Inherit') {
        throw new Error('Global activation cannot inherit.')
      }
      return setPluginActivation(change.scope, change.pluginId, change.activation, settings.revision)
    },
    onSuccess: async result => {
      queryClient.setQueryData(['plugin-settings', environment], result)
      await queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] })
    },
    onError: async () => {
      await queryClient.invalidateQueries({ queryKey: ['plugin-settings', environment] })
    },
  })

  const orderMutation = useMutation({
    mutationFn: async (change: { list: PluginOrderList; order: string[] }) => {
      if (!settings) throw new Error('Plugin settings are not available.')
      return savePluginOrder(change.list, change.order, settings.revision)
    },
    onSuccess: async result => {
      queryClient.setQueryData(['plugin-settings', environment], result)
      await queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] })
    },
    onError: async () => {
      await queryClient.invalidateQueries({ queryKey: ['plugin-settings', environment] })
    },
  })

  const mutationError = activationMutation.error ?? orderMutation.error
  const busy = activationMutation.isPending || orderMutation.isPending

  function changeActivation(pluginId: string, value: PluginActivationState) {
    const global = activationFor(settings?.globalActivation, pluginId, 'Disabled')
    const gateway = activationFor(settings?.gatewayActivation, pluginId, 'Inherit')
    const current = scope === 'global' ? global : gateway
    if (current === value) return
    activationMutation.mutate({ scope, pluginId, activation: value })
  }

  function saveOrder(list: PluginOrderList, order: string[]) {
    orderMutation.mutate({ list, order })
  }

  if (!environment) {
    return <div className="page-content plugin-activation-page">
      <div className="activation-empty-state">
        <AlertCircle size={22} />
        <h2>No Environment selected</h2>
        <p>Select an Environment in Settings before managing desired Plugin Activation.</p>
      </div>
    </div>
  }

  if (registrationsQuery.isPending || settingsQuery.isPending) {
    return <div className="page-content plugin-activation-page">
      <div className="activation-loading" role="status"><span className="gateway-loader" />Loading registered Plugins and desired Activation…</div>
    </div>
  }

  if (registrationsQuery.isError || settingsQuery.isError) {
    const error = registrationsQuery.error ?? settingsQuery.error
    return <div className="page-content plugin-activation-page">
      <div className="activation-empty-state activation-empty-state--error" role="alert">
        <AlertCircle size={22} />
        <h2>Plugin Activation could not be loaded</h2>
        <p>{error instanceof Error ? error.message : 'The Control Plane did not return the required Plugin state.'}</p>
        <button type="button" className="activation-secondary-button" onClick={() => { void registrationsQuery.refetch(); void settingsQuery.refetch() }}><RefreshCw size={14} /> Retry</button>
      </div>
    </div>
  }

  return (
    <div className="page-content plugin-activation-page">
      <header className="activation-hero">
        <div className="activation-hero-icon"><SlidersHorizontal size={22} /></div>
        <div className="activation-hero-copy">
          <span className="activation-eyebrow">PLUGIN ECOSYSTEM / DESIRED STATE</span>
          <h1>Plugin <em>Activation</em></h1>
          <p>Choose which registered Plugins are active in the Environment and maintain their independent execution orders.</p>
          <div className="activation-hero-meta">
            <span><ShieldCheck size={14} /> Environment-scoped</span>
            <i />
            <span><Activity size={14} /> Snapshot-bound changes</span>
          </div>
        </div>
        <div className={settings?.isDraft ? 'activation-draft-state is-draft' : 'activation-draft-state'}>
          <span />
          <strong>{settings?.isDraft ? 'Draft changes' : 'Captured state'}</strong>
          <small>{settings?.isDraft ? 'Not included in a Snapshot' : 'No pending Activation changes'}</small>
        </div>
      </header>

      <div className="activation-notice">
        <Info size={17} />
        <p><strong>Activation is desired configuration, not Runtime state.</strong> Saving here does not load or execute a Plugin. A new Snapshot and Publication are required before Gateway Nodes apply these changes.</p>
      </div>

      <section className="activation-workspace">
        <div className="activation-section-heading">
          <div><span className="activation-eyebrow">ACTIVATION SCOPE</span><h2>Environment-wide Plugin state</h2><p>Gateway scope is shared by every Gateway Node in this Environment; it is not a per-Node override.</p></div>
          <span className="activation-revision">REVISION {settings?.revision ?? '—'}</span>
        </div>

        <div className="activation-scope-tabs" role="tablist" aria-label="Plugin activation scope">
          <button type="button" role="tab" aria-selected={scope === 'global'} className={scope === 'global' ? 'is-active' : ''} onClick={() => setScope('global')}>
            <span>01</span><strong>Global</strong><small>Root activation decision</small>
          </button>
          <button type="button" role="tab" aria-selected={scope === 'gateway'} className={scope === 'gateway' ? 'is-active' : ''} onClick={() => setScope('gateway')}>
            <span>02</span><strong>Gateway</strong><small>Environment-wide override</small>
          </button>
        </div>

        <div className="activation-scope-description">
          {scope === 'global'
            ? 'Global is the root of the activation hierarchy. A Plugin with no Global activation is Disabled by default.'
            : 'Gateway overrides Global for every Gateway Node in the Environment. Inherit removes the Gateway override and uses the Global decision.'}
        </div>

        {mutationError && <div className="activation-error" role="alert"><AlertCircle size={15} />{mutationError instanceof Error ? mutationError.message : 'The Activation change could not be saved.'}</div>}

        {sortedPlugins.length === 0 ? (
          <div className="activation-empty-inline"><Layers3 size={20} /><strong>No registered Plugins</strong><span>Register an imported Plugin before configuring its Activation.</span></div>
        ) : (
          <div className="activation-plugin-grid">
            {sortedPlugins.map(plugin => {
              const global = activationFor(settings?.globalActivation, plugin.pluginId, 'Disabled')
              const gateway = activationFor(settings?.gatewayActivation, plugin.pluginId, 'Inherit')
              const selected = scope === 'global' ? global : gateway
              const effective = scope === 'global' ? global : effectiveActivation(global, gateway)
              const inherited = scope === 'gateway' && gateway === 'Inherit'
              return (
                <article className="activation-plugin-card" key={plugin.pluginId}>
                  <div className="activation-plugin-main">
                    <div className="activation-plugin-symbol"><Layers3 size={18} /></div>
                    <div className="activation-plugin-identity">
                      <strong>{pluginName(plugin)}</strong>
                      <code>{plugin.pluginId}</code>
                    </div>
                    <span className={normalizedGroup(plugin.manifest.group) === 'Gateway' ? 'activation-group-tag is-gateway' : 'activation-group-tag'}>
                      {normalizedGroup(plugin.manifest.group)}
                    </span>
                  </div>
                  <div className="activation-plugin-controls">
                    <label>
                      <span>{scope === 'global' ? 'Global decision' : 'Gateway override'}</span>
                      <select value={selected} disabled={busy} onChange={event => changeActivation(plugin.pluginId, event.target.value as PluginActivationState)}>
                        {scope === 'gateway' && <option value="Inherit">Inherit</option>}
                        <option value="Enabled">Enabled</option>
                        <option value="Disabled">Disabled</option>
                      </select>
                    </label>
                    <div className="activation-effective">
                      <span>Effective at {scope === 'global' ? 'Global' : 'Gateway'}</span>
                      <strong className={effective === 'Enabled' ? 'is-enabled' : 'is-disabled'}>{effective}</strong>
                      {inherited && <small>Inherited from Global</small>}
                    </div>
                  </div>
                  {plugin.deprecated && <div className="activation-plugin-warning"><CircleHelp size={13} /> Registration is deprecated; verify its replacement before activation.</div>}
                </article>
              )
            })}
          </div>
        )}
      </section>

      <section className="activation-order-section">
        <div className="activation-section-heading">
          <div><span className="activation-eyebrow">DETERMINISTIC EXECUTION</span><h2>Plugin execution order</h2><p>Gateway and ServiceRoute execution orders are independent. The order is never inferred from Plugin IDs or package discovery.</p></div>
        </div>
        <div className="activation-order-grid">
          <OrderEditor
            title="Gateway Plugin order"
            description="One shared order for active Gateway Plugins across the Environment."
            group="Gateway"
            savedOrder={settings?.gatewayPluginOrder ?? []}
            registeredPlugins={gatewayPlugins}
            disabled={busy}
            onSave={order => saveOrder('gateway', order)}
          />
          <OrderEditor
            title="ServiceRoute Plugin order"
            description="One shared administrator-defined order, filtered to each Route's active Plugin set."
            group="ServiceRoute"
            savedOrder={settings?.serviceRoutePluginOrder ?? []}
            registeredPlugins={serviceRoutePlugins}
            disabled={busy}
            onSave={order => saveOrder('service-route', order)}
          />
        </div>
      </section>

      <div className="activation-scope-note">
        <Info size={16} />
        <p><strong>Service and Route activation are managed at their owning resources.</strong> Service-level choices are available in Service details; Route-level overrides are available in the Route editor. The nearest explicit decision wins, with Route overriding Service.</p>
      </div>
    </div>
  )
}
