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

Select one of the five supported Environments (Development, Production, Staging, Uat or Test) from the Settings page. The selection is stored in this browser under `bitwrite.activeEnvironment` and is restored after refresh.

The shared API client adds the selected value as `X-Environment` on Environment-scoped requests. If no Environment is selected, those requests are rejected locally and the UI directs the operator to Settings. Changing the selection removes cached data belonging to the previous Environment. No Environment is selected by default.

## API foundation

The shared API client, normalized API errors, Environment context and TanStack Query provider are under `src/api/` and `src/app/`. Authentication and token refresh are intentionally not implemented until a secure browser session/token-storage decision is approved.

## Scope discipline

The initial shell and foundation contain no fabricated operational metrics and no mock Gateway, Plugin, Snapshot or Publication records. Each feature page is connected to its real API contract in subsequent implementation work.
