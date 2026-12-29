# Installable app (PWA) and version number — design

Owner request (29 December 2026): "Angular make app pwa. How do we manage version and show them in the app in login page. current
v=3.0.0.0001 … this is v3 since winform was 2, we had rebuilt it from scratch." Design approved: "approved, build it natively".

## Version

- Single source: `version.json` at the repo root, `{ "version": "3.0.0.0001" }` (major.minor.patch.build, build 4 digits).
- Frontend: imported at build time (`resolveJsonModule`) into `src/app/version.ts` (`APP_VERSION`).
- .NET: `Directory.Build.props` reads the file; `InformationalVersion` = `3.0.0.0001` (no git suffix), `Version` = `3.0.0.1`.
- `GET /api/version` (anonymous) → `{ "version": "3.0.0.0001" }`.
- `npm run version:bump` (frontend/tools/bump-version.mjs) increments the build part keeping 4 digits (0001 → 0002). Major/minor/patch
  are edited by hand.
- Shown: sign-in page under the card, "Cristore Services v3.0.0.0001"; My account dialog gets "Version: 3.0.0.0001".

## PWA

- `@angular/service-worker` (same major as Angular), `ngsw-config.json`: asset groups for the app shell (prefetch) and icons (lazy);
  no data groups, and `/api/**` excluded from navigation — API responses are never cached.
- Registered only in production builds (`enabled: !isDevMode()`), `registerWhenStable:30000`.
- `index.html`: manifest link, theme-color, apple-touch-icon, SVG icon; manifest icon paths fixed to the root (`icon-192.png`, …) where the
  files actually are.
- Update bar (shell, top): when the service worker reports a ready version, or `/api/version` differs from `APP_VERSION` (checked at
  start and every 30 minutes), show "Version X is available." with **Reload**. Never reloads by itself.

## Non-goals

Offline use of business data, push notifications, automatic version numbers per build.
