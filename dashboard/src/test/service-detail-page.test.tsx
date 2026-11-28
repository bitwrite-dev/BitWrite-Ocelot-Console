import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import type { ReactNode } from 'react'
import { describe, expect, it, vi } from 'vitest'

import { createApiClient } from '@/api'
import { ApiClientContext } from '@/app-providers'
import { ServiceDetailPage } from '@/features/services/service-detail-page'

const SERVICE = {
  id: 'svc-users',
  name: 'users-api',
  description: 'The users backend',
  downstreamTargets: [
    { host: 'localhost', port: 5001, weight: 3, isActive: true },
    { host: 'users.internal', port: 5002, weight: 1, isActive: false },
  ],
  createdAt: '2026-01-02T03:04:05+00:00',
  updatedAt: '2026-01-03T04:05:06+00:00',
  isDraft: true,
}

const ROUTES = {
  routes: [
    {
      id: 'route-1',
      key: 'users-list',
      method: 'GET',
      upstreamPath: '/api/users',
      isEnabled: false,
      isDraft: true,
    },
    {
      id: 'route-2',
      key: 'users-create',
      method: 'POST',
      upstreamPath: '/api/users',
      isEnabled: true,
      isDraft: false,
    },
  ],
}

interface StubOptions {
  serviceStatus?: number
  routes?: unknown
  putStatus?: number
  deleteStatus?: number
}

function stubFetch(options: StubOptions = {}) {
  const puts: Record<string, unknown>[] = []
  const deletes: string[] = []
  let current = { ...SERVICE }

  const impl = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), 'http://api.test')
    const method = init?.method ?? 'GET'
    const path = url.pathname

    if (path === '/api/v1/services/svc-users' && method === 'GET') {
      if (options.serviceStatus) {
        return new Response(JSON.stringify({ error: 'Service not found' }), {
          status: options.serviceStatus,
        })
      }
      return new Response(JSON.stringify(current), { status: 200 })
    }

    if (path === '/api/v1/services/svc-users/routes' && method === 'GET') {
      return new Response(JSON.stringify(options.routes ?? ROUTES), { status: 200 })
    }

    if (path === '/api/v1/services/svc-users' && method === 'PUT') {
      const body = JSON.parse(String(init?.body))
      puts.push(body)
      if (options.putStatus) {
        return new Response(JSON.stringify({ title: 'Rejected' }), {
          status: options.putStatus,
        })
      }
      current = { ...current, name: body.name, description: body.description }
      return new Response(JSON.stringify(current), { status: 200 })
    }

    if (path === '/api/v1/services/svc-users' && method === 'DELETE') {
      deletes.push(path)
      if (options.deleteStatus) {
        return new Response(JSON.stringify({ error: 'nope' }), {
          status: options.deleteStatus,
        })
      }
      return new Response(null, { status: 204 })
    }

    return new Response('{}', { status: 200 })
  })

  return { impl, puts, deletes }
}

function renderDetail(fetchImpl: ReturnType<typeof vi.fn>, path = '/services/svc-users') {
  const client = createApiClient({
    baseUrl: 'http://api.test',
    fetchImpl: fetchImpl as unknown as typeof fetch,
  })

  const router = createMemoryRouter(
    [
      {
        path: '/',
        children: [
          { path: 'services', element: <p>services list</p> },
          { path: 'services/:id', element: <ServiceDetailPage /> },
          { path: 'routes/:id', element: <p>route detail</p> },
        ],
      },
    ],
    { initialEntries: [path] },
  )

  const wrapper = ({ children }: { children: ReactNode }) => (
    <QueryClientProvider
      client={new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })}
    >
      <ApiClientContext.Provider value={client}>{children}</ApiClientContext.Provider>
    </QueryClientProvider>
  )

  render(<RouterProvider router={router} />, { wrapper })
}

describe('ServiceDetailPage', () => {
  it('renders the service, its endpoints and its routes', async () => {
    const { impl } = stubFetch()
    renderDetail(impl)

    expect(await screen.findByRole('heading', { name: 'users-api' })).toBeInTheDocument()
    expect(screen.getByText('The users backend')).toBeInTheDocument()
    expect(screen.getByText('Draft')).toBeInTheDocument()

    const endpointRow = screen.getByText('localhost').closest('tr') as HTMLElement
    expect(within(endpointRow).getByText('5001')).toBeInTheDocument()
    expect(within(endpointRow).getByText('3')).toBeInTheDocument()
    expect(within(endpointRow).getByText('Enabled')).toBeInTheDocument()

    const disabledEndpoint = screen.getByText('users.internal').closest('tr') as HTMLElement
    expect(within(disabledEndpoint).getByText('Disabled')).toBeInTheDocument()

    const routeRow = screen.getByText('users-list').closest('tr') as HTMLElement
    expect(within(routeRow).getByText('GET')).toBeInTheDocument()
    expect(within(routeRow).getByText('/api/users')).toBeInTheDocument()
    expect(within(routeRow).getByText('Disabled')).toBeInTheDocument()

    const enabledRoute = screen.getByText('users-create').closest('tr') as HTMLElement
    expect(within(enabledRoute).getByText('Enabled')).toBeInTheDocument()
  })

  it('shows a not-found state rather than an error for a missing service', async () => {
    const { impl } = stubFetch({ serviceStatus: 404 })
    renderDetail(impl)

    expect(await screen.findByRole('heading', { name: 'Service not found' })).toBeInTheDocument()
    expect(screen.getByText('No such service')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Back to services' })).toBeInTheDocument()
  })

  it('says so when the service has no routes', async () => {
    const { impl } = stubFetch({ routes: { routes: [] } })
    renderDetail(impl)

    await screen.findByRole('heading', { name: 'users-api' })
    expect(await screen.findByText('No routes yet')).toBeInTheDocument()
  })

  it('edits the service and reflects the saved values', async () => {
    const { impl, puts } = stubFetch()
    renderDetail(impl)
    const user = userEvent.setup()

    await screen.findByRole('heading', { name: 'users-api' })
    await user.click(screen.getByRole('button', { name: 'Edit' }))

    const name = screen.getByLabelText('Name')
    await user.clear(name)
    await user.type(name, 'users-api-v2')
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    await waitFor(() => expect(puts).toHaveLength(1))
    expect(puts[0].name).toBe('users-api-v2')
    expect(await screen.findByRole('heading', { name: 'users-api-v2' })).toBeInTheDocument()
  })

  it('warns about dependent routes and returns to the list after deleting', async () => {
    const { impl, deletes } = stubFetch()
    renderDetail(impl)
    const user = userEvent.setup()

    await screen.findByRole('heading', { name: 'users-api' })
    await user.click(screen.getByRole('button', { name: /delete/i }))

    const dialog = await screen.findByRole('alertdialog')
    expect(await within(dialog).findByText(/2 routes reference this service/)).toBeInTheDocument()
    expect(dialog.textContent).toContain('users-list')

    await user.click(within(dialog).getByRole('button', { name: 'Delete service' }))

    await waitFor(() => expect(deletes).toHaveLength(1))
    expect(await screen.findByText('services list')).toBeInTheDocument()
  })

  it('navigates to a route when its row is clicked', async () => {
    const { impl } = stubFetch()
    renderDetail(impl)
    const user = userEvent.setup()

    await screen.findByRole('heading', { name: 'users-api' })
    await user.click(screen.getByText('users-list'))

    expect(await screen.findByText('route detail')).toBeInTheDocument()
  })
})
