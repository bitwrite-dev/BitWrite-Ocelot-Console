export const queryKeys = {
  environment: (environment: string, ...segments: readonly unknown[]) =>
    ['environment', environment, ...segments] as const,
  global: (...segments: readonly unknown[]) => ['global', ...segments] as const,
}

export const environmentQueryKeys = {
  gateways: (environment: string) => queryKeys.environment(environment, 'gateways'),
  gateway: (environment: string, gatewayId: string) =>
    queryKeys.environment(environment, 'gateways', gatewayId),
  services: (environment: string, ...segments: readonly unknown[]) =>
    queryKeys.environment(environment, 'services', ...segments),
  routes: (environment: string, ...segments: readonly unknown[]) =>
    queryKeys.environment(environment, 'routes', ...segments),
  pluginCatalog: (environment: string, ...segments: readonly unknown[]) =>
    queryKeys.environment(environment, 'plugin-catalog', ...segments),
  pluginRegistrations: (environment: string, ...segments: readonly unknown[]) =>
    queryKeys.environment(environment, 'plugin-registrations', ...segments),
  snapshots: (environment: string, ...segments: readonly unknown[]) =>
    queryKeys.environment(environment, 'snapshots', ...segments),
  publications: (environment: string, ...segments: readonly unknown[]) =>
    queryKeys.environment(environment, 'publications', ...segments),
}
