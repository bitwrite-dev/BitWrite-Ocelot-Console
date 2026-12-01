import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import type { ReactNode } from 'react'
import { describe, expect, it, vi } from 'vitest'

import { createApiClient } from '@/api'
import { ApiClientContext } from '@/app-providers'
import { CreateRouteWizardPage } from '@/features/routes-wizard/create-route-wizard'

const SERVICES = {
  services: [
    {
      id: 'svc-users',
      name: 'users-api',
      description: null,
      downstreamTargets: [],
      createdAt: '',
      updatedAt: '',
    },
  ],
  totalCount: 1,
  page: 1,
  pageSize: 100,
}

const CREATED = {
  id: 'route-new',
  key: 'users-list',
  method: 'GET',
  upstreamPath: '/api/users',
  host: null,
  serviceId: 'svc-users',
  isEnabled: true,
  downstreamTargets: [{ host: 'localhost', port: 5001, scheme: 'http', path: '/' }],
  authenticationOptions: null,
  rateLimitOptions: null,
  qoSOptions: null,
  cacheOptions: null,
  loadBalancerOptions: null,
  createdAt: '',
  updatedAt: '',
}

interface StubOptions {
  createStatus?: number
  createBody?: unknown
  /** Draft validation verdict returned by POST /api/v1/routes/validate. */
  validation?: { isValid: boolean; errors: { field: string | null; code: string; message: string }[] }
  /** Fails the services lookup, which blocks the wizard entirely. */
  servicesError?: boolean
}

function stubFetch(options: StubOptions = {}) {
  const posts: unknown[] = []
  const calls: string[] = []

  const impl = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), 'http://api.test')
    calls.push(`${init?.method ?? 'GET'} ${url.pathname}`)

    if (url.pathname === '/api/v1/services') {
      if (options.servicesError) {
        return new Response(JSON.stringify({ error: 'Service store unavailable' }), {
          status: 503,
        })
      }
      return new Response(JSON.stringify(SERVICES), { status: 200 })
    }

    if (url.pathname === '/api/v1/routes/validate' && init?.method === 'POST') {
      return new Response(
        JSON.stringify(options.validation ?? { isValid: true, errors: [] }),
        { status: 200 },
      )
    }

    if (url.pathname === '/api/v1/routes' && init?.method === 'POST') {
      posts.push(JSON.parse(String(init.body)))
      if (options.createStatus) {
        return new Response(JSON.stringify(options.createBody), {
          status: options.createStatus,
        })
      }
      return new Response(JSON.stringify(CREATED), { status: 201 })
    }

    return new Response('{}', { status: 200 })
  })

  return { impl, posts, calls }
}

function renderWizard(fetchImpl: ReturnType<typeof vi.fn>) {
  const client = createApiClient({
    baseUrl: 'http://api.test',
    fetchImpl: fetchImpl as unknown as typeof fetch,
  })

  const router = createMemoryRouter(
    [
      {
        path: '/',
        children: [
          { path: 'routes/new', element: <CreateRouteWizardPage /> },
          { path: 'routes/:id', element: <p>route detail</p> },
        ],
      },
    ],
    { initialEntries: ['/routes/new'] },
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

const next = async (user: ReturnType<typeof userEvent.setup>) => {
  await user.click(screen.getByRole('button', { name: 'Next' }))
}

/** Fills the three required steps and returns at the review step. */
async function fillRequiredSteps(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByLabelText('Key'), 'users-list')
  await next(user)

  await user.type(screen.getByLabelText('Upstream path'), '/api/users')
  await next(user)

  await user.selectOptions(screen.getByLabelText('Service'), 'svc-users')
  await user.type(screen.getByLabelText('Host 1'), 'localhost')
  await user.type(screen.getByLabelText('Port'), '5001')
  await next(user)
}

describe('CreateRouteWizardPage', () => {
  it('will not advance while the current step is invalid', async () => {
    const { impl } = stubFetch()
    renderWizard(impl)
    const user = userEvent.setup()

    await screen.findByLabelText('Key')
    expect(screen.getByRole('button', { name: 'Next' })).toBeDisabled()

    await user.type(screen.getByLabelText('Key'), 'users-list')
    expect(screen.getByRole('button', { name: 'Next' })).toBeEnabled()
  })

  it('shows the step-specific error from validation', async () => {
    const { impl } = stubFetch()
    renderWizard(impl)
    const user = userEvent.setup()

    await user.type(await screen.findByLabelText('Key'), 'a')
    await next(user)
    await user.type(screen.getByLabelText('Upstream path'), 'no-leading-slash')

    expect(screen.getByText('Upstream path must start with /')).toBeInTheDocument()
  })

  it('keeps entered state when moving back and forward', async () => {
    const { impl } = stubFetch()
    renderWizard(impl)
    const user = userEvent.setup()

    await fillRequiredSteps(user)
    // Now on step 4 (Authentication).
    expect(await screen.findByLabelText('Allowed scopes')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Back' }))
    expect(screen.getByLabelText('Host 1')).toHaveValue('localhost')
    expect(screen.getByLabelText('Service')).toHaveValue('svc-users')
  })

  it('shows the downstream request fields only on the advanced step', async () => {
    // A block rendered outside the step guard shows up on every tab, which is
    // how a transport section ends up sitting on the basic step.
    const { impl } = stubFetch()
    renderWizard(impl)
    const user = userEvent.setup()

    // Leaves the wizard on Authentication, three steps short of Advanced.
    await fillRequiredSteps(user)

    // Authentication, Rate Limiting and QoS are not the advanced step.
    for (const _step of ['Authentication', 'Rate Limiting', 'QoS']) {
      expect(screen.queryByLabelText('Downstream method')).not.toBeInTheDocument()
      await next(user)
    }

    // Advanced is.
    expect(await screen.findByLabelText('Downstream method')).toBeInTheDocument()
    expect(await screen.findByLabelText('Downstream method')).toBeInTheDocument()
    expect(screen.getByLabelText('HTTP version')).toBeInTheDocument()
    expect(screen.getByLabelText('Timeout (seconds)')).toBeInTheDocument()
    expect(screen.getByLabelText('Delegating handlers')).toBeInTheDocument()

    // And it is gone again on the way out, rather than following the wizard.
    await next(user)
    expect(screen.queryByLabelText('Downstream method')).not.toBeInTheDocument()
  }, 20_000)


  // Walks every step of the wizard, and userEvent re-reads the DOM on each
  // interaction, so this costs about twice what it did before the advanced step
  // grew. The default timeout is not enough when the suite runs in parallel.
  it('checks the draft with the API before creating it', async () => {
    const { impl, calls } = stubFetch()
    renderWizard(impl)
    const user = userEvent.setup()

    await fillRequiredSteps(user)
    for (let step = 0; step < 5; step += 1) await next(user)

    await user.click(await screen.findByRole('button', { name: 'Create route' }))

    // The draft is checked first, then the route is created.
    await waitFor(() => expect(calls).toContain('POST /api/v1/routes/validate'))
    expect(calls.indexOf('POST /api/v1/routes/validate')).toBeLessThan(
      calls.indexOf('POST /api/v1/routes'),
    )
    expect(await screen.findByText('route detail')).toBeInTheDocument()
  }, 20_000)

  // Walks every step of the wizard, and userEvent re-reads the DOM on each
  // interaction, so this costs about twice what it did before the advanced step
  // grew. The default timeout is not enough when the suite runs in parallel.
  it('does not create a route the API rejects as a draft', async () => {
    const { impl, posts } = stubFetch({
      validation: {
        isValid: false,
        errors: [
          {
            field: 'downstreamTargets[0]',
            code: 'INVALID_TARGET',
            message: 'Downstream target host must not be empty',
          },
        ],
      },
    })
    renderWizard(impl)
    const user = userEvent.setup()

    await fillRequiredSteps(user)
    for (let step = 0; step < 5; step += 1) await next(user)

    await user.click(await screen.findByRole('button', { name: 'Create route' }))

    expect(await screen.findByText('One problem to fix before saving:')).toBeInTheDocument()
    // The only POST that happened was the validation call, not a create.
    expect(posts).toHaveLength(0)
  }, 20_000)

  it('sends a server error back to the step that owns the field', async () => {
    const { impl } = stubFetch({
      validation: {
        isValid: false,
        errors: [
          { field: 'upstreamPath', code: 'INVALID_UPSTREAM_PATH', message: 'Upstream path is taken' },
        ],
      },
    })
    renderWizard(impl)
    const user = userEvent.setup()

    await fillRequiredSteps(user)
    for (let step = 0; step < 5; step += 1) await next(user)
    await user.click(await screen.findByRole('button', { name: 'Create route' }))

    // The error names the step it belongs to.
    expect(
      await screen.findByRole('button', { name: /Upstream path is taken/ }),
    ).toBeInTheDocument()

    // Following it lands on that step, where the failure is shown.
    await user.click(screen.getByRole('button', { name: /Upstream path is taken/ }))
    expect(await screen.findByText('The API rejected this step:')).toBeInTheDocument()
    expect(screen.getByLabelText('Upstream path')).toHaveValue('/api/users')
  })

  it('posts the assembled configuration and moves to the route on success', async () => {
    const { impl, posts } = stubFetch()
    renderWizard(impl)
    const user = userEvent.setup()

    await fillRequiredSteps(user)

    for (let step = 0; step < 5; step += 1) await next(user)

    expect(
      await screen.findByRole('heading', { name: 'Review & Save' }),
    ).toBeInTheDocument()
    expect(screen.getByText('/api/users')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Create route' }))

    await waitFor(() => expect(posts).toHaveLength(1))
    expect(posts[0]).toEqual({
      key: 'users-list',
      method: 'GET',
      upstreamPath: '/api/users',
      host: null,
      serviceId: 'svc-users',
      downstreamTargets: [{ host: 'localhost', port: 5001, scheme: 'http', path: '/' }],
      priority: 0,
      routeIsCaseSensitive: false,
      downstreamMethod: null,
      downstreamHttpVersion: null,
      downstreamHttpVersionPolicy: null,
      acceptAnyServerCertificate: false,
      downstreamPathTemplate: null,
      timeoutSeconds: null,
      pluginBindings: [],
      pluginConfigurations: {},
      routeId: null,
    })
    expect(await screen.findByText('route detail')).toBeInTheDocument()
  })

  it('surfaces a server rejection without losing the draft', async () => {
    const { impl } = stubFetch({
      createStatus: 400,
      createBody: {
        title: 'One or more validation errors occurred.',
        status: 400,
        correlationId: 'abc-123',
        errors: { key: ['Key already exists'] },
      },
    })
    renderWizard(impl)
    const user = userEvent.setup()

    await fillRequiredSteps(user)
    for (let step = 0; step < 5; step += 1) await next(user)

    await user.click(await screen.findByRole('button', { name: 'Create route' }))

    expect(await screen.findByText('The route was rejected')).toBeInTheDocument()
    expect(screen.getByText('key: Key already exists')).toBeInTheDocument()
    // Still on the review step, with the entered values intact.
    expect(screen.getByRole('button', { name: 'Create route' })).toBeInTheDocument()
  })

  it('blocks with a retry when the service list cannot be loaded', async () => {
    const { impl } = stubFetch({ servicesError: true })
    renderWizard(impl)

    expect(await screen.findByText('Service store unavailable')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Retry' })).toBeInTheDocument()
    // The step body is withheld rather than shown as a form that cannot proceed.
    expect(screen.queryByLabelText('Key')).not.toBeInTheDocument()
  })

  it('no longer lists a step as unsupported, and offers the fields instead', async () => {
    // Authorization and transformations were listed rather than offered while
    // the API could not store them. They can now, so the notice is gone and the
    // fields are on the advanced step.
    const { impl } = stubFetch()
    renderWizard(impl)
    const user = userEvent.setup()

    expect(screen.queryByText('Not yet supported')).not.toBeInTheDocument()
    expect(screen.queryByText(/#466/)).not.toBeInTheDocument()

    await fillRequiredSteps(user)
    for (const _step of ['Authentication', 'Rate Limiting', 'QoS']) await next(user)

    expect(await screen.findByLabelText('Required policies')).toBeInTheDocument()
    expect(screen.getByLabelText('Required claims')).toBeInTheDocument()
    expect(screen.getByLabelText('Add to the outgoing request')).toBeInTheDocument()
  }, 20_000)
})
