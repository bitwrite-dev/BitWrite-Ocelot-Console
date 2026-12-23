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

Set `VITE_API_ENVIRONMENT` to the Environment configured by the Control Plane. The backend requires the `X-Environment` header for Environment-scoped operations. The initial shell displays the configured value but does not yet issue API requests.

## Scope discipline

The initial commit establishes the visual shell and project foundation only. It intentionally contains no fabricated operational metrics and no mock Gateway, Plugin, Snapshot or Publication records. Each feature page is connected to its real API contract in subsequent implementation work.
