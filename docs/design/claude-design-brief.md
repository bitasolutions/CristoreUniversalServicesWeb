# Design brief: Cristore Services Management (web)

Paste this brief into Claude Design. Attach the two reference images from `docs/ui-reference/`: `navigation.png` for the menu and module hub, and `table.png` for list screens.

## 1. What the product is

Cristore Services Management is a browser app for companies that bill residential customers a regular service charge. Examples are garbage collection and estate services. Customers live in **estates** (residential areas). They pay monthly, quarterly, half-yearly or yearly, mostly by **M-Pesa** mobile money, and they get **SMS/WhatsApp** reminders and receipts.

It replaces an older Windows desktop app. The web app reads and writes the same database, so field names and rules follow the desktop.

- **Who uses it:** office staff at the service company, on desktop and laptop screens (1280–1920 px wide), sometimes on a tablet. It is a dense, data-heavy office tool, not a consumer app.
- **Tenants:** each company (tenant) has its own database and sees only its own data. The signed-in company name is always visible.
- **Roles:**
  - **Admin** sees and does everything in their company.
  - **Users** see only the modules and actions they have permission for. Menus, cards and buttons a user can't use are hidden, not shown disabled.

## 2. Hard layout rules (the owner's, non-negotiable)

1. **Top menu only. No sidebar**, on any screen size. On narrow screens the menu becomes compact dropdowns.
2. **The page itself never scrolls.** The app fills the browser window exactly. Only the inner table panel, or a popup's body, scrolls. Headers, toolbars, pagers and popup buttons stay visible.
3. **All create, edit and view forms are popups (modals),** not separate pages.
4. **Clicking the dark backdrop never closes a popup.** Only the X, Cancel or Escape do. If there are unsaved changes, a "Discard changes?" confirmation appears first.
5. **Every popup has a close X at the top right.**
6. **Popup footer layout:**
   - "Save and add another" sits alone at the bottom left, on create forms that offer it.
   - On the right: **Save** (blue, primary) first, then **Cancel** (solid red background, white text).
   - Read-only popups have a single "Close".
7. **Table row actions are icons, not words:** a pencil for edit, an eye for view, and action-specific icons elsewhere. Each icon has a tooltip.
8. **Empty cells show "-"** (a plain hyphen), never "—" or blank.
9. **Confirmations** are a small centred white card with an amber "?" icon, a short title and message, an outlined **No** and an orange **Yes**. They use no browser alerts.
10. **Lists load 15 rows at a time.** A records bar above the table shows "15 of 2,104", a progress bar, and a **More** button.

## 3. Visual direction

- **Mood:** calm, professional and compact, like a modern accounting or ERP tool. High information density, but readable.
- **Font:** Segoe UI (system sans-serif). Body 14 px; table text 14 px; table headers 12 px semibold uppercase-ish in slate; page titles 18 px semibold.
- **Colours (current tokens, which you may refine):**
  - App background: very light grey-blue `#f1f4f5`. Panels: white with a 1 px slate-300 border, radius 6 px.
  - Text: deep navy `#17324c`; secondary text slate-500/600.
  - Top bar: dark navy, with light text and an active-item highlight.
  - Primary buttons: blue-600 `#2563eb`. Secondary buttons: white with a slate border.
  - Cancel: red-600 `#dc2626`. Confirm Yes: orange-600.
  - Status chips: Active is green-50 background with green-700 text; InActive is slate-100 with slate-600.
  - Highlight for attention rows (e.g. customers with charges 0): amber-50 row background, with the value in bold amber-700.
  - Errors: red-700 text on a red-50 notice, inside the popup.
- **Numbers:** tabular figures, right-aligned, two decimals with thousands separators (`1,500.00`). Dates are shown as `19 Dec 2026`.
- **Icons:** simple 1.6 px stroke line icons (Lucide-like).
- **Popups:** fixed max height (viewport minus 32 px) with a scrolling body. Standard width is 448 px; business forms use a wide variant of 760 px with a 3-column field grid.

## 4. App shell

- **Top bar (dark), left to right:**
  - Brand: grid icon, "Cristore", a divider, then "Services".
  - Main menu items, each with an icon and label: Home · Estates · Customers · Opening balances · Settings. Future items: Messages · M-Pesa · Users & roles.
  - On the right: the **company name** chip, then the **username** with a dropdown. The dropdown shows the role line ("Tenant Admin" or "User account") and the items My account, Change password, Refresh session and Sign out.
- **Main area:** the active screen fills the rest of the window.
- **Session states:**
  - **Opening your workspace…:** a centred spinner panel.
  - **Unable to open your workspace:** a message with Try again.
  - **Session notice bar:** shown when the session needs refreshing.

## 5. Screens to design

### 5.1 Sign in

A centred card. Fields: **Company code**, **Username**, **Password**, then a **Sign in** button. It shows an error message for failed sign-in. On first sign-in, a required **Change password** popup appears. It has the fields Current password, New password (12–128 characters) and Confirm, with no X and with "Sign out" instead of Cancel.

### 5.2 Home (module hub)

A grid of compact module cards, each with a coloured top accent, an icon, a name, a one-line description and a status label ("Available" or "Not yet available"). Only permitted modules are clickable.

| Card | Description |
|---|---|
| Estates | Manage the estates your company serves. |
| Customers | Register and manage customers by estate. |
| Opening balances | Correct yearly opening balances and charges, with a reason. |
| Company settings | Company header and logo, WhatsApp, M-Pesa and SMS settings. |
| Messages *(planned)* | SMS/WhatsApp templates, builder and test send. |
| M-Pesa *(planned)* | Received payments, raw messages, export. |
| Users & roles *(planned)* | Users, roles and default permissions. |

### 5.3 Estates (list + popup)

- **Toolbar:** title with icon; search ("Estate code or name"); Refresh; **New estate**.
- **Table:** Code · Name · Start no. (right) · Charges (right, 2 dp) · action icon.
- **Popup (New/Edit estate):** Code, Name, Start no. (next house number), and Default charges. It has Save and add another, Save and Cancel.

### 5.4 Customers (the main screen; design this one most carefully)

- **Toolbar, left to right:**
  - Title "Customers".
  - Search: "Name, M-Pesa name, phone, account or house code".
  - **Estate** dropdown ("All estates" plus estate names).
  - **House no.** box, disabled with the placeholder "Pick an estate first" until an estate is chosen.
  - **Status** dropdown (Active by default; InActive; All statuses).
  - Refresh, then **New customer**.
- **Records bar:** "15 of 2,104", a progress bar and More.
- **Table columns, in this exact order:**
  1. **Name** (bold)
  2. **Tel**
  3. Estate
  4. House no.
  5. House code (e.g. `NGMUR398`)
  6. Account date
  7. Period (Monthly, Quarterly, Half yearly or Yearly)
  8. Status chip
  9. Charges (right)
  10. Opening bal. (right)
  11. Edit icon
- **Hidden columns:** the account number and M-Pesa name. Both can still be searched.
- **Sort order:** estate, then house no., then house code.
- **Rows with Charges = 0** are highlighted amber, with the tooltip "No charges set".
- **Empty state:** an icon plus "No customers match the current search, estate, house no. or status." Or, when there are no customers at all: "No customers yet. Use New customer to add one."
- **Popup (New/Edit customer), wide with 3 columns.** The description line shows "Account CA1234 (assigned on save) · house code assigned on save". Required fields are marked with a red *. Fields:
  - **Row 1:** Full name* (2 columns, upper-case); Status (Active or InActive).
  - **Row 2:** M-Pesa name* (2 columns), with a small "Same as name" button; Category (Cash or Credit).
  - **Row 3:** Tel number*; Second tel; Account date* (defaults to today; only dates in the current year, not in the future).
  - **Row 4:** Estate* (names only); House no.; Road.
  - **Row 5:** Payment period*; Charges* (filled from the estate); First payment month* (January–December, defaulting to next month).
  - **Row 6:** Last pay date (defaults to today); Opening balance (editable on create, read-only on edit); checkboxes for SMS allowed and WhatsApp allowed.
  - **Inline messages under fields:**
    - Under a tel field, when you leave it: "Already used by customer CA1234 (JOHN DOE)."
    - Under Second tel: "Must differ from the tel number."
    - Under Account date: "Must be in 2026." or "Cannot be in the future."
  - **Notices:**
    - A help line: "Saving creates the customer's opening-balance statement line…"
    - An error notice with a **Load latest values** button, shown when someone else changed the record.
  - **Footer:** Save and add another (left), then Save and Cancel (right). After a create, a small message popup says "Customer CA1234 was created with house code NGMUR398."

### 5.5 Opening balances (list + popup)

- **Toolbar:** Year dropdown (years that have balance rows); search; Estate filter; Refresh.
- **Table:** Account · Name · Estate · House code · Year · Charges · B/F · Opening balance · C/Balance · Paid. All amounts are right-aligned. Two action icons: **Correct opening balance** (document icon) and **Correct charges** (coin icon).
- **Popup "Correct opening balance":**
  - A read-only summary of the current figures.
  - Inputs: annual amount, then balance forward.
  - A live preview: "New opening balance: 4,200.00 (annual + balance forward). Only the 2026 row changes."
  - A statement note.
  - **Reason*** (5–500 characters, required).
  - Save and Cancel.
- **Popup "Correct charges":** monthly charges input, a live preview of the new closing balance, Reason*, then Save and Cancel.

### 5.6 Settings (three cards on one screen)

The screen shows three side-by-side cards. Each has a title, a definition list of current values, and an **Edit** button that opens a popup.

1. **Company header:**
   - The logo image, shown large.
   - Name, Address, Contact, Email, Till/paybill, and Footers (2 lines).
   - **Popup fields:** Logo upload (PNG/JPEG/BMP, ≤1 MB, with a preview; it can be replaced but never removed); Name*, Address*, Contact*, Email; Footer 1 and 2 (multi-line); Till/paybill no.; checkboxes for Send payment receipt, Auto clear and Current month as start month.
2. **WhatsApp & payments:**
   - WhatsApp enabled, WhatsApp API URL, API key, Instance/number, M-Pesa API on/off, Server URL, and "Use SMS gateway app" (which turns both WhatsApp options off).
   - **API keys are write-only:** the field shows "Saved, leave empty to keep, or type a new key to replace" or "Not set". The key itself is never shown.
3. **SMS:**
   - API address, API key (write-only), Sender ID, Partner ID, Mode, and WhatsApp test number. No modem (COM port/baud/timeout) fields: they are hidden by owner decision.

### 5.7 Planned screens (design these too, in the same language)

- **M-Pesa API settings:** a fourth Settings card and popup. Fields: Consumer key*, Consumer secret*, Till/shortcode*, Head office code*, Initiator*, Initiator password* (all keys and secrets write-only), and Base URL.
- **Message templates (Messages module):**
  - A list of templates (Type, Title, a preview of the message) with edit icons.
  - **Template builder popup:**
    - Title (≤55 characters).
    - Message (≤160 characters) with a live **character counter** ("132 / 160").
    - Clickable **token chips** that insert placeholders at the cursor: `<Customer Name>`, `<Bal>`, `<Name>`, `<Tel>`, `<Paid>`, `<Month>`.
    - A live preview using sample values.
    - A **Test send** area: a phone number, then SMS or WhatsApp, then Send test.
- **M-Pesa payments:**
  - **Toolbar:** a date range (From–To); a customer-name search; a dropdown for Matched, Unmatched or All received; **Export to Excel**.
  - **Table:** Date/time · Transaction no. · Payer name · Phone · Amount · Account/Customer · Status chip (Matched in green, Unmatched in amber) · delete icon.
  - **Delete:** a confirmation popup with a required **Reason**. The payment is moved to a deleted-payments history.
  - About 20,000 rows, so paging is server-side.
- **M-Pesa raw messages:** a day picker plus text search. Table: Date/time · Message text (wrapping, monospace-ish) · Used (yes/no). About 130,000 rows.
- **Users & roles:**
  - **Users list:** Username · Role · Status · Must change password · edit icon.
  - **Roles list:** Role name · Users count · edit icon.
  - **Role popup:** Name, plus a **permission matrix** grouped by module, with Read/Write/other checkboxes for each module (Estates, Customers, Opening balances, Settings, Messages: read/write/send, M-Pesa: read/delete, Users: manage).
  - **User popup:** Role dropdown, plus "Extra permissions" on top of the role.
  - **Admin role:** fixed with full access and shown locked.

## 6. States to show for every list

- Loading ("Loading customers…").
- Empty (no data yet, or no matches for the current filters).
- Error (a red message with Try again).
- Long text truncated with a tooltip.
- A narrow viewport (≈ 1024 px) and a short viewport (≈ 650 px high), where the table and popup bodies scroll inside and the page never does.

## 7. What to deliver

1. The app shell with the top bar and account dropdown, plus Home with module cards.
2. The Customers list and the New/Edit customer popup, including the inline-error, conflict and amber charges-0 row states.
3. The Estates list and popup, and the Opening balances list with both correction popups.
4. The Settings screen with 4 cards and their popups, showing the write-only key fields.
5. The planned screens: the message template builder, the M-Pesa payments list with the delete-with-reason confirmation, M-Pesa raw messages, and Users & roles with the permission matrix.
6. Shared components: buttons (primary, secondary, red cancel, orange confirm), icon row actions, status chips, records/pager bar, toolbar filters, popup frame (X, scrolling body, footer layout), Yes/No confirmation, message popup, and form field with error.

Use only sample data such as "JOHN DOE", "SUNRISE ESTATE", "NGMUR398" and "0712 345 678". Do not use real company or customer names.

*Technical note for the hand-off back to code: the front end is Angular with Tailwind CSS. Designs should map cleanly to Tailwind utility classes and plain HTML tables and forms. Don't use component libraries such as Material or Bootstrap.*
