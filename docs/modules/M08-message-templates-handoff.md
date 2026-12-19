# M08 — Message templates and builder: handoff

Status: **templates, builder and test SMS/WhatsApp implemented; internal tests passing; awaiting the owner's UI check** (19 December 2026).

## Source

- **Desktop sources** (UniversalServices; identical in -lic):
  - `Frm/Communication/Templates/SmsTemplate` (builder and list);
  - `Helpers/RecreateMessage` (how tokens are filled when sending);
  - `Helpers/Sms.cs` (`TblSms`);
  - `CommunicationService.SaveTemplate/LoadSmsMessages`.
- **Table `dbo.TblSms`** (read-only inspection of universal):
  - id identity;
  - templatetype varchar(100) ('Sms');
  - messagetitle varchar(55);
  - template varchar(160);
  - member/balance/name/tel identifiers varchar(55) NULL;
  - month/paid identifiers varchar(55) NOT NULL default ''.
- **Live data in universal:** 31 Sms templates, all ASCII, single-line and with upper-case titles; the longest is 159 characters. 2 templates have an empty title, and 4 titles are used twice.
- **Receipt template:** the desktop payment-receipt flow looks up `messagetitle='payment receipt'`. universal has no such template.

## Behaviour

- **Menu:** **Messages** in the top menu and a **Message templates** card on Home (`messages.read`). New and Edit require `messages.write`.
- **List:**
  - search on title or message;
  - 15 rows at a time with More;
  - columns: Title, Message (2 lines), Placeholders, Length, and an icon action.
- **Builder (modal):**
  - **Title:** required and upper-cased (desktop CharacterCasing.Upper). A hint says PAYMENT RECEIPT is used for automatic receipts.
  - **Placeholder toggles:**
    - Customer name `<Customer Name>`, Balance `<Bal>`, Company name `<Name>`, Company tel `<Tel>`, Paid amount `<Paid>`, Month `<Month>`.
    - Toggling on inserts ` <Token> ` at the cursor; toggling off removes every copy, as in the desktop.
    - A toggle is refused when there is no room left.
  - **Message:** required, at most 160 characters (one SMS), single line (Enter is ignored; the server turns pasted line breaks into spaces). A remaining-characters counter starts at 160, as in the desktop.
  - **Preview:** fills the placeholders with example values and warns when the filled message is longer than one SMS. The desktop counter only counted the template text.
  - **Buttons:** Save and add another (new templates only), Save, and a red Cancel. Users without write access get a read-only view.
- **Placeholder columns:** the server derives the `*identifiers` columns from the text (the token, or ''). The desktop took them from checkboxes, which could disagree with the text; RecreateMessage only fills a token whose column is set.
- **Titles must be unique** (ignoring case) for new templates and for renames. Legacy duplicates and empty titles stay editable while the title is unchanged.
- **Stale check:** a version token gives a 409 with "Load latest values".
- **Audit:** `MessageTemplateCreated` / `MessageTemplateUpdated`, with before/after.
- **No delete,** as in the desktop; the runtime role has no DELETE.

## Endpoints

| Method | Path | Policy |
|---|---|---|
| GET | /api/message-templates?search=&skip=&take= | messages.read |
| GET | /api/message-templates/{id} | messages.read |
| POST | /api/message-templates | messages.write |
| PUT | /api/message-templates/{id} `{ version, changes }` | messages.write |

## Migration

`database/universal/009_message_templates_access.sql` (additive, replay-safe) grants SELECT, INSERT and UPDATE on dbo.TblSms to app_runtime. It makes no schema or data change. The Development API applies it on startup.

## Test SMS and test WhatsApp (desktop SmsSettings test buttons)

Both buttons are on the Settings SMS card for users with `messages.send`.

**Test SMS** opens a popup that takes a mobile number (07…, 01…, 254…, +254…) and sends the desktop text "This is Test Message" through the tenant's SMS API. It is a real, chargeable SMS.
- **Request** (as the desktop CommunicationService.SendMessage):
  - POST JSON `{apikey, partnerID, message, shortcode, mobile}`;
  - sent to the saved API address, lower-cased and with a trailing slash;
  - the number goes as 254XXXXXXXXX.
- **Result:** "Sent" only when the HTTP status is 200 and the first `responses` item has `response-code` 200. Otherwise the gateway's description is shown.
- **The API key:** decrypted on the server with the desktop-compatible cipher. It is never returned, logged or audited.
- **Needs the owner's server cipher settings** (`DesktopCompatibility:SmsCipherKey` / `SmsCipherIv`). Until they are set, Test SMS answers that the cipher is not configured.
- **Limits and audit:**
  - 5 test sends a minute per user (429 after that);
  - 30-second timeout;
  - every attempt is audited as `SmsTestSent` / `SmsTestFailed`, with the number, gateway host and description.
- **Endpoint:** `POST /api/settings/sms/test {tel}`, policy `messages.send`.

**Test WhatsApp** opens WhatsApp Web (`web.whatsapp.com/send?phone=<WhatsApp test number>&text=This is Test Message`) in a new tab. The user presses send there; the desktop pressed Enter for the user.

## Verification

- Backend:
  - `MessageTemplateTests` (3 tests: create/update/derive/stale/validation, title uniqueness with legacy duplicates, permissions and runtime no-DELETE);
  - `SmsTestSendTests` (2 tests: the desktop payload through a stub gateway with no live call, success and failure answers, number rules, rate limit, audit without the key, the send grant).
- Full suite **83/83 passed** on isolated databases.
- Angular production build: clean.

## Owner UI checklist

| # | Check | Result |
|---|---|---|
| 1 | Messages menu and Home card appear for Admin; the list shows the existing templates | Pending |
| 2 | New template: the toggles insert at the cursor; toggling again removes; the counter drops from 160 | Pending |
| 3 | The preview fills example values; a long filled message shows the warning | Pending |
| 4 | Saving an existing title (e.g. a second MONDAY) is refused; editing a legacy duplicate without renaming works | Pending |
| 5 | Edit and save; then the desktop SmsTemplate shows the same text and ticked placeholders | Pending |
| 6 | Two tabs: the second save gets "changed since" with Load latest values | Pending |
| 7 | After the cipher settings are configured: Test SMS to your own phone arrives; a wrong number format is refused | Pending |
| 8 | Test WhatsApp opens WhatsApp Web with the message to the test number | Pending |
