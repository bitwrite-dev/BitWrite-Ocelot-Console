import { createContext, useCallback, useContext, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import {
  authExpiredEventName, clearAuthSession, loginWithCredentials, logoutAuthSession,
  readAuthUser, refreshAuthSession,
} from '../api/auth'
import type { AuthUser } from '../api/auth'

type AuthStatus = 'loading' | 'authenticated' | 'unauthenticated'
interface AuthContextValue {
  status: AuthStatus
  user: AuthUser | null
  login: (username: string, password: string) => Promise<void>
  logout: () => Promise<void>
}
const AuthContext = createContext<AuthContextValue | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient()
  const [status, setStatus] = useState<AuthStatus>('loading')
  const [user, setUser] = useState<AuthUser | null>(null)

  useEffect(() => {
    let active = true
    const onExpired = () => {
      queryClient.clear()
      clearAuthSession()
      if (active) { setUser(null); setStatus('unauthenticated') }
    }
    window.addEventListener(authExpiredEventName, onExpired)
    void (async () => {
      const restored = await refreshAuthSession()
      if (!active) return
      const storedUser = restored ? readAuthUser() : null
      setUser(storedUser)
      setStatus(restored ? 'authenticated' : 'unauthenticated')
    })()
    return () => { active = false; window.removeEventListener(authExpiredEventName, onExpired) }
  }, [])

  const login = useCallback(async (username: string, password: string) => {
    const signedInUser = await loginWithCredentials(username, password)
    setUser(signedInUser)
    setStatus('authenticated')
  }, [])
  const logout = useCallback(async () => {
    try { await logoutAuthSession() } finally {
      queryClient.clear()
      setUser(null)
      setStatus('unauthenticated')
    }
  }, [queryClient])

  return <AuthContext.Provider value={{ status, user, login, logout }}>{children}</AuthContext.Provider>
}
export function useAuth() {
  const value = useContext(AuthContext)
  if (!value) throw new Error('useAuth must be used within AuthProvider')
  return value
}
