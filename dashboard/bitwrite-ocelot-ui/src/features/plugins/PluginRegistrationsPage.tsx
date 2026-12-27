import { useMemo, useState } from 'react'
import { useEnvironment } from '../../app/environment-context'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  AlertCircle, ArrowRight, BadgeCheck, Boxes, CheckCircle2,
  Code2, Fingerprint, Layers3, Network, Package, Plus, RefreshCw,
  Search, ShieldAlert, ShieldCheck, Trash2, Workflow, X,
} from 'lucide-react'
import {
  getPluginCatalog, getPluginPackages, getPluginRegistrations,
  registerPlugin, replacePluginRegistration, unregisterPlugin,
  type PluginCatalogEntry, type PluginPackageMetadata, type PluginRegistration,
} from '../../api/plugins'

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
  const [search, setSearch] = useState('')
  const [groupFilter, setGroupFilter] = useState<RegistrationGroupFilter>('All')

  const registrations = useQuery({
    queryKey: ['plugin-registrations'],
    queryFn: ({ signal }) => getPluginRegistrations(1, 50, signal),
  })
  const catalog = useQuery({
    queryKey: ['plugin-catalog', 'registration'],
    queryFn: ({ signal }) => getPluginCatalog({ page: 1, pageSize: 100, registered: false }, signal),
  })
  const packages = useQuery({
    queryKey: ['plugin-packages'],
    queryFn: ({ signal }) => getPluginPackages(signal),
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
      await client.invalidateQueries({ queryKey: ['plugin-registrations'] })
      await client.invalidateQueries({ queryKey: ['plugin-catalog'] })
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

  const refresh = () => {
    void registrations.refetch()
    void catalog.refetch()
    void packages.refetch()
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
      <div className="registration-list-heading"><div><span className="registration-eyebrow">CONTROL PLANE INVENTORY</span><h2>Registered Plugins <span>{registrations.data?.totalCount ?? 0}</span></h2></div><small>Stable identities · independent of package versions</small></div>
      {registrations.isPending ? <div className="registration-list-placeholder" role="status">Loading registrations…</div>
        : registrations.isError ? <div className="registration-alert" role="alert"><AlertCircle size={17}/>{errorMessage(registrations.error)}<button className="secondary-button" type="button" onClick={() => void registrations.refetch()}>Retry</button></div>
        : registrations.data?.plugins.length === 0 ? <div className="registration-empty registration-empty--registered">
          <div className="registration-empty-visual"><div className="registration-empty-ring"/><div className="registration-empty-icon"><Fingerprint size={30}/></div></div>
          <div className="registration-empty-copy"><span className="registration-eyebrow">A CLEAN SLATE</span><h3>No Plugin identities registered</h3><p>When you register a Plugin, its stable Control Plane identity and lifecycle metadata will appear here.</p></div>
        </div> : <div className="registration-list">{registrations.data?.plugins.map(item => <RegistrationRow key={item.pluginId} item={item} confirming={confirming === item.pluginId} busy={busy} onReplace={() => replaceMutation.mutate(item)} onConfirm={() => setConfirming(item.pluginId)} onCancel={() => setConfirming(null)} onUnregister={() => unregisterMutation.mutate(item)}/>)}</div>}
      {replaceMutation.error && <div className="registration-alert" role="alert"><AlertCircle size={17}/>{errorMessage(replaceMutation.error)}</div>}
      {unregisterMutation.error && <div className="registration-alert" role="alert"><AlertCircle size={17}/>{errorMessage(unregisterMutation.error)}</div>}
    </section>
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

function RegistrationRow({ item, confirming, busy, onReplace, onConfirm, onCancel, onUnregister }: {
  item: PluginRegistration; confirming: boolean; busy: boolean; onReplace: () => void; onConfirm: () => void; onCancel: () => void; onUnregister: () => void
}) {
  return <article className="registration-row">
    <div className="registration-row-icon"><Package size={19}/></div>
    <div className="registration-row-main"><strong>{item.manifest.name || item.pluginId}</strong><code>{item.pluginId}</code><small>{item.manifest.packageId || 'Package'} · v{item.manifest.version || '—'} · {groupLabel(item.manifest.group)}</small></div>
    <span className="registration-row-status"><i/> Registered</span>
    <div className="registration-row-actions"><button className="secondary-button" type="button" disabled={busy} onClick={onReplace}>Replace from catalog</button>{confirming ? <><button className="secondary-button" type="button" disabled={busy} onClick={onCancel}>Cancel</button><button className="danger-button" type="button" disabled={busy} onClick={onUnregister}>Confirm unregister</button></> : <button className="icon-button" type="button" aria-label={`Unregister ${item.pluginId}`} disabled={busy} onClick={onConfirm}><Trash2 size={16}/></button>}</div>
  </article>
}
