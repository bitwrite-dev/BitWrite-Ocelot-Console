import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { Trash2 } from 'lucide-react'

import { ApiError } from '@/api'
import { PageHeader } from '@/components/app-layout'
import { EmptyState, ErrorState, LoadingState } from '@/components/page-state'
import { EnabledBadge } from '@/components/status-badge'
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
  AlertDialogTrigger,
} from '@/components/ui/alert-dialog'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Table,
  TableBody,
  TableCaption,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import {
  serviceDraftFrom,
  serviceErrorMessage,
  serviceErrorTitle,
  toServiceRequest,
  useService,
  useServiceMutations,
  useServiceRoutes,
  type ServiceDraft,
} from './queries'
import { ServiceForm } from './service-form'

function formatDate(value: string): string {
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? value : parsed.toLocaleString()
}

export function ServiceDetailPage() {
  const { id } = useParams<{ id: string }>()
  const navigate = useNavigate()
  const service = useService(id)
  const routes = useServiceRoutes(id, Boolean(id))
  const { update, remove } = useServiceMutations()
  const [editing, setEditing] = useState<ServiceDraft | null>(null)
  const [deleteOpen, setDeleteOpen] = useState(false)

  if (service.isPending) return <LoadingState label="Loading service" />

  if (service.isError) {
    if (service.error instanceof ApiError && service.error.isNotFound) {
      return (
        <>
          <PageHeader title="Service not found" />
          <EmptyState
            title="No such service"
            description={
              id
                ? `No service with id ${id} exists. It may have been deleted.`
                : 'No service was requested.'
            }
            action={
              <Button asChild>
                <Link to="/services">Back to services</Link>
              </Button>
            }
          />
        </>
      )
    }

    return (
      <>
        <PageHeader title="Service" />
        <ErrorState
          title={serviceErrorTitle(service.error)}
          message={serviceErrorMessage(service.error)}
        />
      </>
    )
  }

  const data = service.data
  const anyPending = update.isPending || remove.isPending
  const dependentRoutes = routes.data?.routes ?? []

  const submit = (draft: ServiceDraft) => {
    update.mutate(
      { id: data.id, body: toServiceRequest(draft) },
      { onSuccess: () => setEditing(null) },
    )
  }

  return (
    <>
      <PageHeader
        title={data.name}
        description={data.description ?? 'The backend routes forward to.'}
        actions={
          <>
            <Button asChild variant="outline">
              <Link to="/services">Back</Link>
            </Button>
            {editing ? null : (
              <Button
                variant="outline"
                disabled={anyPending}
                onClick={() => {
                  update.reset()
                  setEditing(serviceDraftFrom(data))
                }}
              >
                Edit
              </Button>
            )}
            <AlertDialog open={deleteOpen} onOpenChange={setDeleteOpen}>
              <AlertDialogTrigger asChild>
                <Button variant="destructive" disabled={anyPending}>
                  <Trash2 className="size-4" aria-hidden="true" />
                  Delete
                </Button>
              </AlertDialogTrigger>
              <AlertDialogContent>
                <AlertDialogHeader>
                  <AlertDialogTitle>Delete this service?</AlertDialogTitle>
                  <AlertDialogDescription>
                    {data.name} will be removed from the control plane. This cannot be
                    undone.
                    {dependentRoutes.length > 0 ? (
                      <span className="mt-2 block font-medium text-destructive">
                        {dependentRoutes.length}{' '}
                        {dependentRoutes.length === 1 ? 'route' : 'routes'} reference this
                        service:{' '}
                        {dependentRoutes
                          .slice(0, 3)
                          .map((route) => route.key)
                          .join(', ')}
                        {dependentRoutes.length > 3 ? ', …' : ''}. They will be left
                        pointing at a service that no longer exists.
                      </span>
                    ) : null}
                  </AlertDialogDescription>
                </AlertDialogHeader>
                <AlertDialogFooter>
                  <AlertDialogCancel>Cancel</AlertDialogCancel>
                  <AlertDialogAction
                    onClick={() =>
                      remove.mutate(data.id, {
                        onSuccess: () => navigate('/services', { replace: true }),
                      })
                    }
                  >
                    Delete service
                  </AlertDialogAction>
                </AlertDialogFooter>
              </AlertDialogContent>
            </AlertDialog>
          </>
        }
      />

      {remove.isError ? (
        <div className="mb-6">
          <ErrorState
            title="Could not delete the service"
            message={serviceErrorMessage(remove.error)}
          />
        </div>
      ) : null}

      {editing ? (
        <section className="mb-6 rounded-lg border p-5">
          <h2 className="font-heading mb-4 text-lg font-semibold">Edit service</h2>
          <ServiceForm
            initial={editing}
            submitLabel="Save changes"
            pending={update.isPending}
            error={update.error}
            onSubmit={submit}
            onCancel={() => {
              update.reset()
              setEditing(null)
            }}
          />
        </section>
      ) : (
        <>
          <div className="mb-6 grid gap-4 rounded-lg border p-5 sm:grid-cols-2 lg:grid-cols-4">
            <div>
              <p className="text-xs text-muted-foreground">Snapshot state</p>
              <Badge
                variant={data.isDraft ? 'outline' : 'secondary'}
                className="mt-1"
              >
                {data.isDraft ? 'Draft' : 'Captured'}
              </Badge>
            </div>
            <div>
              <p className="text-xs text-muted-foreground">Endpoints</p>
              <p className="mt-1 font-medium">{data.downstreamTargets.length}</p>
            </div>
            <div>
              <p className="text-xs text-muted-foreground">Created</p>
              <p className="mt-1 text-sm">
                <time dateTime={data.createdAt}>{formatDate(data.createdAt)}</time>
              </p>
            </div>
            <div>
              <p className="text-xs text-muted-foreground">Last updated</p>
              <p className="mt-1 text-sm">
                <time dateTime={data.updatedAt}>{formatDate(data.updatedAt)}</time>
              </p>
            </div>
            <div className="sm:col-span-2 lg:col-span-4">
              <p className="text-xs text-muted-foreground">Id</p>
              <p className="mt-1 font-mono text-xs break-all">{data.id}</p>
            </div>
          </div>

          <section className="mb-6">
            <h2 className="font-heading mb-3 text-lg font-semibold">Endpoints</h2>
            <div className="rounded-lg border">
              <Table>
                <TableCaption className="sr-only">Endpoints for {data.name}</TableCaption>
                <TableHeader>
                  <TableRow>
                    <TableHead>Host</TableHead>
                    <TableHead>Port</TableHead>
                    <TableHead>Weight</TableHead>
                    <TableHead>Active</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {data.downstreamTargets.map((target) => (
                    <TableRow key={`${target.host}:${target.port}`}>
                      <TableCell className="font-mono text-xs">{target.host}</TableCell>
                      <TableCell className="font-mono text-xs">{target.port}</TableCell>
                      <TableCell className="font-mono text-xs">{target.weight}</TableCell>
                      <TableCell>
                        <EnabledBadge isEnabled={target.isActive} />
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </div>
          </section>

          <section>
            <div className="mb-3 flex items-center justify-between gap-3">
              <h2 className="font-heading text-lg font-semibold">Routes</h2>
              <span className="text-xs text-muted-foreground">
                {dependentRoutes.length}{' '}
                {dependentRoutes.length === 1 ? 'route' : 'routes'}
              </span>
            </div>
            {routes.isPending ? (
              <LoadingState label="Loading routes" />
            ) : routes.isError ? (
              <ErrorState
                title="Could not load routes"
                message={serviceErrorMessage(routes.error)}
              />
            ) : dependentRoutes.length === 0 ? (
              <EmptyState
                title="No routes yet"
                description="Routes that forward to this service will be listed here."
              />
            ) : (
              <div className="rounded-lg border">
                <Table>
                  <TableCaption className="sr-only">Routes on {data.name}</TableCaption>
                  <TableHeader>
                    <TableRow>
                      <TableHead>Key</TableHead>
                      <TableHead>Method</TableHead>
                      <TableHead>Upstream path</TableHead>
                      <TableHead>Status</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {dependentRoutes.map((route) => (
                      <TableRow
                        key={route.id}
                        className="cursor-pointer"
                        onClick={() => navigate(`/routes/${route.id}`)}
                      >
                        <TableCell className="font-mono text-xs">{route.key}</TableCell>
                        <TableCell>{route.method}</TableCell>
                        <TableCell className="font-mono text-xs">
                          {route.upstreamPath}
                        </TableCell>
                        <TableCell>
                          <EnabledBadge isEnabled={route.isEnabled} />
                        </TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              </div>
            )}
          </section>
        </>
      )}
    </>
  )
}
