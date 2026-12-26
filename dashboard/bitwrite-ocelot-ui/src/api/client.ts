import { ApiError, toApiError } from './errors'
import { readStoredEnvironment } from '../app/environment-storage'
import { getAccessToken, refreshAuthSession, notifyAuthExpired } from './auth'

const configuredBaseUrl = import.meta.env.VITE_API_BASE_URL?.trim() ?? ''
const API_BASE_URL = configuredBaseUrl.replace(/\/$/, '')

export interface ApiRequestOptions extends Omit<RequestInit, 'headers'> {
  headers?: HeadersInit
  environmentScoped?: boolean
  environment?: string | null
}

export async function apiRequest<T>(
  path: string,
  options: ApiRequestOptions = {},
): Promise<T> {
  const { environmentScoped = false, environment, headers: suppliedHeaders, ...init } = options
  const headers = new Headers(suppliedHeaders)

  if (init.body !== undefined && !(init.body instanceof FormData) && !headers.has('content-type')) {
    headers.set('Content-Type', 'application/json')
  }
  headers.set('Accept', 'application/json')

  if (environmentScoped) {
    const selectedEnvironment = environment?.trim() || readStoredEnvironment()
    if (!selectedEnvironment) {
      throw new ApiError({
        status: 400,
        code: 'ENVIRONMENT_NOT_SELECTED',
        message: 'Select an Environment before requesting Environment-scoped data.',
      })
    }
    headers.set('X-Environment', selectedEnvironment)
  }

  const normalizedPath = path.startsWith('/') ? path : `/${path}`
  const url = `${API_BASE_URL}${normalizedPath}`
  const isAuthEndpoint = normalizedPath === '/api/v1/auth/login' || normalizedPath === '/api/v1/identity/tokens/refresh'
  const send = () => {
    const requestHeaders = new Headers(headers)
    const token = getAccessToken()
    if (token) requestHeaders.set('Authorization', `Bearer ${token}`)
    return fetch(url, { ...init, headers: requestHeaders, credentials: init.credentials ?? 'same-origin' })
  }
  let response = await send()
  if (response.status === 401 && !isAuthEndpoint) {
    const refreshed = await refreshAuthSession()
    if (refreshed) response = await send()
    if (response.status === 401) notifyAuthExpired()
  }
  if (!response.ok) throw await toApiError(response)

  if (response.status === 204 || response.headers.get('content-length') === '0') {
    return undefined as T
  }

  const contentType = response.headers.get('content-type') ?? ''
  if (!contentType.includes('application/json')) {
    return undefined as T
  }

  return (await response.json()) as T
}
