# M06–M10 — Tenant settings, roles, message templates and M-Pesa: port plan

Status: **decided; M06 in progress** (19 December 2026). The owner asked to skip ahead to creation/update work:
- tenant details (company header and logo, WhatsApp and SMS settings);
- role creation with default permissions;
- message templates and builder;
- M-Pesa table displays;
- an M-Pesa details form.

Everything is per tenant: each tenant's own database, isolated by the server. No code, migration or database change has been made for these modules yet.

## Source trace

Primary UniversalServices and UniversalServices-lic are **byte-identical** for every file below, so primary is used:
CompanyDetail.cs, SmsSettings.cs, SmsTemplate.cs, ProcessedMpesa.cs, MpesaFullMessages.cs, MpesaApiSettings.cs, User.cs, Models/company_details.cs, MpesaService.cs and Helpers/Sms.cs.

### M06 Tenant details: Frm/Estate/CompanyDetail → dbo.company_details (1 row per tenant)

**Fields:**
- name, address, contact (tel), email, footer1, footer2;
- logo (`image` varbinary(max), NOT NULL);
- Lnm (lipa-na-mpesa till/paybill, varchar(30));
- switches: SendPaymentReceipt, AutoClear, EnableWhatsApp, MpesaApi, UseWhatApi, CurrentMonthAsStartMonth, UseSmsGatewayApp;
- ServerUrl (M-Pesa API URL), WhatApibaseUrl, **WhatApiKey (plain text)**, InstanceName, SenderNo (WhatsApp number).

**Validation:** name, address and contact are required. Name and address are saved upper-case.

**Behaviour:**
- "Use SMS gateway" switches both WhatsApp options off.
- The logo is browsed from jpg/jpeg/bmp/png or cleared to a placeholder.

**Side actions:**
- "Authorize WhatsApp" (WhatAppApiAuth dialog, which calls the external WhatsApp API).
- "Update" (pushes the M-Pesa portal password to the external API).
- "SMS gateway settings" (a local gateway app).
- The peter-only "Init Customers", which bulk-inserts statement lines.

**SMS settings: Frm/Communication/Settings/SmsSettings → dbo.tblsmssettings (1 row)**
- Fields: COM port, baud, GSM timeout, API address, **API key (AES-encrypted by the desktop with its built-in key)**, sender id, partner id, mode, pin, WhatsApp test number.
- Test SMS and test WhatsApp buttons send real messages.

### M07 Roles with default permissions (web-only; no desktop equivalent)

The desktop role is free text on dbo.user, with an encrypted, reversible password. The web already has:
- app.Roles (admin, user);
- app.Users.RoleName, limited by CK_WebUsers_RoleName to user/admin;
- per-user app.UserPermissions, limited by CK_Permission;
- Admin means full access within the tenant.

A role with default permissions therefore needs new schema.

### M08 Message templates and builder: Frm/Communication/Templates/SmsTemplate → dbo.TblSms (31 rows in universal)

- **Fields:** MessageTitle (varchar 55), Template (varchar **160**, one SMS), TemplateType ("Sms").
- **Placeholder flags** (MemberIdentifiers, BalanceIdentifiers, NameIdentifiers, TelIdentifiers, PaidIdentifiers, MonthIdentifiers). Each stores its token, or "" when unused.
- **Builder:** ticking a placeholder inserts ` <Customer Name> `, `<Bal>`, `<Name>`, `<Tel>`, `<Paid>` or `<Month>` at the cursor; unticking removes it. A remaining-characters counter starts at 160.
- **Save:** new rows only. The desktop's SaveUpdate uses the id, so editing a loaded template updates it. No delete.

### M09 M-Pesa displays

- **ProcessedMpesa → dbo.mpesa_details** (20,580 rows; status 1 = matched, 0 = unmatched, 52 unmatched):
  - date range (entry_date), customer-name filter, "Un Matched" and "All received" toggles;
  - columns: Id, trx number, customer, entry date, trx time, trx date, tel, amount, status;
  - Excel export and print;
  - **Delete**: copies the row to mpesa_details_deleted, then deletes it by transaction number.
- **MpesaFullMessages → dbo.mpesa_message** (131,878 raw SMS): filter by day or by text.

### M10 "M-Pesa details form"

There is **no desktop form that creates or edits mpesa_details**; its rows come from the SMS/API intake. The only M-Pesa create/update form is **MpesaApiSettings → dbo.tblMpesaApiAuth**:
- fields: consumer key, consumer secret, till/shortcode, head-office code, initiator, initiator password (security), base URL;
- all are required except the URL;
- 0 rows in universal;
- after an update, the desktop pushes the password to the external portal.

## Desktop defects / risks to fix in the web port

1. **Secrets stored and shown in plain text:** WhatApiKey, the M-Pesa key/secret/initiator password. The SMS API key uses AES with a key embedded in the desktop binary. The web should never return a stored secret to the browser; replacing it is write-only.
2. **Desktop company save writes the whole row**, including the logo, with no concurrency check: stale saves overwrite. The web uses a 409 stale check.
3. **Template counter** counts tokens, not the rendered message length. Placeholders expand at send time, so 160 is not guaranteed.
4. **Mpesa delete** is a hard delete by transaction number (it can remove duplicates with the same number), with no reason.
5. **External calls** (test SMS/WhatsApp, WhatsApp authorization, M-Pesa password push) act on live services.

## Proposed web modules (subject to decisions)

| Module | Screen | Data | Permission(s) |
|---|---|---|---|
| M06 Company & messaging settings | One settings screen with tabs/sections: Company header + logo, WhatsApp, SMS | company_details, tblsmssettings | settings.read / settings.write (new) |
| M07 Roles | Role list + modal (name, default permissions as checkboxes); user role assignment uses it | app.Roles + new app.RolePermissions | users.manage |
| M08 Message templates | List + modal builder (placeholder buttons insert at cursor, live length and rendered-preview length) | dbo.TblSms | messages.read / messages.write (new) |
| M09 M-Pesa | Two tabs: Payments (mpesa_details, date range, search, matched filter, server paging) and Raw messages (mpesa_message, by day/text) | read-only | mpesa.read (new) |
| M10 M-Pesa API settings | Modal form on the settings screen, secrets write-only | tblMpesaApiAuth | settings.write |

**Common to all:** tenant database only, server-side validation, stale 409, audit (with secret values never written to the audit), additive migrations (grants, new permissions via a widened CHECK, the RolePermissions table), modal forms and no page scroll.

Logo: PNG/JPEG/BMP only, checked by magic bytes, at most 1 MB, served through an authenticated endpoint.

**Suggested order:** M06 → M10 (same screen) → M08 → M09 → M07.

## Owner decisions (19 December 2026)

1. **M-Pesa form:** port the desktop M-Pesa **API settings** form (dbo.tblMpesaApiAuth). No manual payment entry.
2. **Secrets:** write-only and desktop-compatible. Stored values are never sent back to the browser; it shows only "set" / "replace".
   - Values are stored exactly as the desktop expects.
   - The SMS API key is AES-encrypted like the desktop. The cipher key and IV come from the server secrets store (configuration `DesktopCompatibility:SmsCipherKey` / `SmsCipherIv`), never from source code.
   - Until they are configured, the SMS API key cannot be replaced from the web.
3. **Roles:** live role permissions. Users with a role get its permissions automatically, plus individual extra grants. Admin stays fixed with full access.
4. **Included actions:** M-Pesa delete (move to mpesa_details_deleted, with a reason and audit), test SMS/WhatsApp send, and Excel export of M-Pesa payments.
