# IIS deployment: services.cristoreapps.com

Same layout as the salon (`web.cristorepos.com`) on the same server: one HTTPS site, the **API at the site root**, and the
**Angular app as a child IIS application in `/fo/`**. The app calls `/api/...` on its own address, so the sign-in cookie
and CSRF token work as they do locally. Opening `https://services.cristoreapps.com/` redirects to `/fo/`.

| Purpose  | URL                                                  |
| -------- | ---------------------------------------------------- |
| App      | https://services.cristoreapps.com/fo/                |
| API      | https://services.cristoreapps.com/api/...            |
| Version  | https://services.cristoreapps.com/api/version        |
| Health   | https://services.cristoreapps.com/health/live, /health/ready |
| M-Pesa   | https://services.cristoreapps.com/api/pay/... (links shown in Settings) |

## 1. Build the package (build machine)

Needs the .NET 10 SDK, `npm ci` done in `frontend`, and `frontend/syncfusion-license.txt`. From the repository root:

```powershell
.\scripts\publish-iis.ps1                 # API + app + server scripts
.\scripts\publish-iis.ps1 -Part Api       # API only
.\scripts\publish-iis.ps1 -Part Frontend  # app only
```

Output is a new `%TEMP%\cristore-services-iis-<time>` folder (or `-OutputDirectory`, a new folder outside the repository):

```text
cristore-services-iis-...\
  site-root\                         <-- IIS site physical path (API)
    CristoreServicesManagement.Api.dll
    web.config                       <-- Production environment, root -> /fo/ redirect, not inherited by /fo
    appsettings.json
    App_Data\keys\                   <-- sign-in encryption keys (kept across restarts)
    fo\                              <-- separate IIS application (Angular)
      index.html (base href /fo/), ngsw.json, manifest.webmanifest, web.config
  appsettings.Production.template.json
  configure-iis.ps1
  set-iis-root-redirect.ps1
  README.md                          <-- this guide
```

`site-root` never contains `appsettings.Production.json`, so copying a new package over the site cannot overwrite the
server's settings. `-FrontendFolder` changes `fo` if ever needed.

## 2. Prepare the server (first install)

The salon already needs IIS, URL Rewrite and an HTTPS certificate on this server. Add:

1. The **.NET 10 Hosting Bundle (x64)** (the salon uses .NET 9; both can be installed side by side). Run `iisreset` afterwards.
2. DNS `services.cristoreapps.com` to this server. A `*.cristoreapps.com` certificate covers it; note its thumbprint.
3. Copy the package to, for example, `C:\Sites\CristoreServices`.
4. Copy `appsettings.Production.template.json` to `site-root\appsettings.Production.json` and fill it on the server
   (never commit real values):
   - `ConnectionStrings:Master`: the master database (tenant registry).
   - `ConnectionStrings:TenantTemplate`: the SQL login used for companies, with `Database=master`.
   - One extra connection string for each **other** connection name your master registry uses for existing companies
     (for example `TenantOne`), each pointing at that company's database.
   - `ConnectionStrings:Provisioning`: only if new companies should be created from this server; leave empty otherwise.
   - `DesktopCompatibility:SmsCipherKey` / `SmsCipherIv`: the same values the desktop and local setup use, so saved
     SMS and M-Pesa secrets can be read.
   - `Cors:AllowedOrigins`, `PaymentIntake:PublicBaseUrl` and `DataProtection:KeysPath` are already set for this host.
5. As Administrator, preview and then run:

```powershell
cd C:\Sites\CristoreServices
.\configure-iis.ps1 -SiteRoot .\site-root -CertificateThumbprint <thumbprint> -WhatIf
.\configure-iis.ps1 -SiteRoot .\site-root -CertificateThumbprint <thumbprint>
```

It checks the files, settings, IIS modules, .NET 10 and the certificate, then creates site `CristoreServices` on
`https://services.cristoreapps.com`, the `/fo` application, and pools `CristoreServices-Api` (always running, so
M-Pesa matching, SMS and receipts keep working) and `CristoreServices-Frontend`. It never reuses the salon's site or
pools, and if the site already exists it only checks it.

6. Open `/api/version`, then `/fo/`, and sign in.

## 3. Updating

1. If the release adds database migrations (new files under `database/`), apply them to the master and every company
   database first. Production never changes the schema on startup (only Development does).
   - Licensing (29 Dec 2026) adds `database/migrations/sqlserver/master/0003_tenant_licences.sql` to the **master**
     only. Until it is applied, no company has a licence and nothing is locked. After it, set each company's licence
     in Settings › Companies (all) › Licence (peter).
   - Default licence (29 Dec 2026) adds `database/migrations/sqlserver/master/0004_default_licences.sql` (master only,
     after 0003). Every company **without** a licence gets one day at KES 1,500: it works today and tomorrow, then is
     view only until peter renews it. **Set or renew each live company's licence the same day you run it.** Companies
     created from Settings without a licence get the same default.
2. Copy the new `site-root` over the server's site root (`-Part Api` / `-Part Frontend` for one half). The server's
   `appsettings.Production.json` and `App_Data\keys` stay as they are.
3. Users see "Version X is available. Save your work, then reload."; nothing reloads by itself.

Bump the version before building a release: `npm run version:bump` in `frontend` (updates `version.json`).

## Notes

- **CORS:** not needed for this layout (same address). The allowed list is set to this host anyway. Add another
  address only if a separate site must call the API.
- **Sign-in keys:** kept in `site-root\App_Data\keys`. The API pool needs write access there (granted by
  `configure-iis.ps1`). If the folder is cleared, everyone signs in again; nothing else is lost.
- **Rollback:** copy back the previous `site-root`.
