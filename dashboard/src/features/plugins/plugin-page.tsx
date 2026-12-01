import { useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { Package, Plus } from 'lucide-react'

import { PageHeader } from '@/components/app-layout'
import { DataTable, type Column } from '@/components/data-table'
import { EmptyState, ErrorState } from '@/components/page-state'
import { EnabledBadge } from '@/components/status-badge'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { JsonCode, JsonEditor } from '@/components/json-code'
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetFooter,
  SheetHeader,
  SheetTitle,
} from '@/components/ui/sheet'
import type { AvailablePluginResponse, PluginResponse } from '@/api'
import {
  serviceErrorMessage,
  useAvailablePlugins,
  usePluginMutations,
  usePlugins,
  type InstallPluginBody,
} from '@/features/services/queries'

const PAGE = 'page'
const PAGE_SIZE = 'pageSize'
const PAGE_SIZE_OPTIONS = [10, 20, 50, 100]

/**
 * Turns a discovered plugin manifest into the body `POST /api/v1/plugins`
 * accepts. The manifest is the source of truth; the configuration defaults to
 * whatever the plugin declares.
 */
function toInstallBody(plugin: AvailablePluginResponse): InstallPluginBody {
  return {
    id: plugin.id,
    name: plugin.name,
    version: plugin.version,
    description: plugin.description,
    scope: plugin.scope,
    capabilityKeys: plugin.capabilities,
    configuration: plugin.defaultConfiguration ?? '',
  }
}

export function PluginPage() {
  const [searchParams, setSearchParams] = useSearchParams()

  const page = Math.max(1, Number(searchParams.get(PAGE) ?? 1))
  const pageSize = Number(searchParams.get(PAGE_SIZE) ?? 20)

  const { data, isPending, isFetching, error, refetch } = usePlugins(page, pageSize)
  const available = useAvailablePlugins()
  const mutations = usePluginMutations()

  const [editing, setEditing] = useState<PluginResponse | null>(null)
  const [editValue, setEditValue] = useState('')

  const installed = data?.plugins ?? []
  const installedIds = new Set(installed.map((plugin) => plugin.id))
  const availablePlugins = available.data?.plugins ?? []

  const actionError =
    [mutations.install.error, mutations.enable.error, mutations.disable.error, mutations.uninstall.error].find(
      Boolean,
    ) ?? null
  const anyActionPending =
    mutations.enable.isPending ||
    mutations.disable.isPending ||
    mutations.uninstall.isPending ||
    mutations.install.isPending

  const updateParams = (changes: Record<string, string>) => {
    const next = new URLSearchParams(searchParams)
    for (const [key, value] of Object.entries(changes)) {
      if (value === '') next.delete(key)
      else next.set(key, value)
    }
    setSearchParams(next)
  }

  const columns: Column<PluginResponse>[] = [
    {
      key: 'name',
      header: 'Name',
      cell: (plugin) => (
        <div className="space-y-0.5">
          <p className="font-medium">{plugin.name}</p>
          <p className="font-mono text-xs text-muted-foreground">{plugin.id}</p>
        </div>
      ),
    },
    {
      key: 'version',
      header: 'Version',
      cell: (plugin) => <span className="tabular-nums">{plugin.version}</span>,
    },
    {
      key: 'scope',
      header: 'Scope',
      cell: (plugin) => <Badge variant="outline">{plugin.scope}</Badge>,
    },
    {
      key: 'status',
      header: 'Status',
      cell: (plugin) => <EnabledBadge isEnabled={plugin.isEnabled} />,
    },
    {
      key: 'capabilities',
      header: 'Capabilities',
      cell: (plugin) =>
        plugin.capabilities.length > 0 ? (
          <div className="flex flex-wrap gap-1">
            {plugin.capabilities.map((capability) => (
              <Badge key={capability} variant="secondary" className="font-mono text-xs">
                {capability}
              </Badge>
            ))}
          </div>
        ) : (
          <span className="text-muted-foreground">—</span>
        ),
    },
    {
      key: 'configuration',
      header: 'Configuration',
      cell: (plugin) => (
        <JsonCode value={plugin.configuration} className="max-h-24 max-w-xs" />
      ),
    },
    {
      key: 'actions',
      header: 'Actions',
      className: 'text-right',
      cell: (plugin) => (
        <div className="flex justify-end gap-2">
          <Button
            variant="outline"
            size="sm"
            disabled={anyActionPending}
            onClick={() => {
              setEditing(plugin)
              setEditValue(plugin.configuration ?? '')
            }}
          >
            Edit
          </Button>
          {plugin.isEnabled ? (
            <Button
              variant="outline"
              size="sm"
              disabled={anyActionPending}
              onClick={() => mutations.disable.mutate(plugin.id)}
            >
              Disable
            </Button>
          ) : (
            <Button
              variant="outline"
              size="sm"
              disabled={anyActionPending}
              onClick={() => mutations.enable.mutate(plugin.id)}
            >
              Enable
            </Button>
          )}
          <Button
            variant="destructive"
            size="sm"
            disabled={anyActionPending}
            onClick={() => mutations.uninstall.mutate(plugin.id)}
          >
            Uninstall
          </Button>
        </div>
      ),
    },
  ]

  return (
    <>
      <PageHeader
        title="Plugins"
        description="Install plugins and bind them to routes to extend what the gateway does."
      />

      <div className="space-y-8">
        <section className="space-y-3">
          <div>
            <h2 className="font-heading text-lg font-semibold">Available plugins</h2>
            <p className="text-sm text-muted-foreground">
              Plugins discovered on this host.
            </p>
          </div>

          {available.error ? (
            <ErrorState
              title="Failed to load available plugins"
              message={serviceErrorMessage(available.error)}
            />
          ) : (
            <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
              {availablePlugins.map((plugin) => {
                const isInstalled = installedIds.has(plugin.id)
                const isInstalling =
                  mutations.install.isPending && mutations.install.variables?.id === plugin.id
                return (
                  <div
                    key={plugin.id}
                    className="flex flex-col gap-3 rounded-lg border p-4"
                  >
                    <div className="flex items-start gap-3">
                      <span className="mt-0.5 rounded-md bg-muted p-2">
                        <Package className="size-5" aria-hidden="true" />
                      </span>
                      <div className="space-y-1">
                        <p className="font-medium">{plugin.name}</p>
                        <p className="font-mono text-xs text-muted-foreground">
                          {plugin.id} · v{plugin.version}
                        </p>
                      </div>
                    </div>

                    <p className="text-sm text-muted-foreground">{plugin.description}</p>

                    <div className="flex flex-wrap gap-1">
                      {plugin.capabilities.map((capability) => (
                        <Badge key={capability} variant="secondary" className="font-mono text-xs">
                          {capability}
                        </Badge>
                      ))}
                    </div>

                    <div className="mt-auto pt-2">
                      {isInstalled ? (
                        <Badge variant="secondary">Installed</Badge>
                      ) : (
                        <Button
                          size="sm"
                          disabled={mutations.install.isPending}
                          onClick={() => mutations.install.mutate(toInstallBody(plugin))}
                        >
                          <Plus className="size-4" aria-hidden="true" />
                          {isInstalling ? 'Installing…' : 'Install'}
                        </Button>
                      )}
                    </div>
                  </div>
                )
              })}
              {!available.isPending && availablePlugins.length === 0 ? (
                <p className="text-sm text-muted-foreground">
                  No plugins are deployed on this host.
                </p>
              ) : null}
            </div>
          )}
        </section>

        <section className="space-y-3">
          <div>
            <h2 className="font-heading text-lg font-semibold">Installed plugins</h2>
            <p className="text-sm text-muted-foreground">
              Plugins currently registered with the control plane.
            </p>
          </div>

          {actionError ? (
            <ErrorState
              title="Plugin action failed"
              message={serviceErrorMessage(actionError)}
            />
          ) : null}

          {error ? (
            <ErrorState
              title="Failed to load plugins"
              message={serviceErrorMessage(error)}
              action={
                <Button variant="outline" size="sm" onClick={() => void refetch()}>
                  Retry
                </Button>
              }
            />
          ) : (
            <DataTable
              caption="Installed plugins"
              columns={columns}
              rows={installed}
              rowKey={(plugin) => plugin.id}
              totalCount={data?.totalCount ?? 0}
              page={page}
              pageSize={pageSize}
              pageSizeOptions={PAGE_SIZE_OPTIONS}
              onPageChange={(nextPage) => updateParams({ [PAGE]: String(nextPage) })}
              onPageSizeChange={(size) =>
                updateParams({ [PAGE_SIZE]: String(size), [PAGE]: '1' })
              }
              isLoading={isPending || (isFetching && !data)}
              emptyState={
                <EmptyState
                  title="No plugins installed yet"
                  description="Install one of the available plugins above to get started."
                />
              }
            />
          )}
        </section>
      </div>

      <Sheet
        open={editing !== null}
        onOpenChange={(open) => {
          if (!open) setEditing(null)
        }}
      >
        <SheetContent>
          <SheetHeader>
            <SheetTitle>Edit configuration</SheetTitle>
            <SheetDescription>
              {editing ? `${editing.name} (${editing.id})` : ''}. This is the
              plugin-wide configuration; individual routes can override it.
            </SheetDescription>
          </SheetHeader>
          <div className="space-y-2 py-4">
            <Label htmlFor="plugin-configuration">Configuration (JSON)</Label>
            <JsonEditor
              id="plugin-configuration"
              ariaLabel="Plugin configuration JSON"
              rows={12}
              value={editValue}
              onChange={setEditValue}
            />
            <p className="text-xs text-muted-foreground">
              Leave blank to store no configuration.
            </p>
            {mutations.updateConfiguration.isError ? (
              <p className="text-sm text-destructive">
                {serviceErrorMessage(mutations.updateConfiguration.error)}
              </p>
            ) : null}
          </div>
          <SheetFooter>
            <Button variant="outline" onClick={() => setEditing(null)}>
              Cancel
            </Button>
            <Button
              disabled={mutations.updateConfiguration.isPending}
              onClick={() => {
                if (!editing) return
                mutations.updateConfiguration.mutate(
                  {
                    id: editing.id,
                    configuration: editValue.trim() === '' ? null : editValue,
                  },
                  { onSuccess: () => setEditing(null) },
                )
              }}
            >
              {mutations.updateConfiguration.isPending ? 'Saving…' : 'Save'}
            </Button>
          </SheetFooter>
        </SheetContent>
      </Sheet>
    </>
  )
}
