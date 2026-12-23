# Current-year billing and previous-year protection — 21 December 2026

Final owner clarification: allow normal new customers and payments in the current year; protect previous years. Do not freeze current-year membership or change registration. Annual rollover uses active regular customers present in the immediately previous year's list (2027 uses 2026). Do not substitute an older year or create zero B/F for an absent prior-year member.

Reuse canonical balance rows, closing-balance calculations, transactional generation, audit/run logs and carry-forward adjustments. Require a previous-year row for new generator rows. Current-year registrations retain their normal automatically created balance; reruns may fill missing bills without rewriting existing rows or deleting history.

Reject previous-year generation, opening/charges corrections and regular-payment reversals, together with out-of-current-year payment/month-entry writes. Preserve historical reads/prints and stored members after current customer disablement. Older unmatched receipts can settle current-year carried debt; retain original receipt dates and separate current posting dates. Use server EAT year checks even for Admin.

Read-only verification found three KijaniWaste accounts with 2025 closing balances totalling 4,100 and no 2026 row. They are excluded from direct 2027 rollover until present in the 2026 list. No automatic financial repair is performed.

The earlier membership-freeze proposal was not implemented. No snapshot table or migration 019 is needed. Do not change registration. Verify with isolated databases/test clocks, then build/type-check and hand over for owner UI retesting. Do not restart services, migrate deployed databases or change live data for verification.