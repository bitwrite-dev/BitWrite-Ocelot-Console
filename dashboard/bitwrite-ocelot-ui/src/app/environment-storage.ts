export const ENVIRONMENTS = ['development', 'production', 'staging', 'uat', 'test'] as const

export type EnvironmentName = (typeof ENVIRONMENTS)[number]

export const ENVIRONMENT_STORAGE_KEY = 'bitwrite.activeEnvironment'

export function isEnvironmentName(value: unknown): value is EnvironmentName {
  return typeof value === 'string' && ENVIRONMENTS.includes(value as EnvironmentName)
}

export function readStoredEnvironment(): EnvironmentName | null {
  if (typeof window === 'undefined') return null

  const stored = window.localStorage.getItem(ENVIRONMENT_STORAGE_KEY)
  if (isEnvironmentName(stored)) return stored

  if (stored !== null) window.localStorage.removeItem(ENVIRONMENT_STORAGE_KEY)
  return null
}

export function writeStoredEnvironment(value: EnvironmentName | null): void {
  if (typeof window === 'undefined') return

  if (value) window.localStorage.setItem(ENVIRONMENT_STORAGE_KEY, value)
  else window.localStorage.removeItem(ENVIRONMENT_STORAGE_KEY)
}
