# M29 — Receipt switches, idle sign-out, sign-in company code (27 December 2026)

Ready for owner UI testing. No owner acceptance claimed.

## What changed

**Receipt switches (Settings › Company settings › WhatsApp & payments)**
- *Send receipts for automatic matches* (`company_details.SendPaymentReceipt`, the desktop setting, renamed on screen): receipts
  for automatic matching and Buy Goods thank-you messages.
- *Send receipts when matching by hand* (new `company_details.ManualMatchReceipt`): receipts for a manual match and Match several.
- Either switch can be saved on only when an SMS template titled **PAYMENT RECEIPT** exists with text. Otherwise the save is
  refused: "Create an SMS template titled PAYMENT RECEIPT in Messages › Message templates first." This applies to any save while a
  switch is on, so a company that has a switch on without the template must add the template (or untick) before saving other settings.
- After a manual match the M-Pesa payments screen shows "Sending payment receipt to 07…" or "Payment receipt not sent: <reason>"
  (nothing when the switch is off). Match several adds "Sending N payment receipts · M not sent" with the reasons.

**Idle sign-out**: after 5 minutes without mouse, keyboard or touch use in any tab, a 30-second "Still there?" warning, then
sign-out (server cookie ended too). The sign-in screen keeps the company code and username, empties the password and puts the
cursor there. A tab reopened or a laptop woken after 5 minutes is signed out at once. Unsaved form input is lost.

**Sign-in company code**: remembered after a successful sign-in and shown locked; ✕ clears it after a confirm. The top bar on the
sign-in screen shows the remembered company name instead of "Your company workspace".

**Company name**: the signed-in top bar shows `company_details.name` (Company settings); the platform registry name is used only
when that is blank (the registry still says "Universal routing target" for tenant-a).

**Build warning**: Syncfusion's theme imported the Inter font from Google Fonts inside a CSS layer ("@import is only valid at the
top level"). `frontend/postcss-drop-theme-font.cjs` (listed in `.postcssrc.json`) removes that unused import. Restart `ng serve`
to pick it up.

## Migration

**028_manual_match_receipts.sql**: adds `company_details.ManualMatchReceipt bit NOT NULL DEFAULT 0` and copies
`SendPaymentReceipt` into it, so behaviour is unchanged until a switch is changed. Additive and replay-safe. Applied by the
Development API at its next start, including to KijaniWaste (owner approved 27 Dec 2026).

## Owner test checklist

1. Company settings with no PAYMENT RECEIPT template: tick either receipt switch, Save → refused with the template message.
2. Create the PAYMENT RECEIPT template; tick *by hand* only → saved; summary shows "Automatic matches off · By hand on".
3. Manual match a payment → green "Sending payment receipt to 07…". A customer with SMS not allowed → amber "not sent" with why.
4. Match several → result shows receipts sending / not sent.
5. *By hand* off, *automatic* on: manual match → no notice and no receipt; an automatic match still sends one.
6. Leave the app alone 4½ minutes → "Still there?"; move the mouse → stays. Leave 5 minutes → signed out, username kept, cursor
   in password.
7. Sign out and back: company code locked; ✕ asks before clearing; top bar shows the company name until cleared.

## Tests

`SettingsTests.ReceiptSwitchesNeedThePaymentReceiptTemplate`; `PaymentReceiptTests` +5 (manual switch, where it goes, why not
sent, automatic ignores the manual switch, Match several counts); `TenantAuthenticationTests.SessionShowsTheCompanyNameFromCompanySettings`.
Full backend suite **400/400 passed** on 27 Dec 2026. Headless browser checks with a stubbed API (idle sign-out with a fast-forwarded
clock, company code lock, receipt notices) at 1280×720 and 910×512.
