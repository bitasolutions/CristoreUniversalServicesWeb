# Database discovery findings — 18 December 2026

Source authorized by the user: `universal` on the local default SQL Server instance, using Windows authentication. Source application data has not been changed. Evidence collection uses catalog SELECTs and a COPY_ONLY checksum backup; the backup operation adds normal backup-history metadata to msdb. The desktop repository was not executed or edited.

## Observed environment and objects

- SQL Server 2014 Enterprise, build 12.0.2000.8; database compatibility 120; SQL_Latin1_General_CP1_CI_AS collation.
- 51 user tables, 11 stored procedures, 3 views; no foreign keys or user triggers. No encrypted/null module definitions were found with the discovery identity.
- Seven SQL Agent jobs exported at server scope. Their database relevance, step commands, external integrations and operating-system tasks still require operations review. No job was modified or enabled.
- Approximately 66 MB allocated data and 12 MB allocated log at discovery.
- 2,104 customer rows and another 2,104 in customer_01; 26 estates; 8,876 monthly balance rows; 120,022 statement rows; 24,130 paidtoday rows; 20,580 mpesa_details and 131,878 mpesa_message rows. Counts describe this snapshot, not certified production completeness.
- Annual/quarterly/semiannual balances exist. Invoice header/item/history/payment tables are empty in this snapshot, so it cannot validate credit-invoice migration parity.

All five previously missing procedures were obtained: sp_FlagQuarterlyPay, sp_FlagSemiPay, sp_CustomerGetQuarterBalance, sp_CustomerGetSemiBalance and sp_PnL. Additional procedures and all three view definitions are exported too.

## Definition findings requiring reconciliation decisions

- sp_FlagSemiPay checks firsthalfpay but its first-half branch writes firsthalf, a text column, rather than firsthalfpay. The next invocation can still observe an unpaid first half. Do not repeat this behavior automatically.
- sp_FlagQuarterlyPay subtracts amounts from OpeningBal in the first, second and fourth branches, but not the third. Branches select the first zero period; there is no transaction-id uniqueness check in this procedure.
- sp_PnL truncates shared pnl data. Its expense lookup selects `@expense amount` rather than assigning `@expense = amount`, leaving expense calculation semantics suspect. Do not execute the procedure during discovery or reuse it as a concurrent report backend.
- spCreateStatement references customerdetailedstatement, which is absent from this database inventory. Stored procedure existence alone does not prove execution succeeds.
- spCreateBalances inserts rows without an existing-account/year guard. Database-level referential integrity is absent; validate orphans and duplicated business identifiers explicitly.

These are source-definition findings, not assertions that every historical row is wrong. Preserve evidence, quantify affected accounts and obtain expected results from the business owner. No historical correction or financial migration has been performed.

## Artifact handling and remaining gates

Raw schema/job/inventory exports and their manifest are under ignored `evidence/legacy`. The original COPY_ONLY backup is retained in SQL Server’s normal backup directory and contains confidential original data. It is not the anonymized deliverable. Its isolated restored snapshot is read-only.

The sanitization process creates a fresh database and bulk-copies only sanitized strings and preserved typed financial values. It removes raw message bodies, original contact/name/address text, images and usable application credentials; disables communication flags; keeps identifiers/relationships consistent through an in-memory lookup that is not exported. Retained dates and financial histories still carry residual identification risk and require custodian review before external sharing. This is a deidentified/pseudonymized discovery dataset, not a privacy certification.

Financial aggregate equality and restoration checks do not establish the business reconciliation rules. Still required: object/job/external-writer ownership review; per-account/year source precedence and duplicate/orphan analysis; business-approved billing/payment examples, currency/precision and opening sign rules; treatment of historical exceptions; representative nonempty credit-invoice evidence; operating-system schedules and provider contracts. Billing, payments and financial migration remain gated.

## Completed snapshot checks

The deidentified backup `evidence/legacy/CristoreLegacyAnonymized_20261218.bak` is 4,193,792 bytes. Its checksum backup was restored into `CristoreServicesManagement_LegacyVerify_20261218`, CHECKDB completed, and all 51 table counts and financial aggregates matched. Snapshot, sanitized target and verification restore are read-only. The 119,316 matching statement/customer links agree across all three; targeted comparisons found zero unchanged nonblank customer names and original message bodies.

Profile results: no duplicated customer accounts, estate codes, monthly account/year groups or nonblank M-Pesa transaction IDs in this snapshot; 706 statement rows have no customer, 56 monthly rows have no customer, and 3 customers have no matching estate ID. These checks do not cover every possible anomaly. Orphans were preserved, not removed or silently reassigned.

Seven exported server jobs are replication-maintenance or policy-history jobs; catalog inspection found zero job steps explicitly naming universal in the database field or command. Local Windows task filtering found no matching universal/Cristore/SQL actions. This bounded inspection does not rule out dynamic SQL, remote schedules, services or manual external writers.

## Subsequent approved application schema addition

After the original evidence capture, the user authorized deploying the new web app schema inside universal. A fresh pre-change COPY_ONLY backup was taken. Seven app tables (including the migration journal) and a runtime role were added; one secure web administrator was bootstrapped. All 51 legacy dbo table counts were unchanged, and there were zero new web estates/customers following login-only verification. The earlier discovery exports describe the original snapshot; current universal also contains this new app schema. No legacy data, procedures or scheduled jobs were changed.
