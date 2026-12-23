# BitWrite Ocelot Console — New Dashboard

This is the clean replacement frontend. The previous application remains preserved in `../bitwrite-ocelot-ui-0/` and is not imported at runtime.

## Stack

React 19, TypeScript, Vite, Tailwind CSS v4, React Router, TanStack Query and Lucide.

## Setup

```bash
npm ci
cp .env.example .env.local
npm run dev
```

The Vite development server uses port 5174 and proxies `/api` to the ASP.NET Core API at port 5039 by default. Configure `VITE_DEV_API_TARGET` when needed.

## Environment context

Set `VITE_API_ENVIRONMENT` to the exact Environment served by the Control Plane. It is intentionally blank in `.env.example`: the frontend must not guess an Environment or assume that the backend exposes an Environment catalog. The backend requires the `X-Environment` header for Environment-scoped operations.

The application Environment context is the single source for the selected Environment. Environment-scoped API calls must receive that value explicitly; they fail locally with `ENVIRONMENT_NOT_SELECTED` when it is absent. Environment-scoped TanStack Query keys include the Environment, and changing the Environment clears the prior Environment-scoped cache.

The current shell displays the configured Environment (or an unselected state). It does not yet provide an interactive Environment picker or issue feature API requests.

## API foundation

The shared API client, normalized API errors, Environment context and TanStack Query provider are under `src/api/` and `src/app/`. Authentication and token refresh are intentionally not implemented until a secure browser session/token-storage decision is approved.

## Scope discipline

The initial shell and foundation contain no fabricated operational metrics and no mock Gateway, Plugin, Snapshot or Publication records. Each feature page is connected to its real API contract in subsequent implementation work.
