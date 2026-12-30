# AntiCRM

A small, self-hosted CRM for **B2B prospecting**. It keeps Companies and Contacts that come from data extractions and Excel/CSV files, and completes them with automatic **enrichment**: company website, LinkedIn, contact discovery, email verification and an AI-written company profile. Every enrichment result is a *proposal* with a confidence level: above a threshold it is applied automatically, below it waits for your decision.

> **Status:** v1 is implemented and in daily use. The UI and the user guide are available in English and Italian; code comments and test names are mostly in Italian.

![Companies list with filters, saved views and qualifications](docs/images/companies.png)

<details>
<summary>More: enrichment suggestions waiting for review</summary>

![Enrichment suggestions with confidence levels, to accept or reject](docs/images/suggestions.png)

</details>

<sub>Screenshots use fictitious demo data. Field names and seeded values are in Italian by default.</sub>

## Features

- **Companies and Contacts** — dense lists with full-text search (SQLite FTS5), filters, saved and shared views, CSV/XLSX export, per-field change history, soft-delete bin.
- **Import** — Excel/CSV with a matching key of your choice, preview and warnings, bulk update with preview and undo.
- **Enrichment jobs** — asynchronous and schedulable: website and VAT lookup, LinkedIn company and people search, email verification and guessing, web search, LLM company profile (Claude or any OpenAI-compatible endpoint).
- **Proposals** — confidence-scored suggestions, auto-apply thresholds, rejected values are not proposed again.
- **Custom model** — qualifications, custom fields, calculated fields (Excel-like formulas), custom objects, relations, reports and SQL quick queries for admins.
- **Roles and sharing** — record ownership and sharing, field-level rules, API keys for integrations.
- **Outreach** — Outlook (Microsoft Graph) drafts and sending, email templates.
- **GDPR tools** — consent tracking, erasure on request, exclusion list.
- **AI assistant** — a confined assistant over your data, in the web app and, optionally, on WhatsApp.
- **Public API** — `/api/v1` with API keys and an OpenAPI spec at `/api/v1/openapi.json`.

## Quick start with Docker

Requirements: Docker with Compose.

```bash
git clone https://github.com/marcot/AntiCrm.git
cd AntiCrm
cp .env.example .env
# edit .env: set at least ADMIN_EMAIL and ADMIN_PASSWORD (used once, to create the first Admin)
docker compose up -d --build
```

Open <http://localhost:8080/app/> and sign in with the Admin credentials from `.env`. Health check: `curl http://localhost:8080/api/health` → `{"status":"ok"}`.

To try the app with fictitious data, set `ANTICRM_SEED_DEMO=true` in `.env` before the first start: it creates about 50 made-up companies with contacts, only on an empty database.

Leave `ANTICRM_DB_PATH`, `ANTICRM_DATA_PROTECTION_PATH` and `APP_BASE_URL` commented out in `.env` when using Docker Compose: the container already points them at the volume. Data (SQLite database, uploads, encryption keys) lives in the `anticrm-data` Docker volume: back it up. Set `APP_BASE_URL` in `.env` to the public URL when you put the app behind a reverse proxy; TLS is terminated by the proxy and the auth cookies are `Secure` in production.

## Run from source

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download), Node.js and npm (Playwright/Chromium only for browser tests).

```bash
cp .env.example .env                  # set ADMIN_EMAIL and ADMIN_PASSWORD
dotnet restore AntiCrm.sln
npm ci --prefix src/AntiCrm.Web

# terminal 1: API, database and background worker on :5080
dotnet run --project src/AntiCrm.Api --launch-profile solo-api
# terminal 2: React app on :5173
npm --prefix src/AntiCrm.Web run dev
```

Open <http://localhost:5173/app/> and sign in with `ADMIN_EMAIL` / `ADMIN_PASSWORD`. The database is created and migrated on first start, under `./data/` (SQLite file, upload folder and encryption keys; it is git-ignored). If port 5080 or 5173 is already taken, stop the other process or pass `--urls http://localhost:<port>` to `dotnet run`. Tests: `dotnet test AntiCrm.sln` (API and enrichment) and `npx playwright test` from `src/AntiCrm.Web` (browser and accessibility tests, API and Vite must be running).

## First steps

1. Sign in as Admin and, if you did not enable demo data, import a CSV/XLSX of companies and contacts (**Import**).
2. Open **Settings** to add what you need: an AI key (Claude or OpenAI-compatible) for the company profile and the assistant, a SearXNG URL for web search, Resend for email, Outlook for drafts. Everything optional stays off until configured.
3. Read the in-app **Guide** (also in [`docs/user-guide.md`](docs/user-guide.md)) for a tour of every feature.

## Configuration

All settings are environment variables, documented in [`.env.example`](.env.example); most can also be changed from **Settings** in the UI. Everything optional is off until configured.

| Area | Variables |
|---|---|
| Core | `ANTICRM_DB_PATH`, `ANTICRM_DATA_PROTECTION_PATH`, `APP_BASE_URL`, `ADMIN_EMAIL`, `ADMIN_PASSWORD`, `ANTICRM_SEED_DEMO` |
| Email (password reset, notifications) | `RESEND_API_KEY`, `MAIL_FROM` |
| AI profile and assistant | `ANTHROPIC_API_KEY` or `OPENAI_API_KEY` (+ `OPENAI_BASE_URL`), `LLM_PROVIDER` |
| Web search | `SEARXNG_URL` (self-hosted SearXNG; falls back to scraping) |
| LinkedIn | per-user `li_at` cookie set in the UI, `LINKEDIN_DAILY_LIMIT` |
| WhatsApp bridge (optional) | `WHATSAPP_BRIDGE_SECRET`, `WHATSAPP_AUTH_KEY`, `WHATSAPP_PHONE_NUMBER` |

## Architecture

One ASP.NET Core application hosts the API, the background job worker and the React front-end; one container, one SQLite file.

| Path | Role |
|---|---|
| `src/AntiCrm.Api` | REST API, EF Core + SQLite, authentication (ASP.NET Identity), job worker |
| `src/AntiCrm.Enrichment` | Enrichment logic (email, website, LinkedIn, web search, LLM), independent of the web server |
| `src/AntiCrm.Web` | React 19 + Vite + TypeScript UI, based on shadcn-admin (served under `/app`) |
| `src/AntiCrm.Site` | Static public site (Astro) served at `/` |
| `services/whatsapp-baileys` | Optional WhatsApp bridge (Node), enabled with `docker compose --profile whatsapp up` |
| `tests/` | API integration tests and enrichment parity tests |


## Documentation

The user guide is [`docs/user-guide.md`](docs/user-guide.md) (English; Italian version in [`docs/user-guide.it.md`](docs/user-guide.it.md)); it is also shown inside the app under *Guida*. [`CONTEXT.md`](CONTEXT.md) is the domain glossary and [`.env.example`](.env.example) documents every setting. The public API is described by its OpenAPI spec at `/api/v1/openapi.json`.

## Responsible use

AntiCRM can automate actions against third-party services. You are responsible for complying with the law and with each service's terms.

- **Personal data (GDPR).** The app stores business contacts and includes consent, erasure and exclusion-list tools; using them correctly is up to you.
- **LinkedIn.** Enrichment uses a session cookie you provide. Automated access may breach LinkedIn's terms of service and can get the account restricted. Daily limits are configurable; use at your own risk.
- **Email verification.** SMTP probes stop at `RCPT TO` and never send a message. Public SOCKS5 proxies, if enabled, are third-party infrastructure.
- **WhatsApp.** The bridge uses Baileys, an **unofficial** WhatsApp Web client. It violates WhatsApp's terms and can lead to the number being banned. Use a dedicated number, and only if you accept that risk. It is disabled unless you start the `whatsapp` profile.

## License

Released under the [Functional Source License, Version 1.1, MIT Future License](LICENSE) (FSL-1.1-MIT): free for any purpose except offering a competing commercial product or service, and each release converts to the MIT license two years after it is published. This is *source-available*, not OSI open source.

Third-party components keep their own licenses (see `THIRD_PARTY_NOTICES.md`).
