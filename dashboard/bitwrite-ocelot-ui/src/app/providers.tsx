import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { useState } from 'react'
import type { ReactNode } from 'react'

import { ApiError } from '../api/errors'
import { EnvironmentProvider } from './environment-context'

export function AppProviders({ children }: { children: ReactNode }) {
  const [queryClient] = useState(
    () =>
      new QueryClient({
        defaultOptions: {
          queries: {
            staleTime: 30_000,
            refetchOnWindowFocus: true,
            retry: (failureCount, error) =>
              error instanceof ApiError ? error.retryable && failureCount < 1 : failureCount < 1,
          },
          mutations: {
            retry: false,
          },
        },
      }),
  )

  return (
    <QueryClientProvider client={queryClient}>
      <EnvironmentProvider>{children}</EnvironmentProvider>
    </QueryClientProvider>
  )
}
