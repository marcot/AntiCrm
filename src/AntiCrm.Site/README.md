# AntiCRM public site

Static site (Astro, TypeScript) at the domain root: a "short letter" landing page with the beta sign-up form, the privacy notice and a 404 page. Features, feedback and a blog are planned. The app lives under `/app` and the API under `/api`.

## Commands

```bash
npm ci --prefix src/AntiCrm.Site
npm --prefix src/AntiCrm.Site run dev      # http://localhost:4321 (proxies /api to :5080 and /app to :5173)
npm --prefix src/AntiCrm.Site run build    # output in src/AntiCrm.Site/dist
```

In production `dist` ends up in the root of `wwwroot` (Dockerfile and `dotnet publish`) and the app in `wwwroot/app`. To see the site served by ASP.NET locally: run `npm run build` and copy `dist/*` into `src/AntiCrm.Api/wwwroot/`.

## Build variables

| Variable | Use |
|---|---|
| `SITE_URL` | public address (canonical, Open Graph); default `https://example.com` |
| `PRIVACY_TITOLARE` | name of the data controller, shown in the privacy notice |
| `PRIVACY_CONTATTO` | email for privacy requests, shown in the privacy notice |

Without the last two the build warns and `/privacy/` shows "Informativa incompleta" (incomplete notice): **do not publish like that**. In the Dockerfile they are build args (in Coolify, *Build Variables*).

## Structure

- `src/pages/`: `index.astro` (landing), `privacy.astro`, `404.astro`.
- `src/layouts/Base.astro`: header (brand, "Iscriviti alla beta" and "Accedi" always present), footer, meta.
- `src/styles/site.css`: light/dark tokens identical to the app's ("harbor teal", `src/AntiCrm.Web/src/styles/theme.css`) and site components.
- `src/scripts/beta-form.ts`: plain JavaScript form (validation, anti-bot question from the server, errors tied to fields, confirmation). No cookies or tracking; local fonts (IBM Plex Sans via `@fontsource`), no requests to external services.
- `public/`: favicon, `robots.txt` (the app is not indexed) and `sitemap.xml`.

## Rules

- The text says only what the product does today; the future is declared as future. No invented customers, numbers or prices.
- A new form field goes in the client **and** in `BetaEndpoints.Valida` (server), with messages tied to the field.
