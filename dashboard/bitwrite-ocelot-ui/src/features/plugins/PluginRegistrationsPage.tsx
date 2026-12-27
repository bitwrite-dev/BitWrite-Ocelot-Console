import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertCircle, CheckCircle2, Package, Plus, RefreshCw, ShieldAlert, Trash2 } from 'lucide-react'
import { getPluginCatalog, getPluginPackages, getPluginRegistrations, registerPlugin, replacePluginRegistration, unregisterPlugin, type PluginRegistration } from '../../api/plugins'

function message(error: unknown) {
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

  return <div className="page-content plugin-registrations-page">
    <div className="page-heading"><div><div className="eyebrow">PLUGIN ECOSYSTEM / LIFECYCLE</div><h1>Plugin registrations</h1><p>Manage stable Plugin identities independently from imported package versions and activation.</p></div>
      <div className="heading-actions"><button className="secondary-button" onClick={() => { void registrations.refetch(); void catalog.refetch(); void packages.refetch() }}><RefreshCw size={15}/> Refresh</button></div>
    </div>
    <section className="settings-section registration-create">
      <div className="section-heading"><div><span className="eyebrow">REGISTER AN IMPORTED PLUGIN</span><h2>Available packages</h2><p>Only Plugins with a verified imported package and Manifest are eligible.</p></div><Package size={22}/></div>
      {catalog.isPending || packages.isPending ? <p role="status">Loading imported Plugins…</p>
        : catalog.isError || packages.isError ? <div className="plugin-registration-error" role="alert"><AlertCircle size={18}/> Could not load imported packages.</div>
        : eligible.length === 0 ? <div className="plugin-registration-empty-note"><Package size={22}/><strong>No unregistered imported Plugins</strong><p>Import a valid Plugin package in Plugin catalog first. Importing does not create a Registration or activate the Plugin.</p></div>
        : <div className="registration-create-row"><select aria-label="Select imported Plugin" value={selectedPlugin} onChange={event => setSelectedPlugin(event.target.value)}><option value="">Select a Plugin package…</option>{eligible.map(item => <option key={item.pluginId!} value={item.pluginId!}>{item.manifest?.name || item.pluginId} — {item.pluginId}</option>)}</select><button className="primary-button" disabled={!selectedPlugin || busy} onClick={() => registerMutation.mutate(selectedPlugin)}><Plus size={15}/> Register Plugin</button></div>}
      {registerMutation.isSuccess && <p className="registration-success"><CheckCircle2 size={15}/> Plugin registered successfully.</p>}
    </section>
    <section className="settings-section">
      <div className="section-heading"><div><span className="eyebrow">CONTROL PLANE IDENTITY</span><h2>Registered Plugins</h2><p>{registrations.data?.totalCount ?? 0} registered Plugin identities.</p></div></div>
      {registrations.isPending ? <p role="status">Loading registrations…</p>
        : registrations.isError ? <div className="plugin-registration-error" role="alert"><AlertCircle size={18}/> {message(registrations.error)} <button className="secondary-button" onClick={() => void registrations.refetch()}>Retry</button></div>
        : registrations.data?.plugins.length === 0 ? <div className="plugin-registration-empty-note"><ShieldAlert size={22}/><strong>No Plugin registrations yet</strong><p>Choose an imported Plugin above to create its stable Control Plane identity.</p></div>
        : <div className="registration-list">{registrations.data?.plugins.map(item => <RegistrationRow key={item.pluginId} item={item} confirming={confirming === item.pluginId} busy={busy} onReplace={() => replaceMutation.mutate(item)} onConfirm={() => setConfirming(item.pluginId)} onCancel={() => setConfirming(null)} onUnregister={() => unregisterMutation.mutate(item)}/>)}</div>}
      {error && <div className="plugin-registration-error" role="alert"><AlertCircle size={17}/>{message(error)}</div>}
    </section>
  </div>
}

function RegistrationRow({ item, confirming, busy, onReplace, onConfirm, onCancel, onUnregister }: {
  item: PluginRegistration; confirming: boolean; busy: boolean; onReplace: () => void; onConfirm: () => void; onCancel: () => void; onUnregister: () => void
}) {
  return <article className="registration-row">
    <div className="registration-row-icon"><Package size={19}/></div>
    <div className="registration-row-main"><strong>{item.manifest.name || item.pluginId}</strong><code>{item.pluginId}</code><small>{item.manifest.packageId || 'Package'} · v{item.manifest.version || '—'} · {item.manifest.group === 0 ? 'Gateway' : 'ServiceRoute'}</small></div>
    <span className="plugin-state plugin-state--success"><i/>Registered</span>
    <div className="registration-row-actions"><button className="secondary-button" disabled={busy} onClick={onReplace}>Replace from catalog</button>{confirming ? <><button className="secondary-button" disabled={busy} onClick={onCancel}>Cancel</button><button className="danger-button" disabled={busy} onClick={onUnregister}>Confirm unregister</button></> : <button className="icon-button" aria-label={`Unregister ${item.pluginId}`} disabled={busy} onClick={onConfirm}><Trash2 size={16}/></button>}</div>
  </article>
}
