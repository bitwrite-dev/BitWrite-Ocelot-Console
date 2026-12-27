import { useMemo, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  Activity, AlertCircle, ArrowLeft, ArrowRight, BookOpen, CheckCircle2,
  CircleHelp, Code2, ExternalLink, FileArchive, Fingerprint, Package,
  RefreshCw, ShieldAlert, ShieldCheck, Upload,
} from 'lucide-react'

import {
  getPluginCatalog, getPluginPackages, getPluginObservations, getPluginReferences, importPluginPackage,
  type PluginCatalogEntry, type PluginPackageMetadata,
} from '../../api/plugins'

const PAGE_SIZE = 12
const MAX_PACKAGE_BYTES = 100 * 1024 * 1024

function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes < 0) return '—'
  if (bytes < 1024) return bytes + ' B'
  const units = ['KB', 'MB', 'GB']
  let value = bytes / 1024
  let unit = 0
  while (value >= 1024 && unit < units.length - 1) { value /= 1024; unit++ }
  return value.toFixed(value >= 10 ? 1 : 2) + ' ' + units[unit]
}

function formatDate(value: string | null | undefined): string {
  if (!value) return '—'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return 'Unknown'
  return new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(date)
}

function shortDigest(value: string): string {
  return value.length > 20 ? value.slice(0, 12) + '…' + value.slice(-6) : value
}

function stateTone(value: string): string {
  const state = value.toLowerCase()
  if (state.includes('rejected') || state.includes('loadfailed') || state.includes('error') || state.includes('failed')) return 'danger'
  if (state.includes('warning') || state.includes('incompatible')) return 'warning'
  if (state === 'available' || state === 'valid') return 'success'
  return 'neutral'
}

function StateLabel({ value }: { value: string }) {
  return <span className={'plugin-state plugin-state--' + stateTone(value)}><i />{value || 'Unknown'}</span>
}

function RegistrationLabel({ registered }: { registered: boolean | null }) {
  if (registered === true) return <span className="plugin-registration plugin-registration--registered"><CheckCircle2 size={13} /> Registered</span>
  if (registered === false) return <span className="plugin-registration plugin-registration--not-registered">Not registered</span>
  return <span className="plugin-registration plugin-registration--unknown"><CircleHelp size={13} /> Unknown</span>
}

function CatalogCard({ entry, packages }: { entry: PluginCatalogEntry; packages: PluginPackageMetadata[] }) {
  const manifest = entry.manifest
  const pluginId = entry.pluginId || manifest?.id || 'unknown'
  const pluginPackages = packages.filter(item => item.pluginId === pluginId)
  const diagnostics = entry.diagnostics || []
  const compatibility = manifest?.compatibility
  const referencesQuery = useQuery({
    queryKey: ['plugin-references', pluginId],
    queryFn: ({ signal }) => getPluginReferences(pluginId, signal),
    enabled: entry.registered === true && pluginId !== 'unknown',
  })
  const observationsQuery = useQuery({
    queryKey: ['plugin-observations', pluginId],
    queryFn: ({ signal }) => getPluginObservations(pluginId, signal),
    enabled: entry.registered === true && pluginId !== 'unknown',
  })

  return (
    <article className="plugin-catalog-card">
      <div className="plugin-catalog-card__top">
        <div className="plugin-catalog-icon"><Package size={20} /></div>
        <div className="plugin-catalog-card__identity">
          <h2>{manifest?.name || entry.pluginId || 'Unidentified Plugin'}</h2>
          <code>{pluginId}</code>
        </div>
        <StateLabel value={entry.discoveryState} />
      </div>
      <p className="plugin-catalog-description">{manifest?.description || 'No description provided by this Plugin Manifest.'}</p>
      <div className="plugin-catalog-meta">
        <span><strong>Version</strong>{manifest?.version || '—'}</span>
        <span><strong>Group</strong>{manifest?.group ?? '—'}</span>
        <span><strong>Publisher</strong>{manifest?.publisher || 'Not declared'}</span>
      </div>
      <div className="plugin-catalog-card__footer">
        <RegistrationLabel registered={entry.registered} />
        <span className="plugin-package-count"><FileArchive size={13} /> {pluginPackages.length} stored package{pluginPackages.length === 1 ? '' : 's'}</span>
      </div>
      <details className="plugin-catalog-details">
        <summary>Manifest details <span>View metadata</span></summary>
        <div className="plugin-catalog-details__body">
          <div className="plugin-detail-grid">
            <div><small>Manifest schema</small><strong>{manifest?.manifestVersion || '—'}</strong></div>
            <div><small>NuGet Package ID</small><strong>{manifest?.packageId || '—'}</strong></div>
            <div><small>License</small><strong>{manifest?.license || '—'}</strong></div>
          </div>
          {compatibility && <section className="plugin-detail-section">
            <h3><ShieldCheck size={14} /> Host compatibility</h3>
            <p>Minimum BitWrite: {compatibility.minimumBitWriteVersion || 'Not declared'}</p>
            <p>Target frameworks: {compatibility.supportedTargetFrameworks?.join(', ') || 'Not declared'}</p>
            <p>Ocelot versions: {compatibility.supportedOcelotVersions?.join(', ') || 'Not declared'}</p>
          </section>}
          {manifest?.dependencies && manifest.dependencies.length > 0 && <section className="plugin-detail-section">
            <h3><Package size={14} /> Plugin dependencies</h3>
            {manifest.dependencies.map((dependency, index) => <p key={dependency.pluginId || index}>
              <code>{dependency.pluginId || 'Unknown Plugin'}</code>
              {dependency.minimumVersion ? ' · minimum ' + dependency.minimumVersion : ''}
              {dependency.isOptional ? ' · optional' : ' · required'}
            </p>)}
          </section>}
          {(manifest?.provides?.length || manifest?.requires?.length) ? <section className="plugin-detail-section">
            <h3><Activity size={14} /> Descriptive metadata</h3>
            {manifest.provides?.length ? <p>Provides: {manifest.provides.join(', ')}</p> : null}
            {manifest.requires?.length ? <p>Requires: {manifest.requires.join(', ')}</p> : null}
          </section> : null}
          <div className="plugin-catalog-links">
            {manifest?.documentationUrl && <a href={manifest.documentationUrl} target="_blank" rel="noreferrer"><BookOpen size={13} /> Documentation <ExternalLink size={12} /></a>}
            {manifest?.sourceRepository && <a href={manifest.sourceRepository} target="_blank" rel="noreferrer"><Code2 size={13} /> Source <ExternalLink size={12} /></a>}
          </div>
          {diagnostics.length > 0 && <section className="plugin-detail-section plugin-diagnostics">
            <h3><AlertCircle size={14} /> Discovery diagnostics ({diagnostics.length})</h3>
            {diagnostics.map((diagnostic, index) => <div className="plugin-diagnostic" key={diagnostic.code + '-' + index}>
              <div><strong>{diagnostic.code}</strong><StateLabel value={diagnostic.severity} /></div>
              <p>{diagnostic.message}</p>
              <small>{diagnostic.stage}{diagnostic.path ? ' · ' + diagnostic.path : ''}</small>
            </div>)}
          </section>}
          {entry.registered === true && <section className="plugin-detail-section">
            <h3><Fingerprint size={14} /> Configuration references</h3>
            {referencesQuery.isPending ? <p>Loading configuration references…</p>
              : referencesQuery.isError ? <p role="alert">Configuration references unavailable: {referencesQuery.error instanceof Error ? referencesQuery.error.message : 'Unknown error'}</p>
              : referencesQuery.data.references.length === 0 ? <p>No Draft or Snapshot references were found.</p>
              : referencesQuery.data.references.map((reference, index) => <div className="plugin-diagnostic" key={reference.type + ':' + reference.id + ':' + index}>
                <div><strong>{reference.type}</strong><StateLabel value={reference.state || 'Unknown'} /></div>
                <p>{reference.id}{reference.environment ? ' · Environment ' + reference.environment : ''}</p>
                {reference.location && <small>{reference.location}</small>}
              </div>)}
          </section>}
          {entry.registered !== true && <section className="plugin-detail-section"><h3><Fingerprint size={14} /> Configuration references</h3><p>References are available after Control Plane registration.</p></section>}
          {entry.registered === true && <section className="plugin-detail-section">
            <h3><Activity size={14} /> Gateway Runtime observations</h3>
            {observationsQuery.isPending ? <p>Loading Gateway observations…</p>
              : observationsQuery.isError ? <p role="alert">Runtime observations unavailable: {observationsQuery.error instanceof Error ? observationsQuery.error.message : 'Unknown error'}</p>
              : observationsQuery.data.observations.length === 0 ? <p>No Gateway Nodes are registered in this Environment.</p>
              : observationsQuery.data.observations.map(observation => <div className="plugin-diagnostic" key={observation.gatewayId}>
                <div><strong>Gateway {observation.gatewayId}</strong><StateLabel value={observation.observationState === 'Reported' ? observation.freshness : observation.observationState} /></div>
                <p>Package: {observation.packagePresence} · Runtime registration: {observation.runtimeRegistration}</p>
                <p>Initialization: {observation.initialization} · Compatibility: {observation.compatibility}</p>
                <p>Health: {observation.health} · Active: {observation.active}</p>
                <small>{observation.activePublicationId ? 'Publication ' + observation.activePublicationId : 'No active Publication reported'}{observation.activeSnapshotId ? ' · Snapshot ' + observation.activeSnapshotId : ''}</small>
                {observation.diagnosticCodes.length > 0 && <small>Diagnostics: {observation.diagnosticCodes.join(', ')}</small>}
              </div>)}
          </section>}
          {entry.registered !== true && <section className="plugin-detail-section"><h3><Activity size={14} /> Gateway Runtime observations</h3><p>Runtime observations are available after Control Plane registration.</p></section>}
          {pluginPackages.length > 0 && <section className="plugin-detail-section">
            <h3><FileArchive size={14} /> Imported package versions</h3>
            {pluginPackages.map(item => <div className="plugin-package-row" key={item.packageId + '@' + item.packageVersion}>
              <span><strong>{item.packageVersion}</strong><small>{item.packageId} · {formatBytes(item.packageSize)}</small></span>
              <code title={item.contentDigest}>{shortDigest(item.contentDigest)}</code>
            </div>)}
          </section>}
          {manifest?.packageDigest && <p className="plugin-manifest-digest">Manifest package digest: <code>{shortDigest(manifest.packageDigest)}</code></p>}
        </div>
      </details>
    </article>
  )
}

export function PluginCatalogPage() {
  const queryClient = useQueryClient()
  const fileInput = useRef<HTMLInputElement>(null)
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [discoveryState, setDiscoveryState] = useState('')
  const [registrationFilter, setRegistrationFilter] = useState('all')
  const [localError, setLocalError] = useState<string | null>(null)

  const catalogQuery = useQuery({
    queryKey: ['plugin-catalog', page, PAGE_SIZE, discoveryState, registrationFilter],
    queryFn: ({ signal }) => getPluginCatalog({
      page, pageSize: PAGE_SIZE, state: discoveryState || undefined,
      registered: registrationFilter === 'all' ? undefined : registrationFilter === 'registered',
    }, signal),
  })
  const packagesQuery = useQuery({
    queryKey: ['plugin-packages'],
    queryFn: ({ signal }) => getPluginPackages(signal),
  })
  const importMutation = useMutation({
    mutationFn: importPluginPackage,
    onSuccess: async () => {
      setLocalError(null)
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['plugin-packages'] }),
        queryClient.invalidateQueries({ queryKey: ['plugin-catalog'] }),
      ])
    },
  })

  const packages = packagesQuery.data || []
  const filteredPlugins = useMemo(() => {
    const term = search.trim().toLocaleLowerCase()
    const plugins = catalogQuery.data?.plugins || []
    if (!term) return plugins
    return plugins.filter(entry => [
      entry.pluginId, entry.manifest?.name, entry.manifest?.publisher,
      entry.manifest?.description, entry.manifest?.packageId,
    ].some(value => value?.toLocaleLowerCase().includes(term)))
  }, [catalogQuery.data, search])
  const totalPages = Math.max(1, Math.ceil((catalogQuery.data?.totalCount || 0) / PAGE_SIZE))

  function handleFile(file: File | undefined) {
    setLocalError(null)
    if (!file) return
    if (!file.name.toLowerCase().endsWith('.nupkg')) {
      setLocalError('Select a NuGet Plugin package with the .nupkg extension.')
      return
    }
    if (file.size > MAX_PACKAGE_BYTES) {
      setLocalError('The selected package exceeds the 100 MB server limit.')
      return
    }
    importMutation.mutate(file)
  }

  return (
    <div className="page-content plugin-catalog-page">
      <div className="page-heading">
        <div><div className="eyebrow">PLUGIN ECOSYSTEM / PACKAGE CATALOG</div><h1>Plugin catalog</h1><p>Discover Plugin metadata and manage verified packages stored by the Control Plane.</p></div>
        <div className="plugin-catalog-heading-actions">
          <button className="plugin-button plugin-button--secondary" type="button" onClick={() => { void catalogQuery.refetch(); void packagesQuery.refetch() }} disabled={catalogQuery.isFetching || packagesQuery.isFetching}>
            <RefreshCw size={14} /> Refresh
          </button>
          <button className="plugin-button plugin-button--primary" type="button" onClick={() => fileInput.current?.click()} disabled={importMutation.isPending}>
            <Upload size={15} /> {importMutation.isPending ? 'Verifying package…' : 'Import package'}
          </button>
          <input ref={fileInput} className="plugin-file-input" type="file" accept=".nupkg,application/octet-stream" aria-label="Select NuGet Plugin package"
            onChange={event => { handleFile(event.currentTarget.files?.[0]); event.currentTarget.value = '' }} />
        </div>
      </div>

      <div className="plugin-catalog-notice">
        <ShieldAlert size={17} />
        <p><strong>Import is not installation or activation.</strong> The Control Plane verifies the package signature and stores its immutable contents. Importing does not register the Plugin, activate it, or change any Gateway Node.</p>
      </div>
      {localError && <div className="plugin-feedback plugin-feedback--error" role="alert">{localError}</div>}
      {importMutation.isError && <div className="plugin-feedback plugin-feedback--error" role="alert">Package import failed: {importMutation.error instanceof Error ? importMutation.error.message : 'Unknown error'}</div>}
      {importMutation.isSuccess && <div className="plugin-feedback plugin-feedback--success" role="status">Package {importMutation.data.packageId} {importMutation.data.packageVersion} was verified and stored. No Plugin activation was changed.</div>}

      <section className="plugin-catalog-section">
        <div className="plugin-catalog-section-heading">
          <div><span className="eyebrow">DISCOVERY</span><h2>Plugin manifests</h2><p>Manifest identity and Control Plane registration are separate facts.</p></div>
          <span className="plugin-section-count">{catalogQuery.data?.totalCount ?? '—'} entries</span>
        </div>
        <div className="plugin-catalog-filters">
          <label className="plugin-search"><span>Search this page</span><input value={search} onChange={event => setSearch(event.target.value)} placeholder="Plugin name, ID, publisher…" /></label>
          <label><span>Discovery state</span><select value={discoveryState} onChange={event => { setDiscoveryState(event.target.value); setPage(1) }}><option value="">All states</option><option value="Available">Available</option><option value="Rejected">Rejected</option><option value="LoadFailed">Load failed</option></select></label>
          <label><span>Registration</span><select value={registrationFilter} onChange={event => { setRegistrationFilter(event.target.value); setPage(1) }}><option value="all">All</option><option value="registered">Registered</option><option value="not-registered">Not registered</option></select></label>
        </div>
        {catalogQuery.isPending ? <div className="plugin-catalog-state" role="status"><span className="gateway-loader" /> Loading Plugin catalog…</div>
          : catalogQuery.isError ? <div className="plugin-catalog-state plugin-catalog-state--error" role="alert"><AlertCircle size={20} /><strong>Plugin catalog could not be loaded</strong><p>{catalogQuery.error instanceof Error ? catalogQuery.error.message : 'An unexpected error occurred.'}</p><button className="plugin-button plugin-button--secondary" type="button" onClick={() => void catalogQuery.refetch()}>Try again</button></div>
          : filteredPlugins.length === 0 ? <div className="plugin-catalog-state"><Package size={22} /><strong>{search ? 'No matching Plugins' : 'No Plugin manifests found'}</strong><p>{search ? 'Try another search term or adjust the filters.' : 'The catalog will show Plugin manifests discovered by the Control Plane.'}</p></div>
          : <div className="plugin-catalog-grid">{filteredPlugins.map((entry, index) => <CatalogCard key={(entry.pluginId || 'unknown') + '-' + index} entry={entry} packages={packages} />)}</div>}
        {catalogQuery.data && catalogQuery.data.totalCount > PAGE_SIZE && <div className="plugin-catalog-pagination">
          <span>Page {catalogQuery.data.page} of {totalPages}</span>
          <div><button className="plugin-button plugin-button--secondary" type="button" aria-label="Previous page" disabled={page <= 1 || catalogQuery.isFetching} onClick={() => setPage(current => Math.max(1, current - 1))}><ArrowLeft size={14} /> Previous</button>
            <button className="plugin-button plugin-button--secondary" type="button" aria-label="Next page" disabled={page >= totalPages || catalogQuery.isFetching} onClick={() => setPage(current => Math.min(totalPages, current + 1))}>Next <ArrowRight size={14} /></button></div>
        </div>}
      </section>

      <section className="plugin-catalog-section plugin-package-inventory">
        <div className="plugin-catalog-section-heading">
          <div><span className="eyebrow">CONTROL PLANE STORAGE</span><h2>Imported packages</h2><p>Immutable package versions available in the Control Plane package store.</p></div>
          <span className="plugin-section-count">{packages.length} packages</span>
        </div>
        {packagesQuery.isPending ? <div className="plugin-catalog-state" role="status"><span className="gateway-loader" /> Loading package inventory…</div>
          : packagesQuery.isError ? <div className="plugin-catalog-state plugin-catalog-state--error" role="alert"><AlertCircle size={20} /><strong>Package inventory could not be loaded</strong><p>{packagesQuery.error instanceof Error ? packagesQuery.error.message : 'An unexpected error occurred.'}</p><button className="plugin-button plugin-button--secondary" type="button" onClick={() => void packagesQuery.refetch()}>Try again</button></div>
          : packages.length === 0 ? <div className="plugin-catalog-state plugin-catalog-state--compact"><FileArchive size={20} /><strong>No packages imported</strong><p>Import a signed .nupkg package to add an immutable version to Control Plane storage.</p></div>
          : <div className="plugin-package-table-wrap"><table className="plugin-package-table">
            <thead><tr><th>Plugin</th><th>Package</th><th>Group</th><th>Size</th><th>SHA-256 digest</th><th>Imported</th></tr></thead>
            <tbody>{packages.map(item => <tr key={item.packageId + '@' + item.packageVersion}>
              <td><strong>{item.pluginName}</strong><small>{item.pluginId}</small></td>
              <td><strong>{item.packageId}</strong><small>{item.packageVersion}</small></td>
              <td>{item.group}</td><td>{formatBytes(item.packageSize)}</td>
              <td><code title={item.contentDigest}>{shortDigest(item.contentDigest)}</code></td>
              <td><span>{formatDate(item.importedAt)}</span><small>{item.importedBy}</small></td>
            </tr>)}</tbody>
          </table></div>}
      </section>

      <div className="plugin-catalog-integrity-note">
        <div><Fingerprint size={16} /></div>
        <p><strong>Package identity is immutable.</strong> A package ID and version cannot be imported again with different content. The displayed digest identifies the exact stored bytes; Gateway package presence and active Runtime state are reported separately in the Runtime observations view.</p>
      </div>
    </div>
  )
}
