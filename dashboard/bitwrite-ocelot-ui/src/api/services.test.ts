import { beforeEach, describe, expect, it, vi } from 'vitest'

import { apiRequest } from './client'
import { getServicePluginBindings, removeServicePluginBinding, setServicePluginBinding } from './services'

vi.mock('./client', () => ({ apiRequest: vi.fn() }))
const mockedRequest = vi.mocked(apiRequest)

describe('Service Plugin binding API', () => {
  beforeEach(() => mockedRequest.mockClear())

  it('loads the Service Plugin bindings in the selected Environment', async () => {
    mockedRequest.mockResolvedValueOnce([])
    await getServicePluginBindings('service-a')
    expect(mockedRequest).toHaveBeenCalledWith(
      '/api/v1/services/service-a/plugins',
      { signal: undefined, environmentScoped: true },
    )
  })

  it('updates Service activation while preserving the supplied binding data', async () => {
    const binding = {
      required: false,
      configuration: null,
      activation: 'Enabled',
    }
    mockedRequest.mockResolvedValueOnce([])
    await setServicePluginBinding('service-a', 'plugin-a', binding)
    expect(mockedRequest).toHaveBeenCalledWith(
      '/api/v1/services/service-a/plugins/plugin-a',
      {
        method: 'PUT',
        environmentScoped: true,
        body: JSON.stringify(binding),
      },
    )
  })
  it('removes a Service Plugin binding when it is explicitly unbound', async () => {
    mockedRequest.mockResolvedValueOnce([])
    await removeServicePluginBinding('service-a', 'plugin-a')
    expect(mockedRequest).toHaveBeenCalledWith(
      '/api/v1/services/service-a/plugins/plugin-a',
      { method: 'DELETE', environmentScoped: true },
    )
  })
})
