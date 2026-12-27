import { beforeEach, describe, expect, it, vi } from 'vitest'

import { apiRequest } from './client'
import { getAllPluginRegistrations, getPluginCatalog, getPluginObservations, getPluginPackages, getPluginReferences, getPluginSettings, importPluginPackage, removePluginActivation, savePluginOrder, setPluginActivation } from './plugins'

vi.mock('./client', () => ({ apiRequest: vi.fn() }))
const mockedRequest = vi.mocked(apiRequest)

describe('Plugin API resources', () => {
  beforeEach(() => mockedRequest.mockClear())

  it('requests catalog pages with discovery and registration filters', async () => {
    mockedRequest.mockResolvedValueOnce({ plugins: [], totalCount: 0, page: 2, pageSize: 12 })
    await getPluginCatalog({ page: 2, pageSize: 12, state: 'Available', registered: false })
    expect(mockedRequest).toHaveBeenCalledWith(
      '/api/v1/plugin-catalog?page=2&pageSize=12&state=Available&registered=false',
      { signal: undefined },
    )
  })

  it('loads package inventory without an Environment header', async () => {
    mockedRequest.mockResolvedValueOnce([])
    await getPluginPackages()
    expect(mockedRequest).toHaveBeenCalledWith('/api/v1/plugin-packages', { signal: undefined })
  })

  it('uploads the package as multipart form data', async () => {
    mockedRequest.mockResolvedValueOnce({ packageId: 'BitWrite.Plugin.Sample', packageVersion: '1.0.0' })
    const file = new File(['signed package'], 'sample.nupkg', { type: 'application/octet-stream' })
    await importPluginPackage(file)
    const [path, options] = mockedRequest.mock.calls[0]
    expect(path).toBe('/api/v1/plugin-packages')
    expect(options?.method).toBe('POST')
    expect(options?.body).toBeInstanceOf(FormData)
    expect((options?.body as FormData).get('package')).toBe(file)
    expect(options).not.toHaveProperty('headers')
  })
  it('loads all registered Plugin pages when the inventory exceeds one page', async () => {
    mockedRequest
      .mockResolvedValueOnce({ plugins: [{ pluginId: 'plugin-a' }], totalCount: 2, page: 1, pageSize: 1 })
      .mockResolvedValueOnce({ plugins: [{ pluginId: 'plugin-b' }], totalCount: 2, page: 2, pageSize: 1 })
    const response = await getAllPluginRegistrations(undefined, 1)
    expect(response.plugins.map(plugin => plugin.pluginId)).toEqual(['plugin-a', 'plugin-b'])
    expect(mockedRequest).toHaveBeenNthCalledWith(
      1,
      '/api/v1/plugin-registrations?page=1&pageSize=1',
      { signal: undefined, environmentScoped: true },
    )
    expect(mockedRequest).toHaveBeenNthCalledWith(
      2,
      '/api/v1/plugin-registrations?page=2&pageSize=1',
      { signal: undefined, environmentScoped: true },
    )
  })

  it('loads Environment Plugin settings', async () => {
    mockedRequest.mockResolvedValueOnce({ revision: 3 })
    await getPluginSettings()
    expect(mockedRequest).toHaveBeenCalledWith(
      '/api/v1/plugin-settings',
      { signal: undefined, environmentScoped: true },
    )
  })

  it('sets the Gateway root activation with the current settings revision', async () => {
    mockedRequest.mockResolvedValueOnce({ revision: 4 })
    await setPluginActivation('plugin-a', 'Enabled', 3)
    expect(mockedRequest).toHaveBeenCalledWith(
      '/api/v1/plugin-settings/activation/gateway/plugin-a',
      {
        method: 'PUT',
        environmentScoped: true,
        headers: { 'If-Match': '"rev-3"' },
        body: JSON.stringify({ activation: 'Enabled' }),
      },
    )
  })

  it('removes a Gateway override to restore inherited activation', async () => {
    mockedRequest.mockResolvedValueOnce({ revision: 4 })
    await removePluginActivation('gateway', 'plugin-a', 3)
    expect(mockedRequest).toHaveBeenCalledWith(
      '/api/v1/plugin-settings/activation/gateway/plugin-a',
      {
        method: 'DELETE',
        environmentScoped: true,
        headers: { 'If-Match': '"rev-3"' },
      },
    )
  })

  it('saves ServiceRoute order independently with optimistic concurrency', async () => {
    mockedRequest.mockResolvedValueOnce({ revision: 4 })
    await savePluginOrder('service-route', ['plugin-a', 'plugin-b'], 3)
    expect(mockedRequest).toHaveBeenCalledWith(
      '/api/v1/plugin-settings/order/service-route',
      {
        method: 'PUT',
        environmentScoped: true,
        headers: { 'If-Match': '"rev-3"' },
        body: JSON.stringify({ pluginIds: ['plugin-a', 'plugin-b'] }),
      },
    )
  })

  it('requests lifecycle references for a registered Plugin', async () => {
    mockedRequest.mockResolvedValueOnce({ pluginId: 'plugin-consumers', references: [] })
    await getPluginReferences('plugin-consumers')
    expect(mockedRequest).toHaveBeenCalledWith(
      '/api/v1/plugin-registrations/plugin-consumers/references',
      { signal: undefined },
    )
  })

})
