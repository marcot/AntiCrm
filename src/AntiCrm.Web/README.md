# AntiCRM front-end

Localized React interface for AntiCRM (Italian and English). The feature guide and the full start-up instructions are in the [main README](../../README.md) and in [`docs/user-guide.md`](../../docs/user-guide.md); the domain glossary is [`CONTEXT.md`](../../CONTEXT.md).

## Architecture

- React 19, TypeScript and Vite.
- TanStack Router for routes, TanStack Query for cache and API requests, TanStack Table for grids.
- shadcn/ui components, Radix UI, Tailwind CSS and Lucide icons.
- API calls go through `/api` and use the session cookies and antiforgery token managed by ASP.NET Core.
- The app lives under **`/app`**: Vite has `base: '/app/'` and the router `basepath: '/app'`; the domain root belongs to the public site (`src/AntiCrm.Site`). In development the address is `http://localhost:5173/app/`. For a "raw" redirect (`href`) use `import.meta.env.BASE_URL`, while the router's `to` already applies the prefix.
- `src/i18n/` contains the bundled catalog and `I18nProvider`: it uses stable keys for the UI, loads overrides from `/api/i18n`, persists the preference per user and formats dates and numbers with the current locale.
- In development `dotnet run --project src/AntiCrm.Api` starts the API and Vite through SpaProxy. In production ASP.NET Core serves the compiled SPA from `wwwroot/app` in the same container as the API.

## Main browser routes

SPA routes use English segments. The main lists are `/companies`, `/contacts`, `/leads` and `/opportunities`, with the Lead detail at `/leads/:id`; custom objects use `/objects/:name` and `/objects/:name/:id`.

The Jobs areas are `/jobs`, `/jobplanning`, `/suggestions` and `/guide`. The Setup pages are:

- Administration: `/setup/users`, `/setup/qualifications`, `/setup/object-manager`, `/setup/querypad`, `/setup/system-logs`, `/setup/external-keys`, `/setup/enrichments`, `/setup/roles`, `/setup/import`, `/setup/lead-sales`, `/setup/danger` and `/setup/translations`.
- Settings: `/setup/account`, `/setup/linkedin`, `/setup/diagnostics`, `/setup/model`, `/setup/web-search`, `/setup/email`, `/setup/sharepoint` and `/setup/appearance`.

`/activities`, `/activityplanning` and `/setup/activityplanning` remain available as compatibility redirects to the new Jobs routes.

The **Automatic / Italian / English** choice is in `/setup/appearance`; navigation entries and global surfaces use the catalog. CRM data and the editorial content of the guide are unchanged.

## Commands

From the repository root:

```bash
npm ci --prefix src/AntiCrm.Web
npm --prefix src/AntiCrm.Web run build
```

For full development, start the API project from the root as described in the [main README](../../README.md); there is no need to start a second Vite server.

Browser end-to-end tests with Playwright and axe (the API and Vite must already be reachable; the default URL is `http://localhost:5173` and the app pages are under `/app/…`):

```bash
cd src/AntiCrm.Web
npx playwright test
```

Set `E2E_BASE_URL` to use a different URL. The import tests need a `FINALE-*.xlsx` file in the root; if it is missing they are skipped.

## Structure

- `src/routes/`: file-based routes and the generated tree.
- `src/features/`: lists, record pages, import, enrichment, authentication and settings.
- `src/components/`: shared components and layout.
- `e2e/`: Playwright end-to-end tests.

For production deployment see the `Dockerfile` in the root.
