import { useEffect, useMemo, useState, type DragEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  Activity, AlertCircle, Check, ChevronDown,
  CircleHelp, Info, Layers3, RefreshCw, Search, ShieldCheck, SlidersHorizontal, X,
} from 'lucide-react'

import {
  getAllPluginRegistrations, getPluginSettings,
  savePluginOrder, setPluginActivation,
} from '../../api/plugins'
import type {
  PluginActivationState, PluginOrderList, PluginRegistration,
} from '../../api/plugins'
import { useEnvironment } from '../../app/environment-context'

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

function OrderEditor({
  title,
  description,
  savedOrder,
  registeredPlugins,
  disabled,
  onSave,
}: {
  title: string
  description: string
  savedOrder: string[]
  registeredPlugins: PluginRegistration[]
  disabled: boolean
  onSave: (order: string[]) => void
}) {
  const [draft, setDraft] = useState(savedOrder)
  const [selectedPluginId, setSelectedPluginId] = useState('')
  const [draggedPluginId, setDraggedPluginId] = useState<string | null>(null)
  const [dropTarget, setDropTarget] = useState<{ pluginId: string; position: 'before' | 'after' } | null>(null)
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

  function moveTo(sourceId: string, targetId: string, position: 'before' | 'after') {
    if (sourceId === targetId) return
    setDraft(current => {
      const sourceIndex = current.indexOf(sourceId)
      const targetIndex = current.indexOf(targetId)
      if (sourceIndex < 0 || targetIndex < 0) return current
      const next = [...current]
      next.splice(sourceIndex, 1)
      const insertionIndex = targetIndex + (position === 'after' ? 1 : 0) - (sourceIndex < targetIndex ? 1 : 0)
      next.splice(insertionIndex, 0, sourceId)
      return next
    })
  }

  function move(index: number, direction: -1 | 1) {
    const target = index + direction
    if (target < 0 || target >= draft.length) return
    setDraft(current => {
      const next = [...current]
      ;[next[index], next[target]] = [next[target], next[index]]
      return next
    })
  }

  function handleDrop(event: DragEvent<HTMLDivElement>, targetId: string) {
    event.preventDefault()
    const sourceId = event.dataTransfer.getData('text/plain') || draggedPluginId
    const rect = event.currentTarget.getBoundingClientRect()
    const position = event.clientY >= rect.top + rect.height / 2 ? 'after' : 'before'
    if (sourceId) moveTo(sourceId, targetId, position)
    setDraggedPluginId(null)
    setDropTarget(null)
  }

  return (
    <section className="pipeline-editor">
      <header className="pipeline-editor-head">
        <div>
          <span className="pipeline-eyebrow">EXECUTION PIPELINE</span>
          <h3>{title}</h3>
          <p>{description}</p>
        </div>
        <div className="pipeline-total"><strong>{draft.length}</strong><span>ordered steps</span></div>
      </header>

      <div className="pipeline-toolbar">
        <div className="pipeline-direction"><span className="pipeline-direction-dot" /><span>Execution flows from top to bottom</span></div>
        <label className="pipeline-add">
          <span className="sr-only">Add Plugin to execution pipeline</span>
          <select
            value={selectedPluginId}
            onChange={event => {
              const pluginId = event.target.value
              setSelectedPluginId('')
              if (pluginId) setDraft(current => [...current, pluginId])
            }}
            disabled={disabled || available.length === 0}
          >
            <option value="">Add Plugin to pipeline…</option>
            {available.map(plugin => (
              <option key={plugin.pluginId} value={plugin.pluginId}>{pluginName(plugin)} · {plugin.pluginId}</option>
            ))}
          </select>
          <ChevronDown size={15} aria-hidden="true" />
        </label>
      </div>

      {draft.length === 0 ? (
        <div className="pipeline-empty">
          <div className="pipeline-empty-icon"><Layers3 size={24} /></div>
          <strong>Your execution pipeline is empty</strong>
          <span>Add a registered {title.startsWith('Gateway') ? 'Gateway' : 'ServiceRoute'} Plugin to define the first step.</span>
        </div>
      ) : (
        <div className="pipeline-canvas" aria-label={title}>
          <div className="pipeline-origin"><span className="pipeline-origin-mark"><Layers3 size={15} /></span><span>PIPELINE START</span></div>
          <div className="pipeline-track">
            {draft.map((pluginId, index) => {
              const plugin = byId.get(pluginId)
              const isDragging = draggedPluginId === pluginId
              const targetClass = dropTarget?.pluginId === pluginId ? ` is-drop-${dropTarget.position}` : ''
              return (
                <div className={`pipeline-step${isDragging ? ' is-dragging' : ''}${targetClass}`} key={pluginId}
                  draggable={!disabled}
                  onDragStart={event => {
                    setDraggedPluginId(pluginId)
                    event.dataTransfer.effectAllowed = 'move'
                    event.dataTransfer.setData('text/plain', pluginId)
                  }}
                  onDragOver={event => {
                    if (disabled || !draggedPluginId || draggedPluginId === pluginId) return
                    event.preventDefault()
                    event.dataTransfer.dropEffect = 'move'
                    const rect = event.currentTarget.getBoundingClientRect()
                    setDropTarget({ pluginId, position: event.clientY >= rect.top + rect.height / 2 ? 'after' : 'before' })
                  }}
                  onDrop={event => handleDrop(event, pluginId)}
                  onDragEnd={() => { setDraggedPluginId(null); setDropTarget(null) }}
                >
                  <div className="pipeline-rail">
                    <span className="pipeline-step-number">{String(index + 1).padStart(2, '0')}</span>
                    {index < draft.length - 1 && <span className="pipeline-connector" />}
                  </div>
                  <article className="pipeline-node">
                    <div className="pipeline-node-grip" title="Drag to reorder" aria-hidden="true">⠿</div>
                    <div className="pipeline-node-icon"><Layers3 size={17} /></div>
                    <div className="pipeline-node-copy">
                      <span className="pipeline-node-kicker">EXECUTION STEP {index + 1}</span>
                      <strong>{plugin ? pluginName(plugin) : 'Registration unavailable'}</strong>
                      <code>{pluginId}</code>
                    </div>
                    <div className="pipeline-node-actions">
                      <button type="button" title="Move up" aria-label={`Move ${pluginId} up`} disabled={disabled || index === 0} onClick={() => move(index, -1)}>↑</button>
                      <button type="button" title="Move down" aria-label={`Move ${pluginId} down`} disabled={disabled || index === draft.length - 1} onClick={() => move(index, 1)}>↓</button>
                      <button type="button" className="pipeline-remove" title="Remove from pipeline" aria-label={`Remove ${pluginId} from pipeline`} disabled={disabled} onClick={() => setDraft(current => current.filter(id => id !== pluginId))}><X size={15} /></button>
                    </div>
                  </article>
                </div>
              )
            })}
          </div>
          <div className="pipeline-end"><span className="pipeline-end-mark"><Check size={14} /></span><span>PIPELINE END</span></div>
        </div>
      )}

      <footer className="pipeline-footer">
        <span className={dirty ? 'is-dirty' : ''}>{dirty ? 'Unsaved pipeline changes' : 'Pipeline matches the saved execution order'}</span>
        <button type="button" className="activation-save-button" disabled={disabled || !dirty} onClick={() => onSave(draft)}>
          <Check size={15} /> Save execution order
        </button>
      </footer>
      <p className="pipeline-footnote"><Info size={14} /> Pipeline position defines execution order only. It does not activate or enable a Plugin.</p>
    </section>
  )
}

export function PluginActivationV2Page() {
  const { environment } = useEnvironment()
  const [search, setSearch] = useState('')
  const [groupFilter, setGroupFilter] = useState<'All' | 'Gateway' | 'ServiceRoute'>('All')
  const [activationFilter, setActivationFilter] = useState<'All' | 'Enabled' | 'Disabled'>('All')
  const [orderGroup, setOrderGroup] = useState<'Gateway' | 'ServiceRoute'>('Gateway')
  const queryClient = useQueryClient()
  const registrationsQuery = useQuery({
    queryKey: ['plugin-registrations', environment, 'all', 100],
    queryFn: ({ signal }) => getAllPluginRegistrations(signal),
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
  const enabledCount = sortedPlugins.filter(plugin => activationFor(settings?.gatewayActivation, plugin.pluginId, 'Disabled') === 'Enabled').length
  const filteredPlugins = useMemo(() => sortedPlugins.filter(plugin => {
    const group = normalizedGroup(plugin.manifest.group)
    const activation = activationFor(settings?.gatewayActivation, plugin.pluginId, 'Disabled')
    const query = search.trim().toLowerCase()
    return (groupFilter === 'All' || group === groupFilter)
      && (activationFilter === 'All' || activation === activationFilter)
      && (!query || pluginName(plugin).toLowerCase().includes(query) || plugin.pluginId.toLowerCase().includes(query))
  }), [sortedPlugins, settings?.gatewayActivation, groupFilter, activationFilter, search])

  const activationMutation = useMutation({
    mutationFn: async (change: { pluginId: string; activation: Exclude<PluginActivationState, 'Inherit'> }) => {
      if (!settings) throw new Error('Plugin settings are not available.')
      return setPluginActivation(change.pluginId, change.activation, settings.revision)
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

  function changeActivation(pluginId: string, value: 'Enabled' | 'Disabled') {
    const current = activationFor(settings?.gatewayActivation, pluginId, 'Disabled')
    if (current === value) return
    activationMutation.mutate({ pluginId, activation: value })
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
          <h1>Plugin <em>Activation 2</em></h1>
          <p>Explore the redesigned Plugin Activation workspace and visual execution pipelines.</p>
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

      <div className="activation-summary" aria-label="Plugin activation summary">
        <div><span>Registered Plugins</span><strong>{sortedPlugins.length}</strong></div>
        <div><span>Enabled</span><strong className="is-enabled">{enabledCount}</strong></div>
        <div><span>Disabled</span><strong>{sortedPlugins.length - enabledCount}</strong></div>
      </div>

      <section className="activation-workspace">
        <div className="activation-section-heading">
          <div><span className="activation-eyebrow">ENVIRONMENT-WIDE ACTIVATION</span><h2>Plugin activation</h2><p>Set the desired Environment-wide state for registered Plugins. ServiceRoute activation can still be overridden at Service and Route.</p></div>
          <span className="activation-revision">REVISION {settings?.revision ?? '—'}</span>
        </div>

        <div className="activation-table-toolbar">
          <label className="activation-search">
            <Search size={16} aria-hidden="true" />
            <input value={search} onChange={event => setSearch(event.target.value)} placeholder="Search by Plugin name or ID…" aria-label="Search Plugins" />
            {search && <button type="button" onClick={() => setSearch('')} aria-label="Clear search"><X size={14} /></button>}
          </label>
          <div className="activation-filter-group" aria-label="Plugin group filter">
            {(['All', 'Gateway', 'ServiceRoute'] as const).map(value => <button key={value} type="button" className={groupFilter === value ? 'is-active' : ''} onClick={() => setGroupFilter(value)}>{value === 'ServiceRoute' ? 'ServiceRoute' : value}</button>)}
          </div>
          <div className="activation-filter-group" aria-label="Activation filter">
            {(['All', 'Enabled', 'Disabled'] as const).map(value => <button key={value} type="button" className={activationFilter === value ? 'is-active' : ''} onClick={() => setActivationFilter(value)}>{value}</button>)}
          </div>
          <span className="activation-filter-count">{filteredPlugins.length} of {sortedPlugins.length} Plugins</span>
        </div>

        {mutationError && <div className="activation-error" role="alert"><AlertCircle size={15} />{mutationError instanceof Error ? mutationError.message : 'The Activation change could not be saved.'}</div>}

        {sortedPlugins.length === 0 ? (
          <div className="activation-empty-inline"><Layers3 size={20} /><strong>No registered Plugins</strong><span>Register an imported Plugin before configuring its Activation.</span></div>
        ) : filteredPlugins.length === 0 ? (
          <div className="activation-empty-inline"><Search size={20} /><strong>No matching Plugins</strong><span>Try changing the search term or filters.</span></div>
        ) : (
          <div className="activation-table-wrap">
            <table className="activation-table">
              <thead><tr><th>Plugin</th><th>Group</th><th>Activation</th><th className="activation-table-state-heading">Desired state</th></tr></thead>
              <tbody>
                {filteredPlugins.map(plugin => {
                  const group = normalizedGroup(plugin.manifest.group)
                  const activation = activationFor(settings?.gatewayActivation, plugin.pluginId, 'Disabled')
                  const enabled = activation === 'Enabled'
                  return (
                    <tr key={plugin.pluginId} className={enabled ? 'is-enabled' : ''}>
                      <td>
                        <div className="activation-table-plugin">
                          <span className="activation-table-symbol"><Layers3 size={16} /></span>
                          <span><strong>{pluginName(plugin)}</strong><code>{plugin.pluginId}</code></span>
                          {plugin.deprecated && <span className="activation-deprecated" title="Registration is deprecated"><CircleHelp size={13} /> Deprecated</span>}
                        </div>
                      </td>
                      <td><span className={group === 'Gateway' ? 'activation-group-tag is-gateway' : 'activation-group-tag'}>{group}</span></td>
                      <td>
                        <button type="button" role="switch" aria-checked={enabled} aria-label={`Activate ${pluginName(plugin)}`} className={`activation-toggle ${enabled ? 'is-on' : ''}`} disabled={busy || group === 'Unknown'} onClick={() => changeActivation(plugin.pluginId, enabled ? 'Disabled' : 'Enabled')}>
                          <span />
                        </button>
                      </td>
                      <td><span className={`activation-state-label ${enabled ? 'is-enabled' : 'is-disabled'}`}><i />{activation}</span></td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section className="activation-order-section">
        <div className="activation-section-heading">
          <div><span className="activation-eyebrow">DETERMINISTIC EXECUTION</span><h2>Plugin execution order</h2><p>Gateway and ServiceRoute execution orders are independent. The order is never inferred from Plugin IDs or package discovery.</p></div>
        </div>
        <div className="activation-order-workspace">
          <div className="activation-order-tabs" role="tablist" aria-label="Plugin execution order group">
            <button type="button" role="tab" aria-selected={orderGroup === 'Gateway'} className={orderGroup === 'Gateway' ? 'is-active' : ''} onClick={() => setOrderGroup('Gateway')}>
              <span>Gateway</span><small>{settings?.gatewayPluginOrder.length ?? 0} ordered</small>
            </button>
            <button type="button" role="tab" aria-selected={orderGroup === 'ServiceRoute'} className={orderGroup === 'ServiceRoute' ? 'is-active' : ''} onClick={() => setOrderGroup('ServiceRoute')}>
              <span>ServiceRoute</span><small>{settings?.serviceRoutePluginOrder.length ?? 0} ordered</small>
            </button>
          </div>
          {orderGroup === 'Gateway' ? (
            <OrderEditor
              title="Gateway Plugin order"
              description="One shared execution order for Gateway Plugins across this Environment."
              savedOrder={settings?.gatewayPluginOrder ?? []}
              registeredPlugins={gatewayPlugins}
              disabled={busy}
              onSave={order => saveOrder('gateway', order)}
            />
          ) : (
            <OrderEditor
              title="ServiceRoute Plugin order"
              description="One shared administrator-defined order, filtered to each Route's active Plugin set."
              savedOrder={settings?.serviceRoutePluginOrder ?? []}
              registeredPlugins={serviceRoutePlugins}
              disabled={busy}
              onSave={order => saveOrder('service-route', order)}
            />
          )}
        </div>
      </section>

      <div className="activation-scope-note">
        <Info size={16} />
        <p><strong>Service and Route activation are managed at their owning resources.</strong> Service-level choices are available in Service details; Route-level overrides are available in the Route editor. The nearest explicit decision wins, with Route overriding Service.</p>
      </div>
    </div>
  )
}
