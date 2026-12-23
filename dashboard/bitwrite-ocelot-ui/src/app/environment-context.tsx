import { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'

interface EnvironmentContextValue {
  environment: string | null
  setEnvironment: (environment: string | null) => void
}

const EnvironmentContext = createContext<EnvironmentContextValue | null>(null)

function readConfiguredEnvironment(): string | null {
  const configured = import.meta.env.VITE_API_ENVIRONMENT?.trim()
  return configured ? configured : null
}

export function EnvironmentProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient()
  const [environment, setEnvironmentState] = useState<string | null>(readConfiguredEnvironment)
  const previousEnvironment = useRef(environment)

  const setEnvironment = useCallback((value: string | null) => {
    const normalized = value?.trim()
    setEnvironmentState(normalized ? normalized : null)
  }, [])

  useEffect(() => {
    if (previousEnvironment.current !== environment) {
      const previous = previousEnvironment.current
      if (previous) {
        queryClient.removeQueries({ queryKey: ['environment', previous] })
      }
      previousEnvironment.current = environment
    }
  }, [environment, queryClient])

  return (
    <EnvironmentContext.Provider value={{ environment, setEnvironment }}>
      {children}
    </EnvironmentContext.Provider>
  )
}

export function useEnvironment(): EnvironmentContextValue {
  const context = useContext(EnvironmentContext)
  if (!context) {
    throw new Error('useEnvironment must be used within EnvironmentProvider')
  }
  return context
}
