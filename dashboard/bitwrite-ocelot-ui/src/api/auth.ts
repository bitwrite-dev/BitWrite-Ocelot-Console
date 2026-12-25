const API_BASE_URL = (import.meta.env.VITE_API_BASE_URL?.trim() ?? '').replace(/\/$/, '')
const REFRESH_TOKEN_KEY = 'bitwrite.auth.refreshToken'
const USER_KEY = 'bitwrite.auth.user'
const AUTH_EXPIRED_EVENT = 'bitwrite:auth-expired'

export interface AuthUser {
  userId: string
  username: string
  displayName: string | null
  email: string | null
}

interface LoginResponse extends AuthUser {
  accessToken: string
  refreshToken: string
  expiresIn: number
}

interface RefreshResponse {
  accessToken: string
  refreshToken: string
  accessTokenExpiresAt: string
  refreshTokenExpiresAt: string
}

let accessToken: string | null = null
let refreshInFlight: Promise<boolean> | null = null

function endpoint(path: string) { return `${API_BASE_URL}${path}` }
function readRefreshToken(): string | null {
  try { return window.sessionStorage.getItem(REFRESH_TOKEN_KEY) } catch { return null }
}
function writeRefreshToken(token: string | null) {
  try {
    if (token) window.sessionStorage.setItem(REFRESH_TOKEN_KEY, token)
    else window.sessionStorage.removeItem(REFRESH_TOKEN_KEY)
  } catch { /* The in-memory access token remains usable for this tab. */ }
}
function writeUser(user: AuthUser | null) {
  try {
    if (user) window.sessionStorage.setItem(USER_KEY, JSON.stringify(user))
    else window.sessionStorage.removeItem(USER_KEY)
  } catch { /* User display metadata is non-essential. */ }
}
export function readAuthUser(): AuthUser | null {
  try {
    const raw = window.sessionStorage.getItem(USER_KEY)
    if (!raw) return null
    const value = JSON.parse(raw) as AuthUser
    return value && typeof value.username === 'string' ? value : null
  } catch { return null }
}
export function getAccessToken() { return accessToken }
export function clearAuthSession() {
  accessToken = null
  writeRefreshToken(null)
  writeUser(null)
}
function storeTokens(access: string, refresh: string) {
  accessToken = access
  writeRefreshToken(refresh)
}
async function parseFailure(response: Response): Promise<Error> {
  let payload: { error?: string; message?: string; detail?: string } = {}
  try { payload = await response.json() as typeof payload } catch { /* ignore */ }
  return new Error(payload.error ?? payload.message ?? payload.detail ?? (response.status === 401 ? 'Invalid username or password.' : 'Authentication request failed.'))
}
export async function loginWithCredentials(username: string, password: string): Promise<AuthUser> {
  const response = await fetch(endpoint('/api/v1/auth/login'), {
    method: 'POST',
    headers: { Accept: 'application/json', 'Content-Type': 'application/json' },
    body: JSON.stringify({ username, password }),
  })
  if (!response.ok) throw await parseFailure(response)
  const result = await response.json() as LoginResponse
  if (!result.accessToken || !result.refreshToken) throw new Error('The authentication response did not contain valid tokens.')
  const user: AuthUser = { userId: result.userId, username: result.username, displayName: result.displayName, email: result.email }
  storeTokens(result.accessToken, result.refreshToken)
  writeUser(user)
  return user
}
export function refreshAuthSession(): Promise<boolean> {
  if (refreshInFlight) return refreshInFlight
  const refreshToken = readRefreshToken()
  if (!refreshToken) return Promise.resolve(false)
  refreshInFlight = (async () => {
    try {
      const response = await fetch(endpoint('/api/v1/identity/tokens/refresh'), {
        method: 'POST',
        headers: { Accept: 'application/json', 'Content-Type': 'application/json' },
        body: JSON.stringify({ refreshToken }),
      })
      if (!response.ok) { clearAuthSession(); return false }
      const result = await response.json() as RefreshResponse
      if (!result.accessToken || !result.refreshToken) { clearAuthSession(); return false }
      storeTokens(result.accessToken, result.refreshToken)
      return true
    } catch {
      return false
    } finally {
      refreshInFlight = null
    }
  })()
  return refreshInFlight
}
export async function logoutAuthSession(): Promise<void> {
  const token = accessToken
  try {
    if (token) await fetch(endpoint('/api/v1/auth/logout'), { method: 'POST', headers: { Authorization: `Bearer ${token}`, Accept: 'application/json' } })
  } catch { /* Local sign-out must still complete when the API is unreachable. */ }
  finally { clearAuthSession() }
}
export function notifyAuthExpired() {
  if (typeof window !== 'undefined') window.dispatchEvent(new Event(AUTH_EXPIRED_EVENT))
}
export const authExpiredEventName = AUTH_EXPIRED_EVENT
