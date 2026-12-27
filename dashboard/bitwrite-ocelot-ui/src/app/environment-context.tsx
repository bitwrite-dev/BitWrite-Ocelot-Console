import { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'

import { ENVIRONMENT_STORAGE_KEY, readStoredEnvironment, writeStoredEnvironment } from './environment-storage'
import type { EnvironmentName } from './environment-storage'

interface EnvironmentContextValue {
  environment: EnvironmentName | null
  setEnvironment: (environment: EnvironmentName | null) => void
}

const EnvironmentContext = createContext<EnvironmentContextValue | null>(null)

export function EnvironmentProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient()
  const [environment, setEnvironmentState] = useState<EnvironmentName | null>(readStoredEnvironment)
  const previousEnvironment = useRef(environment)

  const setEnvironment = useCallback((value: EnvironmentName | null) => {
    writeStoredEnvironment(value)
    setEnvironmentState(value)
  }, [])

  useEffect(() => {
    const handleStorageEvent = (event: StorageEvent) => {
      if (event.key === ENVIRONMENT_STORAGE_KEY) {
        const newEnvironment = readStoredEnvironment()
        if (newEnvironment && newEnvironment !== environment) {
          setEnvironmentState(newEnvironment)
        }
      }
    }
    window.addEventListener('storage', handleStorageEvent)
    if (previousEnvironment.current !== environment) {
      const previous = previousEnvironment.current
      if (previous) queryClient.removeQueries({ queryKey: ['environment', previous] })
      previousEnvironment.current = environment
    }
    return () => window.removeEventListener('storage', handleStorageEvent)
  }, [environment, queryClient])

  return (
    <EnvironmentContext.Provider value={{ environment, setEnvironment }}>
      {children}
    </EnvironmentContext.Provider>
  )
}

export function useEnvironment(): EnvironmentContextValue {
  const context = useContext(EnvironmentContext)
  if (!context) throw new Error('useEnvironment must be used within EnvironmentProvider')
  return context
}
