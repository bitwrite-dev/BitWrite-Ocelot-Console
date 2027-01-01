import { useMemo, useState } from 'react'
import { useQueries, useQuery } from '@tanstack/react-query'
import { Activity, CheckCircle2, CircleHelp, Clock3, Layers3, Minus, Plus, RadioTower, RefreshCw, Server, XCircle } from 'lucide-react'
import { getGateways, getGatewayRuntime, type GatewayRecord, type GatewayRuntimeDetail } from '../../api/gateways'
import { useEnvironment } from '../../app/environment-context'
import type { Publication } from '../../api/publications'

type NodeState = 'synchronized' | 'converging' | 'failed' | 'unknown'
const meta: Record<NodeState, { label: string; tone: string }> = {
  synchronized: { label: 'Synchronized', tone: 'success' },
  converging: { label: 'Converging', tone: 'warning' },
  failed: { label: 'Failure reported', tone: 'failed' },
  unknown: { label: 'Unknown / stale', tone: 'unknown' },
}
export function getPublicationNodeState(
  gateway: GatewayRecord,
  runtime: GatewayRuntimeDetail | undefined,
  desired: number | null,
  runtimeUnavailable = false,
): NodeState {
  // Active is only meaningful while the Control Plane heartbeat is recent.
  const gatewayIsActive = gateway.status.trim().toLowerCase() === 'active'
  if (!gatewayIsActive || !gateway.lastHeartbeat) return 'unknown'
  const heartbeatTime = Date.parse(gateway.lastHeartbeat)
  const heartbeatAgeMs = Date.now() - heartbeatTime
  if (!Number.isFinite(heartbeatTime) || heartbeatAgeMs < 0 || heartbeatAgeMs > 120_000) return 'unknown'

  // A failed runtime request is missing evidence, not evidence of convergence.
  if (runtimeUnavailable) return 'unknown'

  const runtimeStatus = (runtime?.status ?? '').toLowerCase()
  if (runtimeStatus.includes('fail') || runtimeStatus.includes('error') || runtimeStatus.includes('degraded')) {
    return 'failed'
  }

  if (desired === null) return 'unknown'
  if (runtime?.currentVersion == null) return 'converging'
  return runtime.currentVersion === desired ? 'synchronized' : 'converging'
}
function ago(value: string | null) {
  if (!value) return 'No heartbeat reported'
  const seconds = Math.max(0, Math.floor((Date.now() - new Date(value).getTime()) / 1000))
  if (!Number.isFinite(seconds)) return 'Timestamp unavailable'
  return seconds < 60 ? `Last heartbeat ${seconds}s ago` : seconds < 3600 ? `Last heartbeat ${Math.floor(seconds / 60)}m ago` : `Last heartbeat ${Math.floor(seconds / 3600)}h ago`
}
export function PublicationTopology({ current }: { current: Publication | null }) {
  const { environment } = useEnvironment()
  const [zoom, setZoom] = useState(1)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const inventory = useQuery({
    queryKey: ['publication-topology', environment, 'gateways'],
    queryFn: ({ signal }) => getGateways({ page: 1, pageSize: 100 }, signal),
    enabled: Boolean(environment),
    refetchInterval: 10000,
  })
  const gateways = inventory.data?.gateways ?? []
  const runtimeQueries = useQueries({ queries: gateways.map(g => ({
    queryKey: ['publication-topology', environment, 'runtime', g.id],
    queryFn: ({ signal }: { signal: AbortSignal }) => getGatewayRuntime(g.id, signal),
    enabled: Boolean(environment),
    refetchInterval: 10000,
  })) })
  const nodes = gateways.map((gateway, i) => ({
    gateway,
    runtime: runtimeQueries[i]?.data,
    runtimeUnavailable: Boolean(runtimeQueries[i]?.isError || runtimeQueries[i]?.isPending),
  }))
  const desired = current?.snapshotVersion ?? null
  const counts = nodes.reduce((a, n) => { a[getPublicationNodeState(n.gateway, n.runtime, desired, n.runtimeUnavailable)]++; return a }, { synchronized: 0, converging: 0, failed: 0, unknown: 0 })
  const selected = nodes.find(n => n.gateway.id === selectedId)
  const positions = useMemo(() => nodes.map((n, i) => {
    const angle = 2 * Math.PI * i / Math.max(nodes.length, 1) - Math.PI / 2
    return { ...n, x: 50 + Math.cos(angle) * 36, y: 50 + Math.sin(angle) * 36 }
  }), [nodes.map(n => n.gateway.id).join('|'), runtimeQueries.map(q => q.dataUpdatedAt).join('|')])
  const refreshing = inventory.isFetching || runtimeQueries.some(q => q.isFetching)
  return <section className="publication-topology">
    <header className="publication-topology-head">
      <div><span className="eyebrow"><Activity size={13}/> RELEASE CONTROL ROOM</span><h2>Environment release topology</h2><p>One desired Snapshot, observed independently by every Gateway Node.</p></div>
      <div className="publication-topology-tools"><button aria-label="Zoom out" onClick={() => setZoom(v => Math.max(.75, v - .1))}><Minus size={15}/></button><span>{Math.round(zoom * 100)}%</span><button aria-label="Zoom in" onClick={() => setZoom(v => Math.min(1.3, v + .1))}><Plus size={15}/></button><button aria-label="Refresh runtime observations" onClick={() => { void inventory.refetch(); runtimeQueries.forEach(q => void q.refetch()) }} disabled={refreshing}><RefreshCw size={14}/></button></div>
    </header>
    <div className="publication-topology-legend">{(['synchronized','converging','failed','unknown'] as const).map(k=><div key={k}><strong className={`tone-${meta[k].tone}`}>{counts[k]}</strong><span>{meta[k].label}</span></div>)}</div>
    <div className="publication-topology-layout">
      <div className="publication-topology-main">
        {inventory.isPending ? <div className="publication-topology-empty"><Activity className="spin"/> Loading Gateway Nodes and runtime observations…</div> : inventory.isError ? <div className="publication-topology-empty"><CircleHelp/> Runtime observations could not be loaded.</div> : nodes.length === 0 ? <div className="publication-topology-empty"><Server/> No Gateway Nodes are registered in this Environment.</div> :
        <div className="publication-topology-canvas"><div className="publication-topology-stage" style={{ transform: `scale(${zoom})` }}>
          <svg viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">{positions.map(n=>{const state=getPublicationNodeState(n.gateway,n.runtime,desired,n.runtimeUnavailable);return <g key={n.gateway.id}><path className={`topology-edge tone-${meta[state].tone}`} d={`M50 50 L${n.x} ${n.y}`}/>{state==='synchronized'&&<circle r="0.8" className="topology-particle"><animateMotion dur="3.2s" repeatCount="indefinite" path={`M50 50 L${n.x} ${n.y}`}/></circle>}</g>})}</svg>
          <div className="topology-current"><Layers3 size={21}/><small>CURRENT VERSION</small><strong>{desired===null?'—':`#${desired}`}</strong><span>Environment desired state</span></div>
          {positions.map(n=>{const state=getPublicationNodeState(n.gateway,n.runtime,desired,n.runtimeUnavailable);const Icon=state==='synchronized'?CheckCircle2:state==='converging'?Clock3:state==='failed'?XCircle:CircleHelp;return <button key={n.gateway.id} className={`topology-node tone-${meta[state].tone}`} style={{left:`${n.x}%`,top:`${n.y}%`}} onClick={()=>setSelectedId(n.gateway.id)} aria-pressed={selectedId===n.gateway.id}><Icon size={17}/><strong>{n.gateway.name}</strong><small>Current #{n.runtime?.currentVersion??'—'}</small><span>{meta[state].label}</span></button>})}
        </div></div>}
        <div className="publication-topology-foot">Click a Gateway Node to inspect its observed version, heartbeat and runtime details. Missing or stale reports remain Unknown, not Failed.</div>
      </div>
      <aside className="publication-node-detail publication-node-detail-panel" aria-label="Gateway details">
        {selected ? <>
          <div className="publication-node-detail-top"><div className="eyebrow"><RadioTower size={13}/> GATEWAY NODE DETAILS</div><button className="publication-node-close" onClick={()=>setSelectedId(null)} aria-label="Clear Gateway selection">×</button></div>
          <h3>{selected.gateway.name}</h3><code>{selected.gateway.id}</code>
          <div className="publication-node-detail-grid">
            <div><small>Desired version</small><strong>{desired===null?'No publication':`#${desired}`}</strong></div>
            <div><small>Reported current</small><strong>{selected.runtime?.currentVersion==null?'Unknown':`#${selected.runtime.currentVersion}`}</strong></div>
            <div><small>Reported target</small><strong>{selected.runtime?.targetVersion==null?'—':`#${selected.runtime.targetVersion}`}</strong></div>
            <div><small>Runtime status</small><strong>{selected.runtime?.status ?? selected.gateway.status}</strong></div>
          </div>
          <div className="publication-node-heartbeat"><small>HEARTBEAT</small><strong>{ago(selected.runtime?.lastHeartbeat ?? selected.gateway.lastHeartbeat)}</strong><span>{(selected.runtime?.lastHeartbeat ?? selected.gateway.lastHeartbeat)?new Date((selected.runtime?.lastHeartbeat ?? selected.gateway.lastHeartbeat) as string).toLocaleString():'No heartbeat available'}</span></div>
          <h4>Runtime information</h4>
          {Object.entries(selected.runtime?.runtimeInfo??{}).length?Object.entries(selected.runtime?.runtimeInfo ?? {}).map(([k,v])=><div className="publication-runtime-row" key={k}><span>{k}</span><strong>{v}</strong></div>):<p className="publication-detail-empty">No additional runtime details reported.</p>}
        </> : <div className="publication-detail-placeholder"><div><RadioTower size={22}/></div><strong>Select a Gateway Node</strong><p>Choose a node in the topology to inspect its desired and reported versions, heartbeat, runtime status and additional information.</p><span>{nodes.length} Gateway Node(s) available</span></div>}
      </aside>
    </div>
  </section>
}
