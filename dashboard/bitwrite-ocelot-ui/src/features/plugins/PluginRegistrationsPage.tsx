import { useEffect, useMemo, useState } from 'react'
import type { MouseEvent } from 'react'
import { createPortal } from 'react-dom'
import { useEnvironment } from '../../app/environment-context'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  AlertCircle, ArrowRight, BadgeCheck, Boxes, CheckCircle2,
  Code2, Fingerprint, Layers3, Network, Package, Plus, RefreshCw,
  Search, Settings2, ShieldAlert, ShieldCheck, Trash2, Workflow, X,
} from 'lucide-react'
import {
  getAllPluginRegistrations, getPluginCatalog, getPluginConfigurationSchema, getPluginDefaultConfiguration, getPluginPackages, getPluginSettings,
  registerPlugin, replacePluginRegistration, savePluginDefaultConfiguration, savePluginOrder, setPluginActivation, unregisterPlugin,
  type PluginActivationState, type PluginCatalogEntry, type PluginPackageMetadata, type PluginRegistration,
} from '../../api/plugins'
import { PluginConfigurationEditor, isGatewayPluginGroup } from './PluginConfigurationEditor'

type RegistrationGroupFilter = 'All' | 'Gateway' | 'ServiceRoute'

type AvailablePlugin = {
  entry: PluginCatalogEntry
  packages: PluginPackageMetadata[]
  group: string
  ready: boolean
}

function errorMessage(error: unknown) {
  return error instanceof Error ? error.message : 'An unexpected error occurred.'
}

function groupLabel(value: string | number | null | undefined): string {
  const normalized = String(value ?? '').toLowerCase().replace(/[\s_-]/g, '')
  if (normalized === '1' || normalized === 'gateway') return 'Gateway'
  if (normalized === '2' || normalized === 'serviceroute') return 'ServiceRoute'
  return 'Plugin'
}

function shortDigest(value: string | null | undefined): string {
  if (!value) return 'Digest unavailable'
  return value.length > 22 ? `${value.slice(0, 12)}…${value.slice(-6)}` : value
}

export function PluginRegistrationsPage() {
  const client = useQueryClient()
  const { environment } = useEnvironment()
  const [confirming, setConfirming] = useState<string | null>(null)
  const [confirmingReplace, setConfirmingReplace] = useState<string | null>(null)
  const [search, setSearch] = useState('')
  const [groupFilter, setGroupFilter] = useState<RegistrationGroupFilter>('All')
  const [registeredSearch, setRegisteredSearch] = useState('')
  const [registeredGroupFilter, setRegisteredGroupFilter] = useState<RegistrationGroupFilter>('All')
  const [configurationPluginId, setConfigurationPluginId] = useState<string | null>(null)

  const registrations = useQuery({
    queryKey: ['plugin-registrations', environment],
    queryFn: ({ signal }) => getAllPluginRegistrations(signal),
  })
  const catalog = useQuery({
    queryKey: ['plugin-catalog', 'registration', environment],
    queryFn: ({ signal }) => getPluginCatalog({ page: 1, pageSize: 100, registered: false }, signal),
  })
  const packages = useQuery({
    queryKey: ['plugin-packages', environment],
    queryFn: ({ signal }) => getPluginPackages(signal),
  })
  const registeredCatalog = useQuery({
    queryKey: ['plugin-catalog', 'registered-config', environment],
    queryFn: ({ signal }) => getPluginCatalog({ page: 1, pageSize: 100, registered: true }, signal),
  })
  const defaultConfiguration = useQuery({
    queryKey: ['plugin-default-configuration', environment, configurationPluginId],
    queryFn: ({ signal }) => getPluginDefaultConfiguration(configurationPluginId!, signal),
    enabled: Boolean(configurationPluginId && registrations.data?.plugins.some(item =>
      item.pluginId === configurationPluginId && groupLabel(item.manifest.group) === 'ServiceRoute')) ,
  })
  const pluginSettings = useQuery({
    queryKey: ['plugin-settings', environment],
    queryFn: ({ signal }) => getPluginSettings(signal),
  })

  const availablePlugins = useMemo<AvailablePlugin[]>(() => {
    const importedByPlugin = new Map<string, PluginPackageMetadata[]>()
    for (const item of packages.data ?? []) {
      const current = importedByPlugin.get(item.pluginId) ?? []
      current.push(item)
      importedByPlugin.set(item.pluginId, current)
    }

    return (catalog.data?.plugins ?? [])
      .filter((entry): entry is PluginCatalogEntry & { pluginId: string; manifest: NonNullable<PluginCatalogEntry['manifest']> } =>
        Boolean(entry.pluginId && entry.manifest && entry.registered === false),
      )
      .map(entry => {
        const imported = [...(importedByPlugin.get(entry.pluginId) ?? [])]
          .sort((a, b) => Date.parse(b.importedAt) - Date.parse(a.importedAt))
        return {
          entry,
          packages: imported,
          group: groupLabel(entry.manifest.group ?? imported[0]?.group),
          ready: entry.discoveryState.toLowerCase() === 'available' &&
            !entry.diagnostics.some(diagnostic => ['error', 'critical', 'fatal'].includes(diagnostic.severity.toLowerCase())),
        }
      })
      .filter(item => item.packages.length > 0)
      .sort((a, b) => (a.entry.manifest.name || a.entry.pluginId).localeCompare(b.entry.manifest.name || b.entry.pluginId))
  }, [catalog.data, packages.data])

  const registerMutation = useMutation({
    mutationFn: (pluginId: string) => registerPlugin(pluginId, environment),
    onSuccess: async () => {
      await client.invalidateQueries({ queryKey: ['plugin-registrations'] })
      await client.invalidateQueries({ queryKey: ['plugin-catalog'] })
    },
  })
  const replaceMutation = useMutation({
    mutationFn: replacePluginRegistration,
    onSuccess: async () => {
      setConfirmingReplace(null)
      await client.invalidateQueries({ queryKey: ['plugin-registrations'] })
      await client.invalidateQueries({ queryKey: ['plugin-catalog'] })
    },
  })
  const activationMutation = useMutation({
    mutationFn: async ({ pluginId, activation, group }: { pluginId: string; activation: Exclude<PluginActivationState, 'Inherit'>; group: 'Gateway' | 'ServiceRoute' }) => {
      if (!pluginSettings.data) throw new Error('Plugin Activation Profile is not available. Please retry.')
      let revision = pluginSettings.data.revision
      if (activation === 'Disabled') {
        const list = group === 'Gateway' ? 'gateway' : 'service-route'
        const currentOrder = group === 'Gateway'
          ? pluginSettings.data.gatewayPluginOrder
          : pluginSettings.data.serviceRoutePluginOrder
        if (currentOrder.includes(pluginId)) {
          const updatedOrder = await savePluginOrder(list, currentOrder.filter(id => id !== pluginId), revision)
          revision = updatedOrder.revision
        }
      }
      return setPluginActivation(pluginId, activation, revision)
    },
    onSuccess: async result => {
      client.setQueryData(['plugin-settings', environment], result)
      await client.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] })
    },
    onError: async () => {
      await client.invalidateQueries({ queryKey: ['plugin-settings', environment] })
    },
  })
  const unregisterMutation = useMutation({
    mutationFn: unregisterPlugin,
    onSuccess: async () => {
      setConfirming(null)
      await client.invalidateQueries({ queryKey: ['plugin-registrations'] })
      await client.invalidateQueries({ queryKey: ['plugin-catalog'] })
    },
  })

  const busy = registerMutation.isPending || replaceMutation.isPending || unregisterMutation.isPending
  const loading = registrations.isPending || catalog.isPending || packages.isPending
  const visiblePlugins = useMemo(() => {
    const term = search.trim().toLowerCase()
    return availablePlugins.filter(item => {
      const groupMatches = groupFilter === 'All' || item.group === groupFilter
      const searchMatches = !term || [
        item.entry.pluginId,
        item.entry.manifest.name,
        item.entry.manifest.description,
        item.entry.manifest.publisher,
        item.entry.manifest.packageId,
        ...item.packages.map(pkg => pkg.packageVersion),
      ].some(value => value?.toLowerCase().includes(term))
      return groupMatches && searchMatches
    })
  }, [availablePlugins, groupFilter, search])

  const registeredPlugins = useMemo(() => {
    return (registrations.data?.plugins ?? []).filter(item => {
      const group = groupLabel(item.manifest.group)
      const groupMatches = registeredGroupFilter === 'All' || group === registeredGroupFilter
      const searchTerm = registeredSearch.trim().toLowerCase()
      const searchMatches = !searchTerm || [item.pluginId, item.manifest.name, item.manifest.description, item.manifest.publisher]
        .some(value => value?.toLowerCase().includes(searchTerm))
      return groupMatches && searchMatches
    })
  }, [registrations.data?.plugins, registeredSearch, registeredGroupFilter])

  const refresh = () => {
    void registrations.refetch()
    void catalog.refetch()
    void packages.refetch()
    void pluginSettings.refetch()
  }
  const filters: RegistrationGroupFilter[] = ['All', 'Gateway', 'ServiceRoute']

  return <div className="page-content plugin-registrations-page">
    <header className="registration-hero">
      <div className="registration-hero-copy">
        <div className="registration-kicker"><span className="registration-kicker-mark"><Workflow size={14}/></span> PLUGIN ECOSYSTEM <span>/</span> CONTROL PLANE</div>
        <h1>Plugin <em>registrations</em></h1>
        <p>Give every imported Plugin a stable identity in your Control Plane. Registration connects a verified package to the platform's configuration lifecycle.</p>
        <div className="registration-hero-meta"><span><ShieldCheck size={14}/> Identity management</span><i/><span><Layers3 size={14}/> Environment-aware</span></div>
      </div>
      <div className="registration-hero-art" aria-hidden="true">
        <div className="registration-orbit registration-orbit--outer"/><div className="registration-orbit registration-orbit--inner"/>
        <div className="registration-art-core"><Fingerprint size={34}/><span>PLUGIN ID</span></div>
        <div className="registration-art-node registration-art-node--one"><Package size={17}/></div>
        <div className="registration-art-node registration-art-node--two"><ShieldCheck size={17}/></div>
        <div className="registration-art-node registration-art-node--three"><Workflow size={17}/></div>
      </div>
      <button className="registration-refresh" type="button" onClick={refresh} disabled={loading}><RefreshCw size={15}/> Refresh</button>
    </header>

    <section className="registration-flow" aria-label="Plugin lifecycle">
      <div className="registration-flow-step registration-flow-step--done"><span>01</span><div><strong>Import package</strong><small>Verified .nupkg</small></div><CheckCircle2 size={17}/></div>
      <div className="registration-flow-connector"/>
      <div className="registration-flow-step registration-flow-step--active"><span>02</span><div><strong>Register identity</strong><small>Stable Plugin record</small></div><CircleDotIcon/></div>
      <div className="registration-flow-connector"/>
      <div className="registration-flow-step"><span>03</span><div><strong>Configure & publish</strong><small>Separate lifecycle step</small></div><ArrowRight size={17}/></div>
    </section>

    <div className="registration-overview">
      <div className="registration-overview-title"><span className="registration-section-index">A</span><div><h2>Registration workspace</h2><p>Discover imported Plugins and register their stable identities.</p></div></div>
      <div className="registration-metrics">
        <div><span>REGISTERED</span><strong>{registrations.data?.totalCount ?? '—'}</strong><small>Control Plane identities</small></div>
        <div><span>AVAILABLE</span><strong>{loading ? '—' : availablePlugins.length}</strong><small>Imported, unregistered Plugins</small></div>
        <div><span>READY TO REGISTER</span><strong>{loading ? '—' : availablePlugins.filter(item => item.ready).length}</strong><small>Manifest available</small></div>
      </div>
    </div>

    <section className="registration-discovery">
      <div className="registration-discovery-heading">
        <div><span className="registration-eyebrow">DISCOVER & REGISTER</span><h2>Available Plugins <span>{availablePlugins.length}</span></h2><p>Each card represents one Plugin identity, regardless of how many package versions have been imported.</p></div>
        <div className="registration-discovery-tools">
          <label className="registration-search"><Search size={16}/><input aria-label="Search available Plugins" value={search} onChange={event => setSearch(event.target.value)} placeholder="Search name, ID, publisher…"/>{search && <button type="button" aria-label="Clear search" onClick={() => setSearch('')}><X size={14}/></button>}</label>
          <div className="registration-filter" aria-label="Filter by Plugin group">
            {filters.map(filter => <button key={filter} type="button" className={groupFilter === filter ? 'is-active' : ''} aria-pressed={groupFilter === filter} onClick={() => setGroupFilter(filter)}>{filter === 'All' ? 'All groups' : filter}</button>)}
          </div>
        </div>
      </div>

      {loading ? <div className="registration-cards-loading" role="status"><span className="registration-spinner"/> Discovering imported Plugins…</div>
        : catalog.isError || packages.isError ? <div className="registration-alert" role="alert"><AlertCircle size={17}/><span>Could not load available Plugins. {errorMessage(catalog.error || packages.error)}</span><button className="secondary-button" type="button" onClick={refresh}>Retry</button></div>
        : availablePlugins.length === 0 ? <div className="registration-empty registration-empty--compact">
          <div className="registration-empty-visual"><div className="registration-empty-ring"/><div className="registration-empty-icon"><Fingerprint size={30}/></div></div>
          <div className="registration-empty-copy"><span className="registration-eyebrow">NOTHING TO REGISTER YET</span><h3>No imported Plugins are waiting for registration</h3><p>Import a valid Plugin package in the Catalog first. Imported packages remain separate from Control Plane registration and activation.</p><Link className="registration-empty-action" to="/plugins/catalog">Open Plugin catalog <ArrowRight size={15}/></Link></div>
        </div>
        : visiblePlugins.length === 0 ? <div className="registration-filter-empty"><Search size={20}/><strong>No Plugins match these filters</strong><p>Try another search term or view all groups.</p><button type="button" onClick={() => { setSearch(''); setGroupFilter('All') }}>Clear filters</button></div>
        : <div className="registration-card-grid">
          {visiblePlugins.map(item => <AvailablePluginCard
            key={item.entry.pluginId}
            item={item}
            busy={busy}
            registering={registerMutation.isPending && registerMutation.variables === item.entry.pluginId}
            onRegister={() => registerMutation.mutate(item.entry.pluginId)}
          />)}
        </div>}
      {registerMutation.error && <div className="registration-alert registration-alert--after" role="alert"><AlertCircle size={17}/>{errorMessage(registerMutation.error)}</div>}
      <div className="registration-create-foot"><ShieldCheck size={14}/> Registering creates a Control Plane identity only. It does not activate the Plugin or install it on Gateway Nodes.</div>
    </section>

    <section className="registration-list-section">
      <div className="registration-list-heading"><div><span className="registration-eyebrow">CONTROL PLANE INVENTORY</span><h2>Registered Plugins <span>{registrations.data?.totalCount ?? 0}</span></h2></div><small>Activation Profile · stable identities</small></div>
      <div className="registration-discovery-tools registration-registered-tools">
        <label className="registration-search"><Search size={16}/><input aria-label="Search registered Plugins" value={registeredSearch} onChange={event => setRegisteredSearch(event.target.value)} placeholder="Search registered Plugin name or ID…"/>{registeredSearch && <button type="button" aria-label="Clear registered Plugin search" onClick={() => setRegisteredSearch('')}><X size={14}/></button>}</label>
        <div className="registration-filter" aria-label="Filter registered Plugins by group">{filters.map(filter => <button key={filter} type="button" className={registeredGroupFilter === filter ? 'is-active' : ''} aria-pressed={registeredGroupFilter === filter} onClick={() => setRegisteredGroupFilter(filter)}>{filter === 'All' ? 'All groups' : filter}</button>)}</div>
      </div>
      {registrations.isPending || pluginSettings.isPending ? <div className="registration-list-placeholder" role="status">Loading registrations and Activation Profile…</div>
        : registrations.isError || pluginSettings.isError ? <div className="registration-alert" role="alert"><AlertCircle size={17}/>{errorMessage(registrations.error ?? pluginSettings.error)}<button className="secondary-button" type="button" onClick={() => { void registrations.refetch(); void pluginSettings.refetch() }}>Retry</button></div>
        : registrations.data?.plugins.length === 0 ? <div className="registration-empty registration-empty--registered">
          <div className="registration-empty-visual"><div className="registration-empty-ring"/><div className="registration-empty-icon"><Fingerprint size={30}/></div></div>
          <div className="registration-empty-copy"><span className="registration-eyebrow">A CLEAN SLATE</span><h3>No Plugin identities registered</h3><p>When you register a Plugin, its stable Control Plane identity and lifecycle metadata will appear here.</p></div>
        </div> : registeredPlugins.length === 0 ? <div className="registration-filter-empty"><Search size={20}/><strong>No registered Plugins match these filters</strong><p>Try another search term or view all groups.</p><button type="button" onClick={() => { setRegisteredSearch(''); setRegisteredGroupFilter('All') }}>Clear filters</button></div> : <div className="registration-card-grid registration-card-grid--registered">{registeredPlugins.map(item => {
          const configurationEntry = registeredCatalog.data?.plugins.find(entry =>
            entry.pluginId === item.pluginId && entry.registered === true,
          )
          return <RegistrationCard
            key={item.pluginId}
            item={item}
            configurationEntry={configurationEntry}
            confirming={confirming === item.pluginId}
            confirmingReplace={confirmingReplace === item.pluginId}
            busy={busy || activationMutation.isPending}
            activation={pluginSettings.data?.gatewayActivation.find(value => value.pluginId === item.pluginId)?.activation === 'Enabled' ? 'Enabled' : 'Disabled'}
            activationBusy={activationMutation.isPending && activationMutation.variables?.pluginId === item.pluginId}
            onToggleActivation={() => activationMutation.mutate({ pluginId: item.pluginId, group: groupLabel(item.manifest.group) as 'Gateway' | 'ServiceRoute', activation: pluginSettings.data?.gatewayActivation.find(value => value.pluginId === item.pluginId)?.activation === 'Enabled' ? 'Disabled' : 'Enabled' })}
            onReplace={() => { setConfirming(null); setConfirmingReplace(item.pluginId) }}
            onConfirmReplace={() => replaceMutation.mutate(item)}
            onCancelReplace={() => setConfirmingReplace(null)}
            onConfirm={() => { setConfirmingReplace(null); setConfirming(item.pluginId) }}
            onCancel={() => setConfirming(null)}
            onUnregister={() => unregisterMutation.mutate(item)}
            onConfigure={() => setConfigurationPluginId(item.pluginId)}
          />
        })}</div>}
      {activationMutation.error && <div className="registration-alert" role="alert"><AlertCircle size={17}/>{errorMessage(activationMutation.error)}</div>}
      {replaceMutation.error && <div className="registration-alert" role="alert"><AlertCircle size={17}/>{errorMessage(replaceMutation.error)}</div>}
      {unregisterMutation.error && <div className="registration-alert" role="alert"><AlertCircle size={17}/>{errorMessage(unregisterMutation.error)}</div>}
    </section>
    {configurationPluginId !== null && (() => {
      const selectedItem = registrations.data?.plugins.find(item => item.pluginId === configurationPluginId)
      const selectedEntry = registeredCatalog.data?.plugins.find(entry => entry.pluginId === configurationPluginId && entry.registered === true)
      if (!selectedItem || !selectedEntry) return null
      return <PluginConfigurationDrawer
        item={selectedItem}
        entry={selectedEntry}
        configuration={isGatewayPluginGroup(selectedItem.manifest.group)
          ? pluginSettings.data?.gatewayConfiguration.find(value => value.pluginId === configurationPluginId)?.configuration ?? null
          : defaultConfiguration.data?.configuration ?? null}
        revision={isGatewayPluginGroup(selectedItem.manifest.group) ? pluginSettings.data?.revision ?? -1 : defaultConfiguration.data?.revision ?? 0}
        registrationIncarnation={selectedItem.registrationIncarnation}
        scope={isGatewayPluginGroup(selectedItem.manifest.group) ? 'Gateway' : 'Service'}
        configurationReady={isGatewayPluginGroup(selectedItem.manifest.group) ? Boolean(pluginSettings.data) : Boolean(defaultConfiguration.data)}
        configurationError={isGatewayPluginGroup(selectedItem.manifest.group)
          ? pluginSettings.isError ? errorMessage(pluginSettings.error) : null
          : defaultConfiguration.isError ? errorMessage(defaultConfiguration.error) : null}
        onClose={() => setConfigurationPluginId(null)}
        onSaved={() => {
          void client.invalidateQueries({ queryKey: ['plugin-settings'] })
          void client.invalidateQueries({ queryKey: ['plugin-default-configuration', environment, configurationPluginId] })
          void client.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] })
        }}
      />
    })()}
  </div>
}

function CircleDotIcon() {
  return <div className="registration-flow-live-dot" aria-hidden="true"/>
}

function AvailablePluginCard({ item, busy, registering, onRegister }: {
  item: AvailablePlugin
  busy: boolean
  registering: boolean
  onRegister: () => void
}) {
  const manifest = item.entry.manifest!
  const latestPackage = item.packages[0]
  const versions = [...new Set(item.packages.map(pkg => pkg.packageVersion))]
  const packageName = latestPackage?.packageId || manifest.packageId || 'NuGet package'
  const groupIcon = item.group === 'Gateway' ? <Network size={20}/> : item.group === 'ServiceRoute' ? <Boxes size={20}/> : <Code2 size={20}/>
  const statusLabel = item.ready ? 'Available to register' : 'Needs attention'

  return <article className={`registration-plugin-card ${item.ready ? '' : 'registration-plugin-card--blocked'}`}>
    <div className="registration-plugin-card-topline"/>
    <div className="registration-plugin-card-header">
      <div className={`registration-plugin-mark registration-plugin-mark--${item.group === 'Gateway' ? 'gateway' : 'service'}`}>{groupIcon}<span/></div>
      <div className="registration-plugin-heading">
        <div className="registration-plugin-group">{item.group} Plugin</div>
        <h3 title={manifest.name || item.entry.pluginId}>{manifest.name || item.entry.pluginId}</h3>
      </div>
      <span className={`registration-plugin-state ${item.ready ? 'registration-plugin-state--ready' : 'registration-plugin-state--blocked'}`}><i/>{statusLabel}</span>
    </div>
    <p className="registration-plugin-description">{manifest.description || 'No description was declared in this Plugin Manifest.'}</p>
    <div className="registration-plugin-identity"><Code2 size={13}/><code>{item.entry.pluginId}</code></div>
    <div className="registration-plugin-facts">
      <div><span>PACKAGE</span><strong title={packageName}>{packageName}</strong></div>
      <div><span>PUBLISHER</span><strong title={manifest.publisher || 'Not declared'}>{manifest.publisher || 'Not declared'}</strong></div>
      <div><span>IMPORTED VERSIONS</span><strong>{versions.length} {versions.length === 1 ? 'version' : 'versions'}</strong></div>
    </div>
    <div className="registration-plugin-versions">
      <span className="registration-plugin-versions-label">VERSIONS IN STORE</span>
      <div>{versions.slice(0, 4).map(version => <span className="registration-version-chip" key={version}>v{version}</span>)}{versions.length > 4 && <span className="registration-version-more">+{versions.length - 4} more</span>}</div>
    </div>
    {item.entry.diagnostics.length > 0 && <div className="registration-plugin-diagnostics"><AlertCircle size={13}/><span>{item.entry.diagnostics[0].message}{item.entry.diagnostics.length > 1 ? ` · +${item.entry.diagnostics.length - 1} more` : ''}</span></div>}
    {registering && <RegistrationProgressBar />}
    <div className="registration-plugin-card-footer">
      <div className="registration-plugin-integrity"><BadgeCheck size={14}/><span>{latestPackage ? `SHA-256 · ${shortDigest(latestPackage.contentDigest)}` : 'Package metadata unavailable'}</span></div>
      <button type="button" className="registration-plugin-action" disabled={!item.ready || busy} onClick={onRegister}>
        {registering ? 'Registering…' : item.ready ? <><Plus size={16}/> Register Plugin</> : <><ShieldAlert size={15}/> Not ready</>}
      </button>
    </div>
  </article>
}

function RegistrationProgressBar() {
  return <div className="registration-plugin-progress">
    <div className="registration-plugin-progress-heading">
      <span className="registration-plugin-progress-pulse" aria-hidden="true"/>
      <span>Registering Plugin identity</span>
      <span className="registration-plugin-progress-caption">Please wait</span>
    </div>
    <div
      className="registration-plugin-progress-track"
      role="progressbar"
      aria-label="Plugin registration in progress"
      aria-valuetext="Registration is processing"
    >
      <span />
    </div>
    <p>Validating metadata and creating the Environment registration.</p>
  </div>
}

function formatRegistrationDate(value: string | null | undefined): string {
  if (!value) return 'Not reported'
  const date = new Date(value)
  return Number.isNaN(date.getTime()) ? 'Not reported' : date.toLocaleString()
}

function catalogAvailabilityLabel(value: string | null | undefined): string {
  if (!value) return 'Unknown'
  const normalized = value.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/[-_]/g, ' ').trim()
  return normalized ? normalized.charAt(0).toUpperCase() + normalized.slice(1) : 'Unknown'
}

function PluginConfigurationDrawer({ item, entry, configuration, revision, registrationIncarnation, scope, configurationReady, configurationError, onClose, onSaved }: {
  item: PluginRegistration
  entry: PluginCatalogEntry
  configuration: string | null
  revision: number
  registrationIncarnation: number
  scope: 'Gateway' | 'Service'
  configurationReady: boolean
  configurationError: string | null
  onClose: () => void
  onSaved: () => void
}) {
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => { if (event.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [onClose])
  const closeOnBackdrop = (event: MouseEvent<HTMLDivElement>) => {
    if (event.target === event.currentTarget) onClose()
  }
  return createPortal(<div className="snapshot-drawer-backdrop plugin-configuration-drawer-backdrop" onMouseDown={closeOnBackdrop}>
    <aside className="snapshot-drawer plugin-configuration-drawer" role="dialog" aria-modal="true" aria-label={`Configure ${item.manifest.name || item.pluginId}`}>
      <header className="snapshot-drawer-header">
        <div>
          <span className="eyebrow">{scope === 'Gateway' ? 'GATEWAY PLUGIN · ENVIRONMENT CONFIGURATION' : 'SERVICEROUTE PLUGIN · DEFAULT CONFIGURATION'}</span>
          <h2>{item.manifest.name || item.pluginId}</h2>
          <p>{item.pluginId} · {scope === 'Gateway' ? 'Desired configuration' : 'Registration-owned defaults'}</p>
        </div>
        <button type="button" className="snapshot-icon-button" aria-label="Close configuration panel" onClick={onClose}><X size={18}/></button>
      </header>
      <div className="snapshot-drawer-body">
        {!configurationReady && !configurationError && <div className="snapshot-loading">Loading Environment configuration…</div>}
        {configurationError && <div className="settings-error" role="alert"><AlertCircle size={16}/><div><strong>Configuration unavailable</strong><p>{configurationError}</p></div></div>}
        {configurationReady && <PluginConfigurationEditor
          entry={entry}
          configuration={configuration}
          revision={revision}
          onSaved={onSaved}
          onSaveConfiguration={scope === 'Gateway' ? undefined : value => savePluginDefaultConfiguration(item.pluginId, registrationIncarnation, revision, value)}
          scope={scope}
          embedded
        />}
      </div>
    </aside>
  </div>, document.body)
}

function RegistrationCard({ item, configurationEntry, confirming, confirmingReplace, busy, activation, activationBusy, onToggleActivation, onConfigure, onReplace, onConfirmReplace, onCancelReplace, onConfirm, onCancel, onUnregister }: {
  item: PluginRegistration
  configurationEntry?: PluginCatalogEntry
  activation: 'Enabled' | 'Disabled'
  activationBusy: boolean
  onToggleActivation: () => void
  onConfigure: () => void
  confirming: boolean
  confirmingReplace: boolean
  busy: boolean
  onReplace: () => void
  onConfirmReplace: () => void
  onCancelReplace: () => void
  onConfirm: () => void
  onCancel: () => void
  onUnregister: () => void
}) {
  const { environment } = useEnvironment()
  const manifest = item.manifest
  const group = groupLabel(manifest.group)
  const groupIcon = group === 'Gateway' ? <Network size={18}/> : group === 'ServiceRoute' ? <Boxes size={18}/> : <Package size={18}/>
  const availability = catalogAvailabilityLabel(item.catalogAvailability)
  const gatewayPlugin = isGatewayPluginGroup(manifest.group) && Boolean(configurationEntry)
  const configurationScope = gatewayPlugin ? 'Gateway' : 'Service'
  const configurationSchema = useQuery({
    queryKey: ['plugin-configuration-schema', environment, item.pluginId, configurationScope],
    queryFn: ({ signal }) => getPluginConfigurationSchema(item.pluginId, configurationScope, signal),
    enabled: Boolean(configurationEntry),
    retry: false,
  })
  const canConfigure = Boolean(configurationEntry) && configurationSchema.data?.isValid === true

  return <article className={`registration-plugin-card registration-plugin-card--registered registration-plugin-card--${group === 'Gateway' ? 'gateway' : 'service'}`}>
    <div className="registration-plugin-card-topline"/>
    <header className="registration-registered-header">
      <div className="registration-registered-mark">{groupIcon}</div>
      <div className="registration-registered-heading">
        <span className="registration-plugin-group">{group} Plugin</span>
        <h3 title={manifest.name || item.pluginId}>{manifest.name || item.pluginId}</h3>
        <code title={item.pluginId}>{item.pluginId}</code>
      </div>
      <span className="registration-registered-state"><i/> Registered</span>
    </header>

    {manifest.description && <p className="registration-registered-description">{manifest.description}</p>}

    <div className="registration-registered-facts">
      <div><span>PACKAGE</span><strong title={manifest.packageId || 'Not reported'}>{manifest.packageId || 'Not reported'}</strong></div>
      <div><span>VERSION</span><strong>{manifest.version ? `v${manifest.version}` : 'Not reported'}</strong></div>
      <div><span>CATALOG</span><strong title={availability}>{availability}</strong></div>
    </div>

    <div className="registration-activation-row">
      <div className="registration-activation-copy"><span className={`registration-activation-indicator ${activation === 'Enabled' ? 'is-enabled' : 'is-disabled'}`} /><span><strong>Environment activation</strong><small>{activation === 'Enabled' ? 'Enabled in desired Environment configuration' : 'Disabled in desired Environment configuration'}</small></span></div>
      <button type="button" role="switch" aria-checked={activation === 'Enabled'} aria-label={`${activation === 'Enabled' ? 'Disable' : 'Enable'} ${manifest.name || item.pluginId}`} className={`activation-toggle ${activation === 'Enabled' ? 'is-on' : ''}`} disabled={busy || activationBusy || group === 'Plugin'} onClick={onToggleActivation}><span /></button>
    </div>

    <div className="registration-registered-meta">
      <span><Fingerprint size={13}/> Incarnation {item.registrationIncarnation}</span>
      <span><Layers3 size={13}/> Revision {item.registrationRevision}</span>
      {manifest.publisher && <span><BadgeCheck size={13}/> {manifest.publisher}</span>}
    </div>

    {(confirming || confirmingReplace) && <div className={`registration-registered-confirm ${confirming ? 'registration-registered-confirm--danger' : ''}`} role="alert">
      <AlertCircle size={14}/>
      <span>{confirming
        ? 'Unregister removes this Control Plane identity. Retained references or snapshots may prevent the operation.'
        : 'Replace refreshes the registration metadata from the current Catalog entry. It does not activate or publish the Plugin.'}</span>
      <div>
        <button type="button" className="registration-registered-cancel" disabled={busy} onClick={confirming ? onCancel : onCancelReplace}>Cancel</button>
        <button type="button" className={confirming ? 'registration-registered-danger' : 'registration-registered-primary'} disabled={busy} onClick={confirming ? onUnregister : onConfirmReplace}>
          {confirming ? 'Confirm unregister' : 'Confirm replace'}
        </button>
      </div>
    </div>}

    {canConfigure && <div className="registration-configuration-action">
      <button type="button" className="registration-configuration-toggle" onClick={onConfigure}>
        <Settings2 size={14} /> Configuration <ArrowRight size={13}/>
      </button>
    </div>}

    <footer className="registration-registered-footer">
      <div className="registration-registered-integrity">
        <span className="registration-registered-integrity-icon"><ShieldCheck size={14}/></span>
        <span>{manifest.packageDigest ? shortDigest(manifest.packageDigest) : 'Package digest not reported'}</span>
      </div>
      <div className="registration-registered-actions">
        <button type="button" className="registration-registered-secondary" disabled={busy || confirming || confirmingReplace} onClick={onReplace}>Replace</button>
        <button type="button" className="registration-registered-unregister" disabled={busy || confirming || confirmingReplace} onClick={onConfirm}><Trash2 size={13}/> Unregister</button>
      </div>
    </footer>

    <details className="registration-registered-details">
      <summary>Registration details <span>View metadata</span></summary>
      <div className="registration-registered-detail-grid">
        <div><span>REGISTERED</span><strong>{formatRegistrationDate(item.registeredAt)}</strong></div>
        <div><span>LAST UPDATED</span><strong>{formatRegistrationDate(item.updatedAt)}</strong></div>
        <div><span>MANIFEST VERSION</span><strong>{manifest.manifestVersion || 'Not declared'}</strong></div>
        <div><span>LICENSE</span><strong>{manifest.license || 'Not declared'}</strong></div>
        <div><span>PUBLISHER</span><strong>{manifest.publisher || 'Not declared'}</strong></div>
        <div><span>DEPRECATION</span><strong>{item.deprecated ? 'Deprecated' : 'Not deprecated'}</strong></div>
        <div><span>DOCUMENTATION</span><strong>{manifest.documentationUrl ? <a href={manifest.documentationUrl} target="_blank" rel="noreferrer">Open documentation</a> : 'Not declared'}</strong></div>
        <div><span>SOURCE REPOSITORY</span><strong>{manifest.sourceRepository ? <a href={manifest.sourceRepository} target="_blank" rel="noreferrer">Open repository</a> : 'Not declared'}</strong></div>
        <div><span>PACKAGE DIGEST</span><strong className="registration-registered-digest">{manifest.packageDigest || 'Not reported'}</strong></div>
      </div>
      <p>Registration represents the stable Control Plane identity only. The control above edits the root Environment Activation decision in the Activation Profile; Service and Route overrides remain managed at their owning resources. Runtime availability and publication remain separate.</p>
    </details>
  </article>
}
