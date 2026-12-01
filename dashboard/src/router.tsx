import { createBrowserRouter, RouterProvider } from 'react-router-dom'

import { createAppProviders, AuthGuard } from '@/app-providers'
import { AppLayout } from '@/components/app-layout'
import { usePendingDraftsByType } from '@/features/overview/queries'
import { NotFoundPage, PlaceholderPage } from '@/pages/placeholders'
import { LoginPage } from '@/pages/login/login-page'
import { OverviewPage } from '@/features/overview/overview-page'
import { RouteDetailsPage } from '@/features/routes/route-details-page'
import { ServicesPage } from '@/features/services/services-page'
import { ServiceDetailPage } from '@/features/services/service-detail-page'
import { SettingsPage } from '@/features/settings/settings-page'
import { GatewaysPage } from '@/features/gateways/gateways-page'
import { GlobalConfigurationPage } from '@/features/global-configuration/global-configuration-page'
import { SnapshotsPage } from '@/features/snapshots/snapshots-page'
import { CreateSnapshotPage } from '@/features/snapshots/create-snapshot-page'
import { PublicationsPage } from '@/features/publications/PublicationsPage'
import { AuditLogPage } from '@/features/audit/audit-log-page'
import { MonitoringPage } from '@/features/monitoring/monitoring-page'
import { RuntimePage } from '@/features/runtime/RuntimePage'
import { RoutesPage } from '@/features/routes/routes-page'
import { RolesPage } from '@/features/roles/roles-page'
import { RolesCreatePage } from '@/features/roles/roles-create-page'
import { RolesEditPage } from '@/features/roles/roles-edit-page'
import { RolesDetailPage } from '@/features/roles/roles-detail-page'
import { UsersPage } from '@/features/users/users-page'
import { UsersCreatePage } from '@/features/users/users-create-page'
import { PluginPage } from '@/features/plugins/plugin-page'
import { UsersEditPage } from '@/features/users/users-edit-page'
import { UsersDetailPage } from '@/features/users/users-detail-page'
import {
  CreateRouteWizardPage,
  EditRouteWizardPage,
} from '@/features/routes-wizard/create-route-wizard'
import {
  DYNAMIC_PATHS,
  PLACEHOLDER_PATHS,
  assertNavigationIsRoutable,
  pathsClaimedTwice,
} from '@/route-table'
import type { Role } from '@/navigation'

// `/routes/new` is listed before `/routes/:id` so the wizard is not swallowed by
// the detail route.
// Widened so filtering out an implemented path does not narrow the tuple to never.
const dynamicPlaceholderPaths: readonly string[] = DYNAMIC_PATHS

const routes = [
  {
    path: '/',
    element: <AuthGuard><AppLayoutWithDraftCounts /></AuthGuard>,
    children: [
      // The real pages; the rest are still placeholders.
      { index: true, element: <OverviewPage /> },
      { path: 'routes', element: <RoutesPage /> },
      { path: 'services', element: <ServicesPage /> },
      { path: 'services/:id', element: <ServiceDetailPage /> },
      { path: 'settings', element: <SettingsPage /> },
      { path: 'users', element: <UsersPage /> },
      { path: 'users/new', element: <UsersCreatePage /> },
      { path: 'users/:id/edit', element: <UsersEditPage /> },
      { path: 'users/:id', element: <UsersDetailPage /> },
      { path: 'plugins', element: <PluginPage /> },
      { path: 'roles', element: <RolesPage /> },
      { path: 'roles/new', element: <RolesCreatePage /> },
      { path: 'roles/:id/edit', element: <RolesEditPage /> },
      { path: 'roles/:id', element: <RolesDetailPage /> },
      { path: 'gateways', element: <GatewaysPage /> },
      { path: 'global-configuration', element: <GlobalConfigurationPage /> },
      { path: 'snapshots', element: <SnapshotsPage /> },
      { path: 'snapshots/new', element: <CreateSnapshotPage /> },
      { path: 'publications', element: <PublicationsPage /> },
      { path: 'audit', element: <AuditLogPage /> },
      { path: 'monitoring', element: <MonitoringPage /> },
      { path: 'runtime', element: <RuntimePage /> },
      { path: 'routes/new', element: <CreateRouteWizardPage /> },
      // Before routes/:id, so the static segment is not read as an id.
      { path: 'routes/:id/edit', element: <EditRouteWizardPage /> },
      ...PLACEHOLDER_PATHS.map((path) => ({
        path: path.replace(/^\//, ''),
        element: <PlaceholderPage path={path} />,
      })),
      // `/routes/:id` is real now; the remaining dynamic paths are not.
      { path: 'routes/:id', element: <RouteDetailsPage /> },
      ...dynamicPlaceholderPaths.filter((path) => path !== '/routes/:id').map((path) => ({
        path: path.replace(/^\//, ''),
        element: <PlaceholderPage path={path} />,
      })),
      { path: '*', element: <NotFoundPage /> },
    ],
  },
  // Login lives outside the shell: no sidebar, no navbar, no setup guard.
  { path: '/login', element: <LoginPage /> },
]

// Fail fast at module load if the sidebar and the route table disagree, or if a
// path is claimed by both the real and the placeholder list.
assertNavigationIsRoutable()

function AppLayoutWithDraftCounts({ roles }: { roles?: Role[] }) {
  const draftCounts = usePendingDraftsByType()
  return <AppLayout roles={roles} draftCounts={draftCounts} />
}

const claimedTwice = pathsClaimedTwice()
if (claimedTwice.length > 0) {
  throw new Error(
    `Paths are listed as both implemented and placeholder: ${claimedTwice.join(', ')}. ` +
      'A path belongs to exactly one, or neither list can be trusted.',
  )
}

export function AppRouter({ roles }: { roles?: Role[] } = {}) {
  // `key` forces a remount when the resolved roles change, so the sidebar
  // re-filters. Replace with real role resolution once #433 lands auth.
  return createAppProviders({
    children: (
      <RouterProvider router={createBrowserRouter(routes)} key={roles?.join(',') ?? 'all'} />
    ),
  })
}
