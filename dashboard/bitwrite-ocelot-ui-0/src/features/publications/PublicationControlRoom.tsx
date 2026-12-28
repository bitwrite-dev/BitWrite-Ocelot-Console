import { useMemo, useState } from 'react'
import { useReducedMotion } from '@/hooks/use-reduced-motion'
import { Activity, CheckCircle2, CircleHelp, Clock3, Layers3, Minus, Plus, Server, XCircle } from 'lucide-react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle } from '@/components/ui/sheet'
import { useRuntimeGateways } from './queries'
import type { PublicationResponse, RuntimeStatusResponse } from '@/api'

type NodeState = 'synchronized' | 'converging' | 'failed' | 'unknown'
const stateMeta: Record<NodeState, { label: string; className: string }> = {
  synchronized: { label: 'Synchronized', className: 'border-emerald-500/40 bg-emerald-500/10 text-emerald-600' },
  converging: { label: 'Converging', className: 'border-amber-500/40 bg-amber-500/10 text-amber-600' },
  failed: { label: 'Failure reported', className: 'border-destructive/40 bg-destructive/10 text-destructive' },
  unknown: { label: 'Unknown / stale', className: 'border-muted-foreground/30 bg-muted/40 text-muted-foreground' },
}
function stateOf(g: RuntimeStatusResponse, desired: number | null): NodeState {
  const status = g.status.toLowerCase()
  if (status.includes('fail') || status.includes('error') || status.includes('degraded')) return 'failed'
  if (g.currentVersion === null || g.lastHeartbeat === null || status.includes('disconnect') || status.includes('stale')) return 'unknown'
  if (desired !== null && g.currentVersion !== desired) return 'converging'
  return 'synchronized'
}
function ago(value: string | null) {
  if (!value) return 'No heartbeat reported'
  const seconds = Math.max(0, Math.floor((Date.now() - new Date(value).getTime()) / 1000))
  if (!Number.isFinite(seconds)) return 'Timestamp unavailable'
  return seconds < 60 ? `Last heartbeat ${seconds}s ago` : seconds < 3600 ? `Last heartbeat ${Math.floor(seconds / 60)}m ago` : `Last heartbeat ${Math.floor(seconds / 3600)}h ago`
}
export function PublicationControlRoom({ current }: { current: PublicationResponse | null }) {
  const { data, isPending, isError, refetch, isFetching } = useRuntimeGateways()
  const prefersReducedMotion = useReducedMotion()
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [zoom, setZoom] = useState(1)
  const desired = current?.snapshotVersion ?? null
  const gateways = data?.gateways ?? []
  const selected = gateways.find(g => g.gatewayId === selectedId) ?? null
  const nodes = useMemo(() => gateways.map((gateway, i) => {
    const angle = 2 * Math.PI * i / Math.max(gateways.length, 1) - Math.PI / 2
    return { gateway, x: 50 + Math.cos(angle) * 34, y: 50 + Math.sin(angle) * 34 }
  }), [gateways])
  const counts = gateways.reduce((a, g) => { a[stateOf(g, desired)]++; return a }, { synchronized: 0, converging: 0, failed: 0, unknown: 0 })
  return <>
    <Card className="overflow-hidden border-border/70">
      <CardHeader className="gap-3 border-b bg-gradient-to-br from-card via-card to-primary/[0.04] pb-5">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="space-y-1"><div className="flex items-center gap-2 text-xs font-medium uppercase tracking-[0.18em] text-primary"><Activity className="size-3.5" /> Release control room</div><CardTitle className="text-xl">Environment release topology</CardTitle><CardDescription>Desired Environment version and the latest state reported by each Gateway Node.</CardDescription></div>
          <div className="flex items-center gap-2"><Button variant="outline" size="icon" aria-label="Zoom out" onClick={() => setZoom(v => Math.max(.75, v - .1))}><Minus className="size-4" /></Button><span className="w-12 text-center text-xs tabular-nums text-muted-foreground">{Math.round(zoom * 100)}%</span><Button variant="outline" size="icon" aria-label="Zoom in" onClick={() => setZoom(v => Math.min(1.35, v + .1))}><Plus className="size-4" /></Button><Button variant="outline" size="sm" onClick={() => void refetch()} disabled={isFetching}><Activity className={`mr-2 size-3.5 ${isFetching ? 'animate-pulse' : ''}`} /> Refresh</Button></div>
        </div>
        <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">{(['synchronized','converging','failed','unknown'] as const).map(key => <div key={key} className="rounded-lg border bg-background/70 px-3 py-2"><div className={`text-xl font-semibold tabular-nums ${key === 'synchronized' ? 'text-emerald-600' : key === 'converging' ? 'text-amber-600' : key === 'failed' ? 'text-destructive' : 'text-muted-foreground'}`}>{counts[key]}</div><div className="text-[10px] text-muted-foreground">{stateMeta[key].label}</div></div>)}</div>
      </CardHeader>
      <CardContent className="p-0">
        {isPending ? <div className="flex h-[360px] items-center justify-center text-sm text-muted-foreground"><Activity className="mr-2 size-4 animate-pulse" /> Loading runtime observations…</div> : isError ? <div className="flex h-64 flex-col items-center justify-center gap-3 text-sm text-muted-foreground"><CircleHelp className="size-8" /> Runtime observations are unavailable.<Button size="sm" variant="outline" onClick={() => void refetch()}>Retry</Button></div> : gateways.length === 0 ? <div className="flex h-64 flex-col items-center justify-center gap-2 text-sm text-muted-foreground"><Server className="size-8" /> No Gateway runtime observations have been reported.</div> : (
          <div className="relative min-h-[390px] overflow-hidden bg-[radial-gradient(circle_at_center,hsl(var(--primary)/.07),transparent_58%)] p-3 sm:p-6">
            <div className="absolute inset-0 opacity-30 [background-image:radial-gradient(hsl(var(--muted-foreground)/.35)_1px,transparent_1px)] [background-size:22px_22px]" />
            <div className="relative mx-auto aspect-[1.8/1] max-h-[510px] min-h-[320px] w-full" style={{ transform: `scale(${zoom})`, transition: 'transform 250ms ease' }}>
              <svg className="absolute inset-0 size-full" viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">{nodes.map(({ gateway, x, y }) => { const s = stateOf(gateway, desired); const color = s === 'synchronized' ? '#16a34a' : s === 'converging' ? '#d97706' : s === 'failed' ? '#dc2626' : '#888888'; return <g key={gateway.gatewayId}><path d={`M50 50 L${x} ${y}`} fill="none" stroke={color} strokeOpacity=".4" strokeWidth=".35" strokeDasharray={s === 'converging' ? '1.4 1.4' : undefined} />{s === 'synchronized' && !prefersReducedMotion && <circle r=".65" fill={color}><animateMotion dur="3s" repeatCount="indefinite" path={`M50 50 L${x} ${y}`} /></circle>}</g> })}</svg>
              <div className="absolute left-1/2 top-1/2 z-10 flex size-28 -translate-x-1/2 -translate-y-1/2 flex-col items-center justify-center rounded-full border border-primary/40 bg-card/95 text-center shadow-[0_0_0_10px_hsl(var(--primary)/.05),0_0_36px_hsl(var(--primary)/.14)] backdrop-blur"><div className="absolute inset-[-7px] rounded-full border border-primary/30 motion-safe:animate-[spin_18s_linear_infinite]" /><Layers3 className="mb-1 size-5 text-primary" /><span className="text-[10px] font-semibold uppercase tracking-widest text-muted-foreground">Current</span><strong className="text-lg leading-tight">{desired === null ? '—' : `#${desired}`}</strong><span className="text-[9px] text-muted-foreground">Desired Snapshot</span></div>
              {nodes.map(({ gateway, x, y }) => { const s = stateOf(gateway, desired); const meta = stateMeta[s]; const Icon = s === 'synchronized' ? CheckCircle2 : s === 'failed' ? XCircle : s === 'unknown' ? CircleHelp : Clock3; return <button key={gateway.gatewayId} type="button" onClick={() => setSelectedId(gateway.gatewayId)} className="group absolute z-20 flex w-[118px] -translate-x-1/2 -translate-y-1/2 flex-col items-center gap-1 rounded-xl border border-border/70 bg-card/95 px-2 py-2 text-center shadow-lg backdrop-blur transition hover:border-primary/60 hover:shadow-xl focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring sm:w-[145px]" style={{ left: `${x}%`, top: `${y}%` }}><span className={`grid size-8 place-items-center rounded-full border ${meta.className}`}><Icon className="size-4" /></span><span className="max-w-full truncate text-xs font-semibold">{gateway.name || gateway.gatewayId}</span><span className="text-[10px] text-muted-foreground">Running #{gateway.currentVersion ?? '—'}</span><span className={`rounded-full border px-1.5 py-0.5 text-[9px] font-medium ${meta.className}`}>{meta.label}</span></button> })}</div>
            <div className="relative mt-2 flex flex-wrap items-center justify-center gap-x-4 gap-y-1 text-[10px] text-muted-foreground"><span>Latest runtime report · {gateways.length} node(s)</span><span>Dashed link = version mismatch</span><span>Click a node for details</span></div>
          </div>
        )}
      </CardContent>
    </Card>
    <Sheet open={!!selected} onOpenChange={open => !open && setSelectedId(null)}><SheetContent className="w-full overflow-y-auto sm:max-w-lg">{selected && <><SheetHeader><div className="mb-2 flex items-center gap-2"><Server className="size-5 text-primary" /><Badge className={stateMeta[stateOf(selected, desired)].className}>{stateMeta[stateOf(selected, desired)].label}</Badge></div><SheetTitle>{selected.name || selected.gatewayId}</SheetTitle><SheetDescription className="break-all font-mono text-xs">{selected.gatewayId}</SheetDescription></SheetHeader><div className="space-y-4 px-4 pb-6"><div className="grid grid-cols-2 gap-3"><Detail label="Desired snapshot" value={desired === null ? 'No publication' : `#${desired}`} /><Detail label="Reported current" value={selected.currentVersion === null ? 'Unknown' : `#${selected.currentVersion}`} /><Detail label="Reported target" value={selected.targetVersion === null ? '—' : `#${selected.targetVersion}`} /><Detail label="Runtime status" value={selected.status} /></div><div className="rounded-lg border p-3"><div className="mb-1 text-xs font-medium">Last heartbeat</div><div className="text-sm">{ago(selected.lastHeartbeat)}</div><div className="mt-1 text-xs text-muted-foreground">{selected.lastHeartbeat ? new Date(selected.lastHeartbeat).toLocaleString() : 'No fresh report is available.'}</div></div><h3 className="text-sm font-semibold">Reported runtime details</h3>{Object.keys(selected.runtimeInfo ?? {}).length ? Object.entries(selected.runtimeInfo).map(([k,v]) => <Detail key={k} label={k} value={v} />) : <p className="text-xs text-muted-foreground">No additional runtime details reported.</p>}<p className="text-xs text-muted-foreground">Unknown or stale data is not treated as a confirmed deployment failure.</p></div></>}</SheetContent></Sheet>
  </>
}
function Detail({ label, value }: { label: string; value: string }) { return <div className="min-w-0 rounded-lg border bg-muted/20 p-3"><div className="text-[10px] uppercase tracking-wide text-muted-foreground">{label}</div><div className="mt-1 break-words text-sm font-medium">{value}</div></div> }
