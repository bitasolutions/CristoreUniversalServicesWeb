# M06 — Tenant settings (company header, logo, WhatsApp, SMS) handoff

Status: **Ready for owner manual UI testing.** Backend internally verified. No owner result recorded yet. The trace, desktop defects and owner decisions are in M06-M10-settings-roles-messaging-mpesa-plan.md.

## What changed

**API on canonical dbo.company_details and dbo.tblsmssettings** (one row each, per tenant database).

| Endpoint | Permission |
|---|---|
| `GET /api/settings/company` (204 when the tenant has no row) | settings.read |
| `GET /api/settings/company/logo` (PNG/JPEG/BMP/GIF by content) | any signed-in user of the tenant (header image) |
| `PUT /api/settings/company` (`{version, changes}`; creates the row if missing, a logo is then required) | settings.write + CSRF |
| `GET /api/settings/sms` (204 when missing) | settings.read |
| `PUT /api/settings/sms` | settings.write + CSRF |

Admin needs no grants.

**Desktop rules kept:**
- name, address and contact are required, in that order;
- name and address are upper-cased;
- "Use SMS gateway" turns both WhatsApp options off (enforced on the server too).

**Added:**
- column limits and printable ASCII only (the columns are varchar);
- email format, and http(s)-only URLs;
- the WhatsApp test number in 254… format with digits only (desktop test rule);
- numbers ≥ 0;
- logo: PNG/JPEG/BMP checked by content, ≤ 1 MB. It can be replaced, not removed, because the desktop cannot open the form without an image.

**Secrets (owner decision: write-only, desktop-compatible):**
- WhatApiKey and the SMS API key are never returned; the API reports only "saved / not set". An empty input keeps the stored value, and a typed value replaces it.
- The SMS key is encrypted exactly like the desktop (AES-256-CBC, PKCS7, ASCII key/IV, Base64), so the desktop keeps working.
- The cipher key and IV are read **only from server configuration**, `DesktopCompatibility:SmsCipherKey` (32 characters) and `DesktopCompatibility:SmsCipherIv` (16 characters). They are not in the repository.
- Until they are configured, the SMS key field is disabled; every other SMS setting can still be saved.
- To configure, give the Development API the desktop's values through environment variables `DesktopCompatibility__SmsCipherKey` / `DesktopCompatibility__SmsCipherIv`, or through an ignored secrets file. Never commit them.

**Stale check:** each view carries an opaque version token, a hash of every stored value including secrets and the logo. A save from an older version returns 409 with "Load latest values". This fixes the desktop's silent whole-row overwrite.

**Audit:**
- `CompanySettingsCreated/Updated` and `SmsSettingsCreated/Updated`, with before/after values.
- Secrets and image bytes are never in the audit; it records only `logoChanged`, `whatsAppKeyChanged` and `apiKeyChanged` flags.

**Tenant migration** `database/universal/007_settings_access.sql` (additive, replay-safe):
- re-creates the permission CHECK with the previous values plus `settings.read/write`, `messages.read/write/send` and `mpesa.read/delete`, the permissions for the whole M06–M10 batch (widening only);
- grants app_runtime SELECT/INSERT/UPDATE on company_details and tblsmssettings, with no DELETE.

**UI:**
- A Company settings card on Home and a Settings link in the top menu.
- The screen has three read-only cards: Company header (with logo), WhatsApp & payments, and SMS.
- Each card has Edit (or Create), which opens a modal:
  - Company header: name, address, contact, email, till/paybill, start-month option, footers, and logo choose/replace with preview;
  - WhatsApp & payments: switches, URLs, instance, number, and a write-only key;
  - SMS: API address, sender id, write-only key, partner id, mode, pin, and test number. Modem settings (COM port, baud, GSM timeout) are hidden in the web UI by owner decision (19 December 2026); stored values are preserved and sent back unchanged.
- Cancel asks before discarding changes; the backdrop does nothing; the screen scrolls internally.

## Internal verification (19 December 2026)

- **Backend suite:** 74 passed, 0 failed, 0 skipped, on new isolated SQL Server 2014 databases. The fixture now holds full synthetic copies of company_details (with its unique name index) and tblsmssettings; synthetic cipher values are configured only in the test host.
- **3 new SettingsTests cover:**
  - the key never appearing in GET output;
  - upper-casing, the SMS-gateway rule, the key kept when the field is empty and replaced when given, logo replace and serve, stale 409, every validation case, and no secret in the audit;
  - SMS create → update: the stored key decrypts with the desktop algorithm, is kept on update, and is never returned; stale 409; the 254 rule; negatives; without the cipher configured the key is refused while other fields save;
  - grants (read vs write, logo visible to any tenant user, 401 signed out) and the runtime role unable to delete.
- **Builds:** solution build 0 warnings / 0 errors. Angular production build had no warnings (settings lazy chunk 26.96 kB), in a temporary folder.
- **Not done:** no browser automation, no deployed database writes, no restart. **Migrations 006 and 007 are not yet applied** to tenant-a or tenant-b; they are applied on the next owner-approved Development API restart.

## Live-data warning

Saving in tenant-a (universal) changes the **real** company header and messaging settings that the desktop uses for receipts and sending. **Test in tenant-b first.**

## Owner manual checklist

| Check | Expected result | Owner result |
|---|---|---|
| Home/menu with settings.read, + write, neither, Admin | Card/link with read; Edit/Create only with write/Admin | Pending |
| Open Settings (tenant-b) | Three cards; logo shows; keys show "Saved"/"Not set" only | Pending |
| Edit header: lower-case name/address | Saved upper-case; the desktop CompanyDetail shows the same values | Pending |
| Replace logo (PNG ≤ 1 MB) | Preview, then the new logo on the card; the desktop shows it and reports print it | Pending |
| Wrong file type / > 1 MB | Clear message; nothing saved | Pending |
| Empty name/address/contact; bad email/URL | Clear messages in the modal | Pending |
| WhatsApp & payments: turn on SMS gateway | Both WhatsApp switches turn off and stay off after save | Pending |
| WhatsApp key empty vs new value | Empty keeps the key (desktop still sends); a new value replaces it | Pending |
| SMS edit without the cipher configured | Key field disabled with an explanation; other fields save | Pending |
| SMS key after configuring the cipher | Desktop SmsSettings shows the new key (decrypts) | Pending |
| Stale edit (save in the desktop, then save in the web) | Conflict + "Load latest values" | Pending |
| Cancel / Escape / backdrop; narrow / zoom | No save; confirmation only when changed; no page scroll | Pending |

## Known limits

- Test SMS/WhatsApp send (owner-approved) is planned with M08 message templates, which brings the sending service. WhatsApp "Authorize", the M-Pesa portal password push and the local SMS-gateway app settings are not ported; they are desktop actions that call external services.
- The peter-only "Init Customers" bulk insert is not ported, deliberately.
- The logo is not yet shown in the web top bar.
