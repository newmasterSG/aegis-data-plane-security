# Aegis web console

The admin console for the Aegis AI Security Platform, built to the spec in [`../DESIGN.md`](../DESIGN.md).

Stack: Angular 21 (standalone, zoneless, signals), Tailwind CSS v4, Angular CDK, Apache ECharts 6 and Lucide icons. Inter and JetBrains Mono are self-hosted.

## Running it

Requires Node 24.0 or newer.

```bash
npm install
npm start          # dev server on http://localhost:4200
npm test           # unit tests (Vitest)
npm run build      # production build into dist/
```

### Demo mode and live mode

The console opens in **demo mode**. A mock HTTP interceptor (`src/app/core/mock/`) answers every API call with deterministic seeded data: 7 API keys, 4 policy versions and about 1,100 gateway decisions over 9 days. Nothing leaves the browser.

To use a real control plane:

1. Start the Aegis API on `http://localhost:5146`. The dev server proxies `/v1` and `/health` there (see `proxy.conf.json`).
2. Open **Management → Settings**, switch the data source to **Live**, and paste an admin bearer token.

### Docker image

`docker build -t aegis-console .` (from this folder) builds the console into an nginx image (non-root, port 8080). nginx
serves the app and forwards `/v1/admin/`, `/v1/me` and `/health` to `AEGIS_API_URL` (default `http://aegis:8080`), the
same paths `proxy.conf.json` forwards in development. The config is in `nginx/`. CI publishes it as
`ghcr.io/newmastersg/aegis-console`, and `docker compose --profile full up -d` runs it on http://localhost:5147.

The token is kept in `sessionStorage`, so it is gone when the tab closes. It is shown masked and is attached only to `/v1/` requests. Pasting a token is a development convenience. A production deployment should sign in through OIDC instead.

## Layout

```
src/app/
  core/
    api/        typed client for the control-plane API (snake_case wire types), error mapping
    auth/       bearer-token interceptor
    domain/     pure logic: decisions, entity types, metrics, policy analysis, time ranges (unit-tested)
    state/      signal stores: session and license, gateway health (polled every 30 s), traffic
    mock/       demo-mode backend and seeded data
    settings/   data source and credential
    theme/      dark/light theme
  shared/
    ui/         buttons, badges, cards, tables and sorting, pagination, empty/error/loading states
    charts/     ECharts wrapper, theme read from CSS tokens, option builders
    overlay/    drawers, modals and confirm dialogs built on the CDK Dialog
  layout/       shell, sidebar, top bar, navigation
  features/     one folder per screen, all lazy-loaded
```

Design tokens live in `src/styles.css` as CSS variables, with a `[data-theme='light']` override, and are exposed to Tailwind through `@theme inline`.

## Screens and the API they use

| Screen | Endpoint |
|---|---|
| Overview | `/v1/admin/audit-events`, `/v1/admin/api-keys`, `/health` |
| Security Events | `/v1/admin/audit-events` (gateway decisions: allowed, redacted, blocked, failed) |
| Policies | `/v1/admin/policies`, `/policies/{v}`, `/policies/{v}/activate` |
| Data Protection | `/v1/admin/policies/active`, audit events (findings by entity type), Presidio health |
| Applications | API keys joined with their traffic (one key is one application) |
| AI Providers | `/health` checks and traffic per provider |
| Model Routing | routes observed in traffic. Route editing is not exposed by the API, so the screen says so. |
| API Keys | `/v1/admin/api-keys` (create, revoke). A new key is shown once. |
| Audit Logs | `/v1/admin/security-events` (control-plane actions) |
| Deployments | `/health` for this gateway. Fleet management is marked as not available. |
| Settings | local: data source, credential, theme |
| License | `/v1/admin/license` (GET, PUT) |

The console caps the audit page at 1,000 events, the API maximum. When a time range reaches further back than that page covers, charts say so instead of under-counting silently.

## Notes

- **Angular 21, not 22.** Angular 22 needs Node 24.15 or newer. Once Node is upgraded, `ng update @angular/core@22 @angular/cli@22` should be straightforward.
- **Vitest is pinned to `~4.0.18`.** npm 11.3 crashes ("Cannot read properties of null (reading 'edgesOut')") when resolving Vitest 4.1's peer set.
- **Raw prompts and secrets are never shown.** Event details list finding types and counts only, as the API records them.
