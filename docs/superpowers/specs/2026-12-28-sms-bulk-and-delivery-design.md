# SMS bulk sending and delivery status — design

Approved by the owner on 28 Dec 2026 ("go ahead, check delivery automatically in the background").

## Intent
Reminder lists (sent by hand from SMS reminders, and the monthly automatic run) go out one API call per message and
only ever show "Accepted" (the API took it). The owner wants larger lists sent in one bulk request, and to see whether
each message actually reached the phone.

## Goals
- A list with **more than 10** messages still waiting is sent with the provider's `sendbulk` (up to 1000 per request).
  10 or fewer keep the single `sendsms` call.
- The provider's message id is saved for every accepted message (single and bulk).
- The server checks delivery (`getdlr`) automatically in the background and the Last send list shows it.

## Non-goals
- Receipts, thank-yous, account-number SMS and test sends stay single sends.
- The provider's delivery callback (needs a public API address) — later.
- Re-sending failed messages.

## Anti-goals
- A message sent twice. The durable claim-before-HTTP rule stays: claimed rows are never resent.
- Skipping the per-recipient checks (balance/template/settings unchanged) because the send is bulk.
- The API key appearing in a log, response, test output or document.

## Approaches considered
- **Bulk inside the existing background sender (chosen).** The sender claims up to 1000 Pending recipients in one
  transaction, re-checks them with one preview call, marks them Dispatching, commits, sends one bulk request and maps the
  answers back by `clientsmsid` = our item id. Keeps all existing safety rules.
- Bulk from the "Queue and send" button directly: holds the browser request open for a big HTTP call; rejected.
- Delivery: background checks (chosen) vs a "Check delivery" button; the owner chose background.

## Provider protocol (from SMS API DOCUMENTATION.pdf)
- Endpoints share the saved API address's scheme and host (as the balance check already does):
  `/api/services/sendbulk` (POST) and `/api/services/getdlr` (GET `apikey`, `partnerID`, `messageID`).
- Bulk body: `{"count":N,"smslist":[{"partnerID","apikey","pass_type":"plain","clientsmsid":<item id>,"mobile","message","shortcode"}]}`.
  Answer: `{"responses":[{"response-code":200,"response-description","mobile","messageid","clientsmsid","networkid"}]}`;
  a whole-request error is `{"response-code":1006,"response-description":"Invalid credentials"}`.
- getdlr answer: `{"response-code":200,"message-id","delivery-status","delivery-description":"DeliveredToTerminal","delivery-time":"2024-11-01 11:15:32"}`;
  no report yet: response-code 1008/1009.
- Delivery descriptions: DeliveredToTerminal, AbsentSubscriber (arrives 18–24 h later), DeliveryImpossible,
  SenderName Blacklisted, SentToNetwork, Unknown, Scheduled.

## Decisions
- **Outcome per recipient (bulk):** HTTP 200 and an answer with its `clientsmsid` and code 200 → Accepted (+ message id);
  its own non-200 code → Rejected; no answer for it → Unknown. A whole-request error (HTTP 200 with a numeric top-level
  `response-code` other than 200, e.g. 1006) → Rejected for all claimed. Timeout, unreachable, non-200 HTTP or an unreadable
  body → Unknown for all claimed. Nothing is retried.
- **Delivery checks:** for Accepted items with a message id, first check 2 minutes after sending, then backing off
  (2 min, 10 min, 30 min, 2 h, 6 h, 12 h), stopping 26 hours after sending or once the description is final.
  Final: DeliveredToTerminal, AbsentSubscriber, DeliveryImpossible, SenderName Blacklisted. Non-final (keep checking):
  SentToNetwork, Scheduled, Unknown, no report yet. At most 200 checks per tenant per pass.
- **Storage:** new additive migration `029_sms_delivery.sql` on `dbo.sms_reminder_item`: `messageid varchar(50) NULL`,
  `delivery nvarchar(60) NULL`, `deliverytime nvarchar(30) NULL` (provider's local time text), `dlrcheckedutc datetime2 NULL`,
  `dlrchecks int NOT NULL DEFAULT 0`; app_runtime may UPDATE those columns. Index for the checker.
- **UI:** Last send list gets a "Delivery" column (description in plain words, time in EAT as the provider gives it;
  "Waiting" while checks continue, "-" when not applicable).
- Monthly automatic reminders use the same path, so they get bulk and delivery too; their automation log lines are unchanged.

## Left to the builder
Exact SQL for claiming, the test seeding of more than 10 recipients, and wording of plain-language delivery labels.
