import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertCircle, ArrowRight, CheckCircle2, CircleDot, Fingerprint, Layers3, Package, Plus, RefreshCw, ShieldCheck, Trash2, Workflow } from 'lucide-react'
import { getPluginCatalog, getPluginPackages, getPluginRegistrations, registerPlugin, replacePluginRegistration, unregisterPlugin, type PluginRegistration } from '../../api/plugins'

function errorMessage(error: unknown) {
  return error instanceof Error ? error.message : 'An unexpected error occurred.'
}

export function PluginRegistrationsPage() {
  const client = useQueryClient()
  const [selectedPlugin, setSelectedPlugin] = useState('')
  const [confirming, setConfirming] = useState<string | null>(null)
  const registrations = useQuery({ queryKey: ['plugin-registrations'], queryFn: ({ signal }) => getPluginRegistrations(1, 50, signal) })
  const catalog = useQuery({ queryKey: ['plugin-catalog', 'registration'], queryFn: ({ signal }) => getPluginCatalog({ page: 1, pageSize: 100 }, signal) })
  const packages = useQuery({ queryKey: ['plugin-packages'], queryFn: ({ signal }) => getPluginPackages(signal) })
  const registeredIds = useMemo(() => new Set((registrations.data?.plugins ?? []).map(item => item.pluginId)), [registrations.data])
  const eligible = (catalog.data?.plugins ?? []).filter(item => item.pluginId && item.manifest && !registeredIds.has(item.pluginId) && packages.data?.some(pkg => pkg.pluginId === item.pluginId))
  const registerMutation = useMutation({
    mutationFn: registerPlugin,
    onSuccess: async () => { setSelectedPlugin(''); await client.invalidateQueries({ queryKey: ['plugin-registrations'] }); await client.invalidateQueries({ queryKey: ['plugin-catalog'] }) },
  })
  const replaceMutation = useMutation({
    mutationFn: replacePluginRegistration,
    onSuccess: async () => { await client.invalidateQueries({ queryKey: ['plugin-registrations'] }); await client.invalidateQueries({ queryKey: ['plugin-catalog'] }) },
  })
  const unregisterMutation = useMutation({
    mutationFn: unregisterPlugin,
    onSuccess: async () => { setConfirming(null); await client.invalidateQueries({ queryKey: ['plugin-registrations'] }); await client.invalidateQueries({ queryKey: ['plugin-catalog'] }) },
  })
  const busy = registerMutation.isPending || replaceMutation.isPending || unregisterMutation.isPending
  const error = registerMutation.error || replaceMutation.error || unregisterMutation.error
  const loading = registrations.isPending || catalog.isPending || packages.isPending
  const refresh = () => { void registrations.refetch(); void catalog.refetch(); void packages.refetch() }

  return <div className="page-content plugin-registrations-page">
    <header className="registration-hero">
      <div className="registration-hero-copy">
        <div className="registration-kicker"><span className="registration-kicker-mark"><Workflow size={14}/></span> PLUGIN ECOSYSTEM <span>/</span> CONTROL PLANE</div>
        <h1>Plugin <em>registrations</em></h1>
        <p>Give every imported Plugin a stable identity in your Control Plane. Registration is the bridge between a verified package and environment-wide configuration.</p>
        <div className="registration-hero-meta"><span><ShieldCheck size={14}/> Identity management</span><i/><span><Layers3 size={14}/> Environment-aware</span></div>
      </div>
      <div className="registration-hero-art" aria-hidden="true">
        <div className="registration-orbit registration-orbit--outer"/><div className="registration-orbit registration-orbit--inner"/>
        <div className="registration-art-core"><Fingerprint size={34}/><span>PLUGIN ID</span></div>
        <div className="registration-art-node registration-art-node--one"><Package size={17}/></div>
        <div className="registration-art-node registration-art-node--two"><ShieldCheck size={17}/></div>
        <div className="registration-art-node registration-art-node--three"><Workflow size={17}/></div>
      </div>
      <button className="registration-refresh" onClick={refresh} disabled={loading}><RefreshCw size={15}/> Refresh</button>
    </header>

    <section className="registration-flow" aria-label="Plugin lifecycle">
      <div className="registration-flow-step registration-flow-step--done"><span>01</span><div><strong>Import package</strong><small>Verified .nupkg</small></div><CheckCircle2 size={17}/></div>
      <div className="registration-flow-connector"/>
      <div className="registration-flow-step registration-flow-step--active"><span>02</span><div><strong>Register identity</strong><small>Stable Plugin record</small></div><CircleDot size={17}/></div>
      <div className="registration-flow-connector"/>
      <div className="registration-flow-step"><span>03</span><div><strong>Configure & publish</strong><small>Separate lifecycle step</small></div><ArrowRight size={17}/></div>
    </section>

    <div className="registration-overview">
      <div className="registration-overview-title"><span className="registration-section-index">A</span><div><h2>Registration workspace</h2><p>Register an imported package or manage existing Plugin identities.</p></div></div>
      <div className="registration-metrics">
        <div><span>REGISTERED</span><strong>{registrations.data?.totalCount ?? '—'}</strong><small>Control Plane identities</small></div>
        <div><span>AVAILABLE</span><strong>{loading ? '—' : eligible.length}</strong><small>Packages ready to register</small></div>
        <div><span>IN THIS VIEW</span><strong>{registrations.data?.plugins.length ?? '—'}</strong><small>Current page · max 50</small></div>
      </div>
    </div>

    <section className="registration-create-card">
      <div className="registration-create-intro">
        <div className="registration-create-icon"><Plus size={19}/></div>
        <div><span className="registration-eyebrow">NEW REGISTRATION</span><h3>Register an imported Plugin</h3><p>Choose a verified package. Its Manifest supplies the Plugin's declared identity.</p></div>
      </div>
      {loading ? <div className="registration-loading" role="status"><span className="registration-spinner"/> Checking imported packages and registrations…</div>
        : catalog.isError || packages.isError ? <div className="registration-alert" role="alert"><AlertCircle size={17}/><span>Could not load eligible packages. {errorMessage(catalog.error || packages.error)}</span><button className="secondary-button" onClick={refresh}>Retry</button></div>
        : eligible.length === 0 ? <div className="registration-no-packages"><Package size={21}/><div><strong>You're all caught up</strong><p>No unregistered packages are available. Import a valid Plugin package in the Catalog first; importing alone does not register or activate it.</p></div></div>
        : <div className="registration-create-controls"><label className="registration-select-wrap"><span className="sr-only">Select an imported Plugin package</span><Package size={17}/><select value={selectedPlugin} onChange={event => setSelectedPlugin(event.target.value)}><option value="">Select a Plugin package…</option>{eligible.map(item => <option key={item.pluginId!} value={item.pluginId!}>{item.manifest?.name || item.pluginId} — {item.pluginId}</option>)}</select></label><button className="registration-submit" disabled={!selectedPlugin || busy} onClick={() => registerMutation.mutate(selectedPlugin)}><Plus size={16}/>{registerMutation.isPending ? 'Registering…' : 'Create registration'}</button></div>}
      {registerMutation.isSuccess && <p className="registration-feedback registration-feedback--success"><CheckCircle2 size={15}/> Plugin identity registered successfully.</p>}
      {registerMutation.error && <p className="registration-feedback registration-feedback--error"><AlertCircle size={15}/>{errorMessage(registerMutation.error)}</p>}
      <div className="registration-create-foot"><ShieldCheck size={14}/> Registration creates a Control Plane identity only. It does not activate or deploy the Plugin.</div>
    </section>

    <section className="registration-list-section">
      <div className="registration-list-heading"><div><span className="registration-eyebrow">CONTROL PLANE INVENTORY</span><h2>Registered Plugins <span>{registrations.data?.totalCount ?? 0}</span></h2></div><small>Stable identities · independent of package versions</small></div>
      {registrations.isPending ? <div className="registration-list-placeholder" role="status">Loading registrations…</div>
        : registrations.isError ? <div className="registration-alert" role="alert"><AlertCircle size={17}/>{errorMessage(registrations.error)}<button className="secondary-button" onClick={() => void registrations.refetch()}>Retry</button></div>
        : registrations.data?.plugins.length === 0 ? <div className="registration-empty">
          <div className="registration-empty-visual"><div className="registration-empty-ring"/><div className="registration-empty-icon"><Fingerprint size={30}/></div><span className="registration-empty-spark registration-empty-spark--a"/><span className="registration-empty-spark registration-empty-spark--b"/></div>
          <div className="registration-empty-copy"><span className="registration-eyebrow">A CLEAN SLATE</span><h3>No Plugin identities yet</h3><p>Your Control Plane is ready. Register your first imported Plugin to establish its stable identity. You can then manage its lifecycle independently from package import and activation.</p><button className="registration-empty-action" disabled={!eligible.length} onClick={() => document.querySelector('.registration-select-wrap select')?.scrollIntoView({ behavior: 'smooth', block: 'center' })}>Explore available packages <ArrowRight size={15}/></button></div>
        </div> : <div className="registration-list">{registrations.data?.plugins.map(item => <RegistrationRow key={item.pluginId} item={item} confirming={confirming === item.pluginId} busy={busy} onReplace={() => replaceMutation.mutate(item)} onConfirm={() => setConfirming(item.pluginId)} onCancel={() => setConfirming(null)} onUnregister={() => unregisterMutation.mutate(item)}/>)}</div>}
      {replaceMutation.error && <div className="registration-alert" role="alert"><AlertCircle size={17}/>{errorMessage(replaceMutation.error)}</div>}
      {unregisterMutation.error && <div className="registration-alert" role="alert"><AlertCircle size={17}/>{errorMessage(unregisterMutation.error)}</div>}
    </section>
  </div>
}

function RegistrationRow({ item, confirming, busy, onReplace, onConfirm, onCancel, onUnregister }: {
  item: PluginRegistration; confirming: boolean; busy: boolean; onReplace: () => void; onConfirm: () => void; onCancel: () => void; onUnregister: () => void
}) {
  return <article className="registration-row">
    <div className="registration-row-icon"><Package size={19}/></div>
    <div className="registration-row-main"><strong>{item.manifest.name || item.pluginId}</strong><code>{item.pluginId}</code><small>{item.manifest.packageId || 'Package'} · v{item.manifest.version || '—'} · {item.manifest.group === 0 ? 'Gateway' : 'ServiceRoute'}</small></div>
    <span className="registration-row-status"><i/> Registered</span>
    <div className="registration-row-actions"><button className="secondary-button" disabled={busy} onClick={onReplace}>Replace from catalog</button>{confirming ? <><button className="secondary-button" disabled={busy} onClick={onCancel}>Cancel</button><button className="danger-button" disabled={busy} onClick={onUnregister}>Confirm unregister</button></> : <button className="icon-button" aria-label={`Unregister ${item.pluginId}`} disabled={busy} onClick={onConfirm}><Trash2 size={16}/></button>}</div>
  </article>
}
