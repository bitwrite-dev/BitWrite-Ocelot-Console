import { Link, useParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import {
  Activity, AlertCircle, ArrowLeft, Clock3, Cpu, Package,
  RadioTower, RefreshCw, ShieldCheck, Workflow,
} from 'lucide-react'

import { getGateway, getGatewayRuntime } from '../../api/gateways'
import { environmentQueryKeys } from '../../api/query-keys'
import { useEnvironment } from '../../app/environment-context'

function dateLabel(value: string | null | undefined): string {
  if (!value) return 'Not reported'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return 'Unknown'
  return new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(date)
}

function Value({ label, value, mono = false }: { label: string; value: string | number | null | undefined; mono?: boolean }) {
  return <div className="gateway-detail-value"><span>{label}</span><strong className={mono ? 'font-mono' : ''}>{value === null || value === undefined || value === '' ? '—' : value}</strong></div>
}

function StatePanel({ title, message, retry }: { title: string; message: string; retry?: () => void }) {
  return <div className="gateway-detail-state" role="alert">
    <AlertCircle size={19} />
    <div><strong>{title}</strong><p>{message}</p>{retry && <button className="gateway-button gateway-button--secondary" onClick={retry}><RefreshCw size={14} /> Retry</button>}</div>
  </div>
}

export function GatewayDetailPage() {
  const { gatewayId = '' } = useParams()
  const { environment } = useEnvironment()
  const enabled = Boolean(environment && gatewayId)
  const gatewayQuery = useQuery({
    queryKey: environment ? environmentQueryKeys.gateway(environment, gatewayId) : ['environment', null, 'gateway', gatewayId],
    queryFn: ({ signal }) => getGateway(gatewayId, signal),
    enabled,
  })
  const runtimeQuery = useQuery({
    queryKey: environment ? [...environmentQueryKeys.gateway(environment, gatewayId), 'runtime'] : ['environment', null, 'gateway', gatewayId, 'runtime'],
    queryFn: ({ signal }) => getGatewayRuntime(gatewayId, signal),
    enabled,
  })
  const gateway = gatewayQuery.data
  const runtime = runtimeQuery.data
  const inventory = runtime?.inventory

  return <div className="page-content gateway-detail-page">
    <div className="gateway-detail-back"><Link to="/gateways"><ArrowLeft size={15} /> Gateway inventory</Link></div>
    {!environment ? (
      <StatePanel title="No Environment selected" message="Choose an Environment in Settings before loading Gateway details." />
    ) : gatewayQuery.isPending ? (
      <div className="gateway-detail-loading" role="status"><span className="gateway-loader" /> Loading Gateway identity…</div>
    ) : gatewayQuery.isError || !gateway ? (
      <StatePanel title="Gateway identity could not be loaded" message={gatewayQuery.error instanceof Error ? gatewayQuery.error.message : 'The Gateway may not exist or you may not have permission to read it.'} retry={() => void gatewayQuery.refetch()} />
    ) : <>
      <div className="page-heading gateway-detail-heading">
        <div><div className="eyebrow">GATEWAY MANAGEMENT / NODE DETAILS</div><h1>{gateway.name}</h1><p>{gateway.description || 'No description provided'}</p></div>
        <div className="gateway-detail-heading-actions">
          <span className="gateway-detail-status"><i />{gateway.status || 'Unknown'}</span>
          <button className="gateway-button gateway-button--secondary" onClick={() => { void gatewayQuery.refetch(); void runtimeQuery.refetch() }} disabled={gatewayQuery.isFetching || runtimeQuery.isFetching}><RefreshCw size={14} /> Refresh</button>
        </div>
      </div>

      <section className="gateway-detail-identity">
        <div className="gateway-detail-identity-icon"><RadioTower size={22} /></div>
        <div className="gateway-detail-identity-main"><span>PROVISIONED GATEWAY ID</span><strong className="font-mono">{gateway.id}</strong></div>
        <div className="gateway-detail-identity-meta"><span>Last heartbeat</span><strong>{dateLabel(gateway.lastHeartbeat)}</strong></div>
      </section>

      <div className="gateway-detail-section-title"><div><span className="eyebrow">NODE OBSERVATIONS</span><h2>Runtime status</h2></div><span className="gateway-detail-source">Gateway-reported · latest observation</span></div>
      {runtimeQuery.isPending ? <div className="gateway-detail-loading"><span className="gateway-loader" /> Loading runtime observation…</div> :
        runtimeQuery.isError ? <StatePanel title="Runtime observation unavailable" message={runtimeQuery.error instanceof Error ? runtimeQuery.error.message : 'Runtime data could not be retrieved. The registered identity remains available above.'} retry={() => void runtimeQuery.refetch()} /> :
        runtime ? <>
          <section className="gateway-detail-grid">
            <Value label="Runtime status" value={runtime.status} />
            <Value label="Current version" value={runtime.currentVersion} />
            <Value label="Target version" value={runtime.targetVersion} />
            <Value label="Last synchronized" value={dateLabel(runtime.lastSynchronized)} />
            <Value label="Last config applied" value={dateLabel(runtime.lastConfigApplied)} />
            <Value label="Last heartbeat" value={dateLabel(runtime.lastHeartbeat)} />
          </section>
          <section className="gateway-detail-panel">
            <div className="gateway-detail-panel-heading"><Cpu size={17} /><div><h3>Runtime information</h3><p>Values reported by this Gateway Node.</p></div></div>
            {Object.keys(runtime.runtimeInfo ?? {}).length ? <div className="gateway-detail-runtime-info">{Object.entries(runtime.runtimeInfo).map(([key, value]) => <Value key={key} label={key} value={value} mono />)}</div> : <p className="gateway-detail-empty">No runtime information has been reported.</p>}
          </section>
          <section className="gateway-detail-panel">
            <div className="gateway-detail-panel-heading"><Workflow size={17} /><div><h3>Active routes</h3><p>Routes reported as active by this Gateway.</p></div><span className="gateway-detail-count">{runtime.activeRoutes?.length ?? 0}</span></div>
            {runtime.activeRoutes?.length ? <div className="gateway-detail-chip-list">{runtime.activeRoutes.map(route => <code key={route}>{route}</code>)}</div> : <p className="gateway-detail-empty">No active routes reported.</p>}
          </section>
        </> : null}

      <div className="gateway-detail-section-title"><div><span className="eyebrow">PLUGIN RUNTIME</span><h2>Latest Plugin observation</h2></div><span className="gateway-detail-source">Observed state · not desired configuration</span></div>
      {runtimeQuery.isError ? <p className="gateway-detail-empty">Plugin observations are unavailable while the runtime endpoint cannot be read.</p> :
        inventory ? <>
          <section className="gateway-detail-grid gateway-detail-grid--inventory">
            <Value label="Protocol" value={inventory.protocolMode} />
            <Value label="Collection outcome" value={inventory.collectionOutcome} />
            <Value label="Freshness" value={inventory.isStale ? 'Stale' : 'Reported fresh'} />
            <Value label="Collected at" value={dateLabel(inventory.collectedAtUtc)} />
            <Value label="Accepted at" value={dateLabel(inventory.acceptedAtUtc)} />
            <Value label="Inventory sequence" value={inventory.sequence} />
            <Value label="Publication ID" value={inventory.publicationId} mono />
            <Value label="Snapshot ID" value={inventory.snapshotId} mono />
          </section>
          <section className="gateway-detail-panel">
            <div className="gateway-detail-panel-heading"><Package size={17} /><div><h3>Observed Plugins</h3><p>Latest inventory reported by this Gateway; no desired settings are shown here.</p></div><span className="gateway-detail-count">{inventory.plugins?.length ?? 0}</span></div>
            {inventory.plugins?.length ? <div className="gateway-plugin-table-wrap"><table className="gateway-plugin-table"><thead><tr><th>Plugin</th><th>Package</th><th>Registration</th><th>Initialization</th><th>Compatibility</th><th>Health</th><th>Active</th></tr></thead><tbody>{inventory.plugins.map(plugin => <tr key={plugin.pluginId}><td><code>{plugin.pluginId}</code></td><td>{plugin.packagePresence}</td><td>{plugin.registration}</td><td>{plugin.initialization}</td><td>{plugin.compatibility}</td><td>{plugin.health}</td><td>{plugin.active}</td></tr>)}</tbody></table></div> : <p className="gateway-detail-empty">No Plugin observations were included in the latest inventory.</p>}
          </section>
          {(inventory.diagnosticCodes?.length ?? 0) > 0 && <section className="gateway-detail-panel gateway-detail-panel--warning"><div className="gateway-detail-panel-heading"><Activity size={17} /><div><h3>Diagnostic codes</h3><p>Codes included in the latest accepted inventory.</p></div></div><div className="gateway-detail-chip-list">{inventory.diagnosticCodes.map(code => <code key={code}>{code}</code>)}</div></section>}
        </> : runtime && <section className="gateway-detail-panel"><div className="gateway-detail-panel-heading"><ShieldCheck size={17} /><div><h3>No Plugin inventory available</h3><p>The Gateway has not supplied a Plugin inventory observation.</p></div></div></section>}

      <div className="gateway-detail-section-title"><div><span className="eyebrow">REGISTRY RECORD</span><h2>Registration details</h2></div></div>
      <section className="gateway-detail-grid"><Value label="Created" value={dateLabel(gateway.createdAt)} /><Value label="Last updated" value={dateLabel(gateway.updatedAt)} /><Value label="Gateway identity" value={gateway.id} mono /></section>
      <p className="gateway-detail-footnote"><Clock3 size={14} /> Runtime and Plugin sections show the latest observations available from the Control Plane. Historical publication timelines and per-node desired configuration are intentionally not presented here.</p>
    </>}
  </div>
}
