import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { getRoutes } from './api/routes'
import { getServices } from './api/services'
import { getPluginSettings } from './api/plugins'
import { apiRequest } from './api/client'
import { Navigate } from 'react-router-dom'
import { LoginPage } from './features/auth/LoginPage'
import { useAuth } from './app/auth-context'
import { GatewaysPage } from './features/gateways/GatewaysPage'
import { GatewayDetailPage } from './features/gateways/GatewayDetailPage'
import { SettingsPage } from './features/settings/SettingsPage'
import { GlobalConfigurationPage } from './features/configuration/GlobalConfigurationPage'
import { ServicesPage } from './features/services/ServicesPage'
import { ServiceDetailPage } from './features/services/ServiceDetailPage'
import { SnapshotsPage } from './features/snapshots/SnapshotsPage'
import { CreateSnapshotPage } from './features/snapshots/CreateSnapshotPage'
import { PublicationsPage } from './features/publications/PublicationsPage'
import { PluginCatalogPage } from './features/plugins/PluginCatalogPage'
import { PluginRegistrationsPage } from './features/plugins/PluginRegistrationsPage'
import { PluginActivationPage } from './features/plugins/PluginActivationPage'
import { PluginActivationV2Page } from './features/plugins/PluginActivationV2Page'
import { RoutesPage, RouteCreatePage, RouteDetailPage, RouteEditPage } from './features/routes/RoutesPage'
import { useEnvironment } from './app/environment-context'
import { NavLink, Route, Routes, useLocation } from 'react-router-dom'
import {
  Activity, ArrowDownRight, ArrowUpRight, Boxes, ChevronDown,
  ChevronRight, CircleHelp, FileCode2, Gauge, GitBranch,
  Layers3, LayoutDashboard, LifeBuoy, Menu, Network, Package,
  PanelLeftClose, PanelLeftOpen, RadioTower, Search, Settings2, SlidersHorizontal, AlertTriangle, CheckCircle2,
  ShieldCheck, Workflow, X, LogOut,
} from 'lucide-react'

type NavItem = { label: string; path: string; icon: typeof LayoutDashboard }
type NavGroup = { label: string; items: NavItem[] }

const navigation: NavGroup[] = [
  { label: 'WORKSPACE', items: [{ label: 'Overview', path: '/', icon: LayoutDashboard }] },
  { label: 'GATEWAY MANAGEMENT', items: [
    { label: 'Gateways', path: '/gateways', icon: RadioTower },
    { label: 'Services', path: '/services', icon: Network },
    { label: 'Routes', path: '/routes', icon: GitBranch },
    { label: 'Global configuration', path: '/configuration', icon: FileCode2 },
  ] },
  { label: 'PLUGIN ECOSYSTEM', items: [
    { label: 'Plugin catalog', path: '/plugins/catalog', icon: Boxes },
    { label: 'Registrations', path: '/plugins/registrations', icon: Package },
    { label: 'Activation', path: '/plugins/activation', icon: SlidersHorizontal },
    { label: 'Execution Pipeline', path: '/plugins/activation-2', icon: Workflow },
    { label: 'Runtime observations', path: '/plugins/observations', icon: Activity },
  ] },
  { label: 'RELEASE MANAGEMENT', items: [
    { label: 'Snapshots', path: '/snapshots', icon: Layers3 },
    { label: 'Publications', path: '/publications', icon: Workflow },
  ] },
  { label: 'SYSTEM', items: [{ label: 'Settings', path: '/settings', icon: Settings2 }] },
]

const pageCopy: Record<string, { eyebrow: string; title: string; description: string }> = {
  '/settings': { eyebrow: 'SYSTEM', title: 'Settings', description: 'Manage Control Plane workspace preferences.' },
  '/': { eyebrow: 'WORKSPACE', title: 'Overview', description: 'A clear view of your Gateway control plane.' },
  '/gateways': { eyebrow: 'GATEWAY MANAGEMENT', title: 'Gateways', description: 'Provisioned Gateway Nodes and their reported state.' },
  '/services': { eyebrow: 'GATEWAY MANAGEMENT', title: 'Services', description: 'Organize downstream services and their routes.' },
  '/routes': { eyebrow: 'GATEWAY MANAGEMENT', title: 'Routes', description: 'Manage Ocelot routes and ServiceRoute Plugin bindings.' },
  '/configuration': { eyebrow: 'GATEWAY MANAGEMENT', title: 'Global configuration', description: 'Environment-wide Ocelot configuration.' },
  '/plugins/catalog': { eyebrow: 'PLUGIN ECOSYSTEM', title: 'Plugin catalog', description: 'Discover Plugin Manifest metadata available to the Control Plane.' },
  '/plugins/registrations': { eyebrow: 'PLUGIN ECOSYSTEM', title: 'Registrations', description: 'Manage stable Plugin identities registered with the Control Plane.' },
  '/plugins/activation': { eyebrow: 'PLUGIN ECOSYSTEM', title: 'Plugin Activation', description: 'Manage Environment-wide desired Plugin activation and deterministic execution order.' },
  '/plugins/activation-2': { eyebrow: 'PLUGIN ECOSYSTEM', title: 'Execution Pipeline', description: 'Compose and manage independent Gateway and ServiceRoute Plugin execution orders.' },
  '/plugins/observations': { eyebrow: 'PLUGIN ECOSYSTEM', title: 'Runtime observations', description: 'Gateway-reported package and Runtime evidence, with freshness.' },
  '/snapshots': { eyebrow: 'RELEASE MANAGEMENT', title: 'Snapshots', description: 'Immutable, validated representations of desired Gateway state.' },
  '/publications': { eyebrow: 'RELEASE MANAGEMENT', title: 'Publications', description: 'Environment-wide publication history and current desired version.' },
}

type DraftCounts = { routes: number | null; services: number | null; globalConfig: number | null; pluginSettings: number | null; total: number; hasErrors: boolean; loading: boolean }

function Sidebar({ collapsed, onToggle, mobileOpen, onMobileClose, user, onLogout, draftCounts }: {
  collapsed: boolean; onToggle: () => void; mobileOpen: boolean; onMobileClose: () => void
  user: { username: string; displayName: string | null }; onLogout: () => void; draftCounts: DraftCounts
}) {
  return <>
    {mobileOpen && <button className="mobile-scrim" aria-label="Close navigation" onClick={onMobileClose} />}
    <aside className={`sidebar ${collapsed ? 'sidebar--collapsed' : ''} ${mobileOpen ? 'sidebar--mobile-open' : ''}`}>
      <div className="brand">
        <div className="brand-mark"><span /><span /><span /></div>
        {!collapsed && <div className="brand-copy"><strong>bitwrite</strong><span>OCELOT CONSOLE</span></div>}
        <button className="icon-button sidebar-collapse" onClick={onToggle} aria-label={collapsed ? 'Expand sidebar' : 'Collapse sidebar'}>
          {collapsed ? <PanelLeftOpen size={17} /> : <PanelLeftClose size={17} />}
        </button>
        <button className="icon-button mobile-close" onClick={onMobileClose} aria-label="Close navigation"><X size={18} /></button>
      </div>
      <div className="workspace-switch">
        <div className="workspace-avatar">BW</div>
        {!collapsed && <div className="workspace-meta"><strong>Control plane</strong><span>Workspace</span></div>}
        {!collapsed && <ChevronDown size={15} className="muted-icon" />}
      </div>
      <nav className="nav-groups" aria-label="Main navigation">
        {navigation.map(group => <section className="nav-group" key={group.label}>
          {!collapsed && <div className="nav-label">{group.label}</div>}
          {group.items.map(item => {
            const Icon = item.icon
            const draftCount = item.path === '/routes' ? draftCounts.routes
              : item.path === '/services' ? draftCounts.services
              : item.path === '/configuration' ? draftCounts.globalConfig
              : item.path === '/plugins/activation' ? draftCounts.pluginSettings : null
            return <NavLink key={item.path} to={item.path} end={item.path === '/'} title={collapsed ? item.label : undefined}
              onClick={onMobileClose} className={({ isActive }) => `nav-link ${isActive ? 'nav-link--active' : ''}`}>
              <Icon size={17} strokeWidth={1.8} /><span>{item.label}</span>
              {draftCount !== null && draftCount > 0 && <b className="nav-draft-badge" aria-label={`${draftCount} draft changes`}>{draftCount}</b>}
            </NavLink>
          })}
        </section>)}
      </nav>
      <div className="sidebar-bottom">
        <a className="nav-link" href="https://github.com/bitwrite-dev/BitWrite-Ocelot-Console" target="_blank" rel="noreferrer"><CircleHelp size={17} /><span>Documentation</span></a>
        <div className="sidebar-user">
          <div className="user-avatar">{(user.displayName || user.username).slice(0, 1).toUpperCase()}</div>
          {!collapsed && <div className="user-meta"><strong>{user.displayName || user.username}</strong><span>{user.username}</span></div>}
          <button className="icon-button sidebar-logout" onClick={onLogout} aria-label="Sign out" title="Sign out"><LogOut size={15} /></button>
        </div>
      </div>
    </aside>
  </>
}

function Header({ onMenu }: { onMenu: () => void }) {
  return <header className="topbar">
    <div className="topbar-left">
      <button className="icon-button mobile-menu" onClick={onMenu} aria-label="Open navigation"><Menu size={19} /></button>
      <div className="breadcrumb"><span>BitWrite</span><ChevronRight size={14} /><strong>Control Plane</strong></div>
    </div>
    <div className="topbar-actions">
      <button className="icon-button search-trigger" aria-label="Search"><Search size={18} /><kbd>⌘ K</kbd></button>
      <button className="icon-button help-trigger" aria-label="Help"><LifeBuoy size={18} /></button>
    </div>
  </header>
}

function OverviewPage({ environment }: { environment: string | null }) {
  return <div className="page-content">
    <div className="page-heading">
      <div><div className="eyebrow">WORKSPACE / CONTROL PLANE</div><h1>Good to see you.</h1><p>Your Gateway environment, at a glance.</p></div>
      <div className="heading-actions"><span className="updated-label"><span className="live-dot" /> Control Plane workspace</span></div>
    </div>
    <section className="welcome-panel">
      <div className="welcome-copy">
        <div className="welcome-kicker"><ShieldCheck size={14} /> CONTROL PLANE</div>
        <h2>One place to shape<br />your Gateway state.</h2>
        <p>Configure Services, Routes and Plugins. Validate an immutable Snapshot, publish it to the Environment, then observe how each Gateway Node converges.</p>
        <div className="welcome-actions"><NavLink to="/routes" className="primary-button">Manage routes <ArrowUpRight size={16} /></NavLink><NavLink to="/publications" className="secondary-button">View publications <ArrowDownRight size={15} /></NavLink></div>
      </div>
      <div className="welcome-art" aria-hidden="true">
        <div className="orbit orbit-one" /><div className="orbit orbit-two" /><div className="orbit orbit-three" />
        <div className="orbit-core"><div className="core-mark"><span /><span /><span /></div><small>CONTROL<br />PLANE</small></div>
        <div className="orbit-node node-a"><RadioTower size={16} /></div><div className="orbit-node node-b"><Package size={16} /></div><div className="orbit-node node-c"><Layers3 size={16} /></div>
        <div className="orbit-caption">DESIRED <i /> OBSERVED <i /> PUBLISHED</div>
      </div>
    </section>
    <div className="section-heading"><div><span className="eyebrow">YOUR WORKSPACE</span><h2>Operational areas</h2></div><span className="section-note">Select an area to get started</span></div>
    <div className="area-grid">
      <NavLink to="/gateways" className="area-card"><div className="area-icon blue"><RadioTower size={19} /></div><div className="area-title">Gateway fleet <ArrowUpRight size={15} /></div><p>Gateway Nodes, heartbeats and activation state.</p><span className="area-foot">NODE INVENTORY <ChevronRight size={14} /></span></NavLink>
      <NavLink to="/routes" className="area-card"><div className="area-icon violet"><GitBranch size={19} /></div><div className="area-title">Traffic configuration <ArrowUpRight size={15} /></div><p>Services, Routes and Ocelot configuration.</p><span className="area-foot">SERVICES & ROUTES <ChevronRight size={14} /></span></NavLink>
      <NavLink to="/plugins/catalog" className="area-card"><div className="area-icon teal"><Boxes size={19} /></div><div className="area-title">Plugin ecosystem <ArrowUpRight size={15} /></div><p>Catalog, registrations and desired Plugin settings.</p><span className="area-foot">PLUGIN MANAGEMENT <ChevronRight size={14} /></span></NavLink>
      <NavLink to="/snapshots" className="area-card"><div className="area-icon amber"><Layers3 size={19} /></div><div className="area-title">Release lifecycle <ArrowUpRight size={15} /></div><p>Snapshots, Publications and rollback history.</p><span className="area-foot">SNAPSHOT & PUBLICATION <ChevronRight size={14} /></span></NavLink>
    </div>
    <div className="integrity-note"><div className="integrity-icon"><ShieldCheck size={17} /></div><div><strong>Designed around authoritative state</strong><p>Desired configuration, Environment Publication and Gateway-reported observations are shown as separate facts. Missing or stale reports will never be presented as healthy.</p></div>{environment && <span className="font-mono">ENV / {environment.toUpperCase()}</span>}</div>
  </div>
}

function PlaceholderPage({ path }: { path: string }) {
  const page = pageCopy[path] ?? pageCopy['/']
  return <div className="page-content">
    <div className="page-heading"><div><div className="eyebrow">{page.eyebrow}</div><h1>{page.title}</h1><p>{page.description}</p></div></div>
    <section className="placeholder-panel">
      <div className="placeholder-symbol"><Gauge size={23} /></div>
      <span className="eyebrow">FOUNDATION PHASE</span>
      <h2>{page.title} workspace</h2>
      <p>The application shell is in place. This area will be connected to its verified Control Plane API contract in the next implementation slice.</p>
      <div className="placeholder-rule"><span /><span /><span /></div>
      <small>NO SAMPLE DATA · NO ASSUMED RUNTIME STATE</small>
    </section>
  </div>
}

async function fetchDraftStatus(signal?: AbortSignal): Promise<Omit<DraftCounts, 'loading'>> {
  async function countPages<T extends { totalCount: number }>(
    fetchPage: (page: number) => Promise<T>,
    getItems: (response: T) => { isDraft: boolean }[],
  ): Promise<number> {
    const first = await fetchPage(1)
    let count = getItems(first).filter(item => item.isDraft).length
    const pageSize = 100
    const pageCount = Math.ceil(first.totalCount / pageSize)
    for (let page = 2; page <= pageCount; page++) {
      const result = await fetchPage(page)
      count += getItems(result).filter(item => item.isDraft).length
    }
    return count
  }

  const [routesResult, servicesResult, configResult, pluginSettingsResult] = await Promise.allSettled([
    countPages(
      page => getRoutes({ page, pageSize: 100 }, signal),
      result => result.routes,
    ),
    countPages(
      page => getServices({ page, pageSize: 100 }, signal),
      result => result.services,
    ),
    apiRequest<{ isDraft: boolean }>('/api/v1/global-configuration', { signal, environmentScoped: true }).then(result => result.isDraft ? 1 : 0),
    getPluginSettings(signal).then(result => result.isDraft ? 1 : 0),
  ])
  const routes = routesResult.status === 'fulfilled' ? routesResult.value : null
  const services = servicesResult.status === 'fulfilled' ? servicesResult.value : null
  const globalConfig = configResult.status === 'fulfilled' ? configResult.value : null
  const pluginSettings = pluginSettingsResult.status === 'fulfilled' ? pluginSettingsResult.value : null
  const hasErrors = routes === null || services === null || globalConfig === null || pluginSettings === null
  return {
    routes, services, globalConfig, pluginSettings,
    total: (routes ?? 0) + (services ?? 0) + (globalConfig ?? 0) + (pluginSettings ?? 0),
    hasErrors,
  }
}

function DraftStatusBanner({ counts }: { counts: DraftCounts }) {
  if (counts.loading) return null
  if (counts.hasErrors) return <div className="draft-status-banner draft-status-banner--warning" role="status">
    <div className="draft-status-banner-icon"><AlertTriangle size={17} /></div>
    <div><strong>Draft status is partially unavailable</strong>
      <p>Some configuration state could not be checked. Do not assume there are no pending changes.</p>
    </div>
  </div>
  if (counts.total > 0) return <div className="draft-status-banner" role="status">
    <div className="draft-status-banner-icon"><AlertTriangle size={17} /></div>
    <div><strong>{counts.total} unsnapshotted configuration change{counts.total === 1 ? '' : 's'}</strong>
      <p>These changes are saved in the selected Environment but are not included in a Snapshot yet. Gateway Nodes continue using the currently published configuration.</p>
    </div>
    <span className="draft-status-banner-meta">DRAFT · NOT SNAPSHOTTED</span>
  </div>
  return <div className="draft-status-clear" role="status"><CheckCircle2 size={15} /> All tracked configuration changes are captured in a Snapshot.</div>
}

function DashboardApp({ user, onLogout }: { user: { username: string; displayName: string | null }; onLogout: () => void }) {
  const [collapsed, setCollapsed] = useState(false)
  const [mobileOpen, setMobileOpen] = useState(false)
  const location = useLocation()
  const { environment } = useEnvironment()
  const draftQuery = useQuery({
    queryKey: ['environment', environment, 'draft-status'],
    queryFn: ({ signal }) => fetchDraftStatus(signal),
    enabled: Boolean(environment),
    refetchInterval: 15000,
    staleTime: 5000,
  })
  const draftCounts: DraftCounts = draftQuery.data
    ? { ...draftQuery.data, loading: false }
    : { routes: null, services: null, globalConfig: null, pluginSettings: null, total: 0, hasErrors: draftQuery.isError, loading: draftQuery.isPending }

  return <div className={`app-shell ${collapsed ? 'app-shell--collapsed' : ''}`}>
    <Sidebar collapsed={collapsed} onToggle={() => setCollapsed(v => !v)} mobileOpen={mobileOpen} onMobileClose={() => setMobileOpen(false)} user={user} onLogout={onLogout} draftCounts={draftCounts} />
    <main className="main-shell">
      <Header onMenu={() => setMobileOpen(true)} />
      <section className="content-shell" aria-label="Page content">
        {environment && <DraftStatusBanner counts={draftCounts} />}
        <div className="content-view">
          <Routes>
            <Route path="/" element={<OverviewPage environment={environment} />} />
            <Route path="/gateways" element={<GatewaysPage />} />
            <Route path="/gateways/:gatewayId" element={<GatewayDetailPage />} />
            <Route path="/services" element={<ServicesPage />} />
            <Route path="/services/:serviceId" element={<ServiceDetailPage />} />
            <Route path="/routes" element={<RoutesPage />} />
            <Route path="/routes/new" element={<RouteCreatePage />} />
            <Route path="/routes/:routeId/edit" element={<RouteEditPage />} />
            <Route path="/routes/:routeId" element={<RouteDetailPage />} />
            <Route path="/settings" element={<SettingsPage />} />
            <Route path="/configuration" element={<GlobalConfigurationPage />} />
            <Route path="/snapshots" element={<SnapshotsPage />} />
            <Route path="/snapshots/new" element={<CreateSnapshotPage />} />
            <Route path="/publications" element={<PublicationsPage />} />
            <Route path="/plugins/catalog" element={<PluginCatalogPage />} />
            <Route path="/plugins/registrations" element={<PluginRegistrationsPage />} />
            <Route path="/plugins/activation" element={<PluginActivationPage />} />
            <Route path="/plugins/activation-2" element={<PluginActivationV2Page />} />
            {Object.keys(pageCopy).filter(path => path !== '/' && path !== '/settings' && path !== '/services' && path !== '/routes' && path !== '/configuration' && path !== '/snapshots' && path !== '/snapshots/new' && path !== '/publications' && path !== '/plugins/catalog' && path !== '/plugins/registrations' && path !== '/plugins/activation').map(path => <Route key={path} path={path} element={<PlaceholderPage path={path} />} />)}
            <Route path="*" element={<PlaceholderPage path={location.pathname} />} />
          </Routes>
        </div>
        <footer className="app-footer"><span>BITWRITE OCELOT CONSOLE</span><span>CONTROL PLANE <i /> NEW DASHBOARD</span></footer>
      </section>
    </main>
  </div>
}


export function App() {
  const { status, user, logout } = useAuth()
  const location = useLocation()
  const returnUrl = new URLSearchParams(location.search).get('returnUrl')
  if (status === 'loading') {
    return <div className="auth-loading-screen"><span className="gateway-loader" /> Restoring your secure session…</div>
  }
  if (status !== 'authenticated' || !user) {
    if (location.pathname === '/login') return <LoginPage />
    const requested = `${location.pathname}${location.search}${location.hash}`
    return <Navigate to={`/login?returnUrl=${encodeURIComponent(requested)}`} replace />
  }
  if (location.pathname === '/login') {
    const safeReturn = returnUrl &&
    returnUrl.startsWith('/') &&
    !returnUrl.startsWith('/login') &&
    !returnUrl.startsWith('//') &&
    !returnUrl.includes('\\')
    ? returnUrl
    : '/'
    return <Navigate to={safeReturn} replace />
  }
  return <DashboardApp user={user} onLogout={() => { void logout() }} />
}
