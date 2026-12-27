import { beforeEach, describe, expect, it, vi } from 'vitest'

import { apiRequest } from './client'
import { getPluginCatalog, getPluginObservations, getPluginPackages, getPluginReferences, importPluginPackage } from './plugins'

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
  it('requests lifecycle references for a registered Plugin', async () => {
    mockedRequest.mockResolvedValueOnce({ pluginId: 'plugin-consumers', references: [] })
    await getPluginReferences('plugin-consumers')
    expect(mockedRequest).toHaveBeenCalledWith(
      '/api/v1/plugin-registrations/plugin-consumers/references',
      { signal: undefined },
    )
  })

})
