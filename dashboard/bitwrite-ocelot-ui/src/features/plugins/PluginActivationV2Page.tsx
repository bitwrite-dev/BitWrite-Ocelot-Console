import { useEffect, useMemo, useRef, useState, type DragEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  Activity, AlertCircle, ArrowDown, ArrowLeft, ArrowUp, Check,
  CircleHelp, Command, GripVertical, Layers3, Plus, Redo2, Search, ShieldCheck,
  Sparkles, Undo2, Workflow, X,
} from 'lucide-react'

import { getAllPluginRegistrations, getPluginSettings, savePluginOrder } from '../../api/plugins'
import type { PluginOrderList, PluginRegistration } from '../../api/plugins'
import { useEnvironment } from '../../app/environment-context'

type PluginGroup = 'Gateway' | 'ServiceRoute'
type HistoryState = { past: string[][]; present: string[]; future: string[][] }

function normalizedGroup(value: string | number | null | undefined): PluginGroup | 'Unknown' {
  const normalized = String(value ?? '').toLowerCase().replace(/[\s_-]/g, '')
  if (normalized === '1' || normalized === 'gateway') return 'Gateway'
  if (normalized === '2' || normalized === 'serviceroute') return 'ServiceRoute'
  return 'Unknown'
}

function pluginName(plugin: PluginRegistration): string {
  return plugin.manifest.name?.trim() || plugin.pluginId
}

function pluginIcon(plugin: PluginRegistration) {
  const icon = plugin.manifest.icon?.trim()
  if (icon && /^(https?:\/\/|\/)/i.test(icon)) {
    return <img src={icon} alt="" loading="lazy" />
  }
  return normalizedGroup(plugin.manifest.group) === 'Gateway'
    ? <Workflow size={19} aria-hidden="true" />
    : <Layers3 size={19} aria-hidden="true" />
}

function sameOrder(left: string[], right: string[]) {
  return left.length === right.length && left.every((value, index) => value === right[index])
}

function PipelinePluginIcon({ plugin }: { plugin: PluginRegistration }) {
  const group = normalizedGroup(plugin.manifest.group)
  return <span className={`pipeline2-plugin-icon ${group === 'Gateway' ? 'is-gateway' : 'is-service-route'}`}>{pluginIcon(plugin)}</span>
}

function PluginLibrary({
  plugins,
  orderedIds,
  search,
  onSearch,
  onAdd,
  disabled,
  onDragStart,
  onDragEnd,
}: {
  plugins: PluginRegistration[]
  orderedIds: string[]
  search: string
  onSearch: (value: string) => void
  onAdd: (pluginId: string) => void
  disabled: boolean
  onDragStart: (event: DragEvent<HTMLElement>, pluginId: string) => void
  onDragEnd: () => void
}) {
  const searchRef = useRef<HTMLInputElement>(null)
  const available = plugins.filter(plugin =>
    !orderedIds.includes(plugin.pluginId)
    && (!search.trim()
      || pluginName(plugin).toLowerCase().includes(search.trim().toLowerCase())
      || plugin.pluginId.toLowerCase().includes(search.trim().toLowerCase())),
  )

  return (
    <aside className="pipeline2-library" aria-label="Plugin Library">
      <div className="pipeline2-library-head">
        <div className="pipeline2-library-title">
          <span className="pipeline2-section-icon"><Command size={17} /></span>
          <div><h3>Plugin Library</h3><p>Registered Plugins ready to be ordered</p></div>
        </div>
        <span className="pipeline2-library-count">{available.length} available</span>
      </div>
      <label className="pipeline2-search">
        <Search size={15} aria-hidden="true" />
        <input ref={searchRef} value={search} onChange={event => onSearch(event.target.value)} placeholder="Find a Plugin…" aria-label="Find a Plugin" />
        {search && <button type="button" onClick={() => onSearch('')} aria-label="Clear search"><X size={13} /></button>}
      </label>
      <div className="pipeline2-library-list">
        {plugins.length === 0 ? (
          <div className="pipeline2-library-empty"><Layers3 size={20} /><strong>No registered Plugins</strong><span>Register Plugins before adding them to an execution order.</span></div>
        ) : available.length === 0 ? (
          <div className="pipeline2-library-empty"><Check size={20} /><strong>{search ? 'No matching available Plugins' : 'All Plugins are in this Pipeline'}</strong><span>{search ? 'Try another name or Plugin ID.' : 'Every registered Plugin in this group is already ordered.'}</span></div>
        ) : available.map(plugin => (
          <article
            className="pipeline2-library-item"
            key={plugin.pluginId}
            draggable={!disabled}
            onDragStart={event => onDragStart(event, plugin.pluginId)}
            onDragEnd={onDragEnd}
          >
            <span className="pipeline2-library-grip" title="Drag into the Pipeline"><GripVertical size={17} /></span>
            <PipelinePluginIcon plugin={plugin} />
            <span className="pipeline2-library-copy">
              <strong title={pluginName(plugin)}>{pluginName(plugin)}</strong>
              <code title={plugin.pluginId}>{plugin.pluginId}</code>
              {plugin.deprecated && <small><CircleHelp size={11} /> Deprecated registration</small>}
            </span>
            <button type="button" className="pipeline2-library-add" disabled={disabled} onClick={() => onAdd(plugin.pluginId)} aria-label={`Add ${pluginName(plugin)} to Pipeline`} title="Add to Pipeline"><Plus size={16} /></button>
          </article>
        ))}
      </div>
      <div className="pipeline2-library-hint"><GripVertical size={14} /><span>Drag a Plugin onto a position in the Pipeline, or use + to append it.</span></div>
    </aside>
  )
}

export function PluginActivationV2Page() {
  const { environment } = useEnvironment()
  const queryClient = useQueryClient()
  const [group, setGroup] = useState<PluginGroup>('Gateway')
  const [search, setSearch] = useState('')
  const [history, setHistory] = useState<HistoryState>({ past: [], present: [], future: [] })
  const [draggedPluginId, setDraggedPluginId] = useState<string | null>(null)
  const [dropTarget, setDropTarget] = useState<{ pluginId: string; position: 'before' | 'after' } | null>(null)
  const [mobileLibraryOpen, setMobileLibraryOpen] = useState(false)
  const cleanupKeyRef = useRef<string | null>(null)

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
  const enabledPluginIds = useMemo(
    () => new Set(registrations
      .filter(plugin => settings?.gatewayActivation.some(item => item.pluginId === plugin.pluginId && item.activation === 'Enabled'))
      .map(plugin => plugin.pluginId)),
    [registrations, settings?.gatewayActivation],
  )
  const plugins = useMemo(
    () => registrations
      .filter(plugin => normalizedGroup(plugin.manifest.group) === group && enabledPluginIds.has(plugin.pluginId))
      .sort((a, b) => pluginName(a).localeCompare(pluginName(b))),
    [registrations, group, enabledPluginIds],
  )
  const pluginById = useMemo(() => new Map(plugins.map(plugin => [plugin.pluginId, plugin])), [plugins])
  const savedOrderRaw = group === 'Gateway'
    ? settings?.gatewayPluginOrder ?? []
    : settings?.serviceRoutePluginOrder ?? []
  const savedOrder = savedOrderRaw.filter(pluginId => enabledPluginIds.has(pluginId))
  const staleOrderIds = savedOrderRaw.filter(pluginId => !enabledPluginIds.has(pluginId))
  const staleOrderKey = JSON.stringify(staleOrderIds)
  const savedOrderKey = JSON.stringify(savedOrder)
  const orderedPlugins = history.present
    .map(pluginId => pluginById.get(pluginId))
    .filter((plugin): plugin is PluginRegistration => Boolean(plugin))
  const dirty = !sameOrder(history.present, savedOrder)
  const unassignedCount = plugins.filter(plugin => !history.present.includes(plugin.pluginId)).length

  useEffect(() => {
    setHistory({ past: [], present: JSON.parse(savedOrderKey) as string[], future: [] })
    setDropTarget(null)
    setDraggedPluginId(null)
  }, [savedOrderKey, group])

  useEffect(() => {
    function handleHistoryShortcut(event: KeyboardEvent) {
      if (!(event.ctrlKey || event.metaKey) || event.key.toLowerCase() !== 'z') return
      const target = event.target
      if (target instanceof HTMLElement && (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName))) return
      event.preventDefault()
      if (event.shiftKey) {
        setHistory(current => {
          if (!current.future.length) return current
          const [next, ...future] = current.future
          return { past: [...current.past, current.present], present: next, future }
        })
      } else {
        setHistory(current => {
          if (!current.past.length) return current
          const previous = current.past[current.past.length - 1]
          return { past: current.past.slice(0, -1), present: previous, future: [current.present, ...current.future] }
        })
      }
    }
    window.addEventListener('keydown', handleHistoryShortcut)
    return () => window.removeEventListener('keydown', handleHistoryShortcut)
  }, [])

  const orderMutation = useMutation({
    mutationFn: async (change: { list: PluginOrderList; order: string[] }) => {
      if (!settings) throw new Error('Plugin settings are not available.')
      return savePluginOrder(change.list, change.order, settings.revision)
    },
    onSuccess: async (result, change) => {
      queryClient.setQueryData(['plugin-settings', environment], result)
      await queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] })
    },
    onError: async () => {
      await queryClient.invalidateQueries({ queryKey: ['plugin-settings', environment] })
    },
  })

  useEffect(() => {
    if (!settings || staleOrderIds.length === 0 || orderMutation.isPending) return
    const cleanupKey = `${group}:${settings.revision}:${staleOrderKey}`
    if (cleanupKeyRef.current === cleanupKey) return
    cleanupKeyRef.current = cleanupKey
    orderMutation.mutate({
      list: group === 'Gateway' ? 'gateway' : 'service-route',
      order: savedOrder,
    })
  }, [group, settings?.revision, staleOrderKey, savedOrderKey, orderMutation.isPending])

  function commitOrder(next: string[]) {
    if (sameOrder(next, history.present)) return
    setHistory(current => ({ past: [...current.past, current.present], present: next, future: [] }))
  }

  function addPlugin(pluginId: string, atIndex = history.present.length) {
    if (orderMutation.isPending || history.present.includes(pluginId) || !pluginById.has(pluginId)) return
    const next = [...history.present]
    next.splice(Math.max(0, Math.min(atIndex, next.length)), 0, pluginId)
    commitOrder(next)
    setSearch('')
    setMobileLibraryOpen(false)
  }

  function removePlugin(pluginId: string) {
    commitOrder(history.present.filter(id => id !== pluginId))
  }

  function movePlugin(pluginId: string, direction: -1 | 1) {
    const from = history.present.indexOf(pluginId)
    const to = from + direction
    if (from < 0 || to < 0 || to >= history.present.length) return
    const next = [...history.present]
    ;[next[from], next[to]] = [next[to], next[from]]
    commitOrder(next)
  }

  function moveTo(pluginId: string, targetId: string, position: 'before' | 'after') {
    if (pluginId === targetId) return
    const current = history.present
    const sourceIndex = current.indexOf(pluginId)
    const isLibraryItem = sourceIndex < 0
    if (isLibraryItem && !pluginById.has(pluginId)) return
    const next = [...current]
    if (!isLibraryItem) next.splice(sourceIndex, 1)
    const adjustedTarget = next.indexOf(targetId)
    if (adjustedTarget < 0) return
    next.splice(adjustedTarget + (position === 'after' ? 1 : 0), 0, pluginId)
    commitOrder(next)
  }

  function handleDrop(event: DragEvent<HTMLElement>, targetId?: string) {
    event.preventDefault()
    event.stopPropagation()
    const sourceId = event.dataTransfer.getData('text/plugin-id') || draggedPluginId
    if (!sourceId) return
    if (targetId) {
      const rect = event.currentTarget.getBoundingClientRect()
      const position = event.clientY >= rect.top + rect.height / 2 ? 'after' : 'before'
      moveTo(sourceId, targetId, position)
    } else if (!history.present.includes(sourceId) && pluginById.has(sourceId)) {
      addPlugin(sourceId)
    }
    setDraggedPluginId(null)
    setDropTarget(null)
  }

  function beginDrag(event: DragEvent<HTMLElement>, pluginId: string) {
    setDraggedPluginId(pluginId)
    event.dataTransfer.effectAllowed = 'move'
    event.dataTransfer.setData('text/plugin-id', pluginId)
  }

  function undo() {
    setHistory(current => {
      if (!current.past.length) return current
      const previous = current.past[current.past.length - 1]
      return { past: current.past.slice(0, -1), present: previous, future: [current.present, ...current.future] }
    })
  }

  function redo() {
    setHistory(current => {
      if (!current.future.length) return current
      const [next, ...future] = current.future
      return { past: [...current.past, current.present], present: next, future }
    })
  }

  function save() {
    orderMutation.mutate({ list: group === 'Gateway' ? 'gateway' : 'service-route', order: history.present })
  }

  const mutationError = orderMutation.error
  const busy = orderMutation.isPending
  const library = (
    <PluginLibrary
      plugins={plugins}
      orderedIds={history.present}
      search={search}
      onSearch={setSearch}
      onAdd={addPlugin}
      disabled={busy}
      onDragStart={beginDrag}
      onDragEnd={() => setDraggedPluginId(null)}
    />
  )

  if (!environment) return <div className="page-content pipeline2-page"><div className="pipeline2-state"><AlertCircle size={22} /><h2>No Environment selected</h2><p>Select an Environment in Settings before editing Plugin execution order.</p></div></div>
  if (registrationsQuery.isPending || settingsQuery.isPending) return <div className="page-content pipeline2-page"><div className="pipeline2-state" role="status"><span className="gateway-loader" />Loading Plugin Library and execution order…</div></div>
  if (registrationsQuery.isError || settingsQuery.isError) {
    const error = registrationsQuery.error ?? settingsQuery.error
    return <div className="page-content pipeline2-page"><div className="pipeline2-state is-error" role="alert"><AlertCircle size={22} /><h2>Pipeline could not be loaded</h2><p>{error instanceof Error ? error.message : 'The Control Plane did not return the required Plugin data.'}</p><button type="button" onClick={() => { void registrationsQuery.refetch(); void settingsQuery.refetch() }}>Retry</button></div></div>
  }

  return (
    <div className="page-content pipeline2-page">
      <header className="pipeline2-hero">
        <div className="pipeline2-hero-mark"><Workflow size={23} /></div>
        <div className="pipeline2-hero-copy">
          <span className="pipeline2-eyebrow">PLUGIN ECOSYSTEM / EXECUTION DESIGN</span>
          <h1>Execution <em>Pipeline</em></h1>
          <p>Compose a clear, deterministic Plugin order. Drag Plugins from the Library into the Pipeline, then arrange the execution sequence.</p>
          <div className="pipeline2-hero-meta"><span><ShieldCheck size={14} /> Environment-wide order</span><i /><span><Activity size={14} /> Snapshot-bound configuration</span></div>
        </div>
        <div className={settings?.isDraft ? 'pipeline2-draft is-draft' : 'pipeline2-draft'}><span /><strong>{settings?.isDraft ? 'Draft changes' : 'Saved configuration'}</strong><small>{settings?.isDraft ? 'Pending Snapshot publication' : 'No pending order changes'}</small></div>
      </header>

      <div className="pipeline2-notice"><Sparkles size={17} /><p><strong>Order and Activation are separate.</strong> This workspace only defines execution order. It does not enable, disable, or activate Plugins. A published Snapshot is required before Gateway Nodes apply a changed order.</p></div>

      <div className="pipeline2-workspace">
        <div className="pipeline2-workspace-head">
          <div><span className="pipeline2-eyebrow">ORDER WORKSPACE</span><h2>Build your execution pipeline</h2><p>Only Environment-enabled Plugins are available here. Add and arrange the active Plugins in this group.</p></div>
          <div className="pipeline2-group-switch" role="tablist" aria-label="Pipeline Plugin group">
            <button type="button" role="tab" aria-selected={group === 'Gateway'} className={group === 'Gateway' ? 'is-active' : ''} onClick={() => setGroup('Gateway')}><Workflow size={15} /><span>Gateway</span><small>{settings?.gatewayPluginOrder.length ?? 0}</small></button>
            <button type="button" role="tab" aria-selected={group === 'ServiceRoute'} className={group === 'ServiceRoute' ? 'is-active' : ''} onClick={() => setGroup('ServiceRoute')}><Layers3 size={15} /><span>ServiceRoute</span><small>{settings?.serviceRoutePluginOrder.length ?? 0}</small></button>
          </div>
        </div>

        <div className="pipeline2-layout">
          {library}
          <main className="pipeline2-canvas-panel">
            <div className="pipeline2-canvas-head">
              <div><span className="pipeline2-canvas-kicker">{group.toUpperCase()} / EXECUTION FLOW</span><h3>{group} Pipeline</h3><p>{group === 'Gateway' ? 'One shared order for Gateway Plugins across this Environment.' : 'One shared order for ServiceRoute Plugins, filtered to each Route’s active Plugin set.'}</p></div>
              <div className="pipeline2-step-count"><strong>{history.present.length}</strong><span>steps</span></div>
            </div>

            <div className="pipeline2-canvas-toolbar">
              <div className="pipeline2-canvas-hint"><span className="pipeline2-flow-dot" /> Execution flows from top to bottom</div>
              <div className="pipeline2-history-actions">
                <button type="button" disabled={!history.past.length || busy} onClick={undo} title="Undo (Ctrl+Z)"><Undo2 size={15} /><span>Undo</span></button>
                <button type="button" disabled={!history.future.length || busy} onClick={redo} title="Redo (Ctrl+Shift+Z)"><Redo2 size={15} /><span>Redo</span></button>
                <button type="button" className="pipeline2-add-step" disabled={busy || unassignedCount === 0} onClick={() => { setSearch(''); if (window.matchMedia('(max-width: 700px)').matches) setMobileLibraryOpen(true); else document.querySelector<HTMLInputElement>('.pipeline2-search input')?.focus() }}><Plus size={15} /> Add Step</button>
              </div>
            </div>

            {mutationError && <div className="pipeline2-error" role="alert"><AlertCircle size={15} />{mutationError instanceof Error ? mutationError.message : 'The execution order could not be saved.'}</div>}

            <div
              className={`pipeline2-flow-canvas${draggedPluginId ? ' is-receiving' : ''}`}
              onDragOver={event => { if (!busy && draggedPluginId) { event.preventDefault(); event.dataTransfer.dropEffect = 'move' } }}
              onDrop={event => handleDrop(event)}
              aria-label={`${group} execution pipeline`}
            >
              <div className="pipeline2-flow-terminal"><span className="pipeline2-terminal-icon"><Command size={14} /></span><span>PIPELINE ENTRY</span></div>
              {orderedPlugins.length === 0 ? (
                <div className="pipeline2-empty-drop"><div className="pipeline2-empty-symbol"><Layers3 size={25} /></div><strong>Start with your first Plugin</strong><span>Drag a Plugin from the Library and drop it here, or choose Add Step.</span><small><ArrowDown size={13} /> First step begins here</small></div>
              ) : (
                <div className="pipeline2-steps">
                  {orderedPlugins.map((plugin, index) => {
                    const isDragging = draggedPluginId === plugin.pluginId
                    const targetClass = dropTarget?.pluginId === plugin.pluginId ? ` is-drop-${dropTarget.position}` : ''
                    return (
                      <div
                        className={`pipeline2-step${isDragging ? ' is-dragging' : ''}${targetClass}`}
                        key={plugin.pluginId}
                        draggable={!busy}
                        onDragStart={event => beginDrag(event, plugin.pluginId)}
                        onDragOver={event => {
                          if (busy || !draggedPluginId || draggedPluginId === plugin.pluginId) return
                          event.preventDefault()
                          event.dataTransfer.dropEffect = 'move'
                          const rect = event.currentTarget.getBoundingClientRect()
                          setDropTarget({ pluginId: plugin.pluginId, position: event.clientY >= rect.top + rect.height / 2 ? 'after' : 'before' })
                        }}
                        onDrop={event => handleDrop(event, plugin.pluginId)}
                        onDragEnd={() => { setDraggedPluginId(null); setDropTarget(null) }}
                      >
                        <div className="pipeline2-step-rail"><span>{String(index + 1).padStart(2, '0')}</span>{index < orderedPlugins.length - 1 && <i />}</div>
                        <article className="pipeline2-node">
                          <span className="pipeline2-node-grip" title="Drag to reorder"><GripVertical size={19} /></span>
                          <PipelinePluginIcon plugin={plugin} />
                          <div className="pipeline2-node-info"><span>EXECUTION STEP {index + 1}</span><strong>{pluginName(plugin)}</strong><code>{plugin.pluginId}</code></div>
                          <div className="pipeline2-node-actions">
                            <button type="button" disabled={busy || index === 0} onClick={() => movePlugin(plugin.pluginId, -1)} title="Move up" aria-label={`Move ${pluginName(plugin)} up`}><ArrowUp size={15} /></button>
                            <button type="button" disabled={busy || index === orderedPlugins.length - 1} onClick={() => movePlugin(plugin.pluginId, 1)} title="Move down" aria-label={`Move ${pluginName(plugin)} down`}><ArrowDown size={15} /></button>
                            <button type="button" className="is-remove" disabled={busy} onClick={() => removePlugin(plugin.pluginId)} title="Remove from Pipeline" aria-label={`Remove ${pluginName(plugin)} from Pipeline`}><X size={15} /></button>
                          </div>
                        </article>
                      </div>
                    )
                  })}
                </div>
              )}
              <div className="pipeline2-flow-terminal is-end"><span className="pipeline2-terminal-icon"><Check size={14} /></span><span>PIPELINE EXIT</span></div>
            </div>

            <footer className="pipeline2-savebar">
              <div className={dirty ? 'pipeline2-save-state is-dirty' : 'pipeline2-save-state'}><span />{dirty ? 'Unsaved changes' : 'All changes saved'}<small>{history.present.length} ordered · {unassignedCount} not in pipeline</small></div>
              <button type="button" className="pipeline2-discard" disabled={!dirty || busy} onClick={() => setHistory({ past: [], present: [...savedOrder], future: [] })}>Discard</button>
              <button type="button" className="pipeline2-save" disabled={!dirty || busy} onClick={save}>{busy ? <span className="pipeline2-spinner" /> : <Check size={15} />}{busy ? 'Saving…' : 'Save Pipeline'}</button>
            </footer>
          </main>
        </div>
      </div>

      <div className="pipeline2-bottom-note"><AlertCircle size={15} /><p><strong>Activation controls Pipeline eligibility.</strong> Disabled Plugins are hidden and removed from the saved order. Re-enabling a Plugin does not add it back automatically; add it from the Library when you want it in the execution order. Removing an enabled Plugin from this Pipeline does not unregister or deactivate it.</p></div>

      {mobileLibraryOpen && <div className="pipeline2-mobile-library-backdrop" onClick={() => setMobileLibraryOpen(false)}><div className="pipeline2-mobile-library" onClick={event => event.stopPropagation()}><div className="pipeline2-mobile-library-head"><strong>Plugin Library</strong><button type="button" onClick={() => setMobileLibraryOpen(false)} aria-label="Close Plugin Library"><X size={18} /></button></div>{library}</div></div>}
      <button type="button" className="pipeline2-mobile-library-toggle" onClick={() => setMobileLibraryOpen(true)}><ArrowLeft size={15} /> Plugin Library</button>
    </div>
  )
}
