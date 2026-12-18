# Database discovery and evidence handover

Status: user authorized local SQL Server/Windows authentication and identified universal. Schema/job exports and a deidentified backup have been obtained and restore-verified. See database-findings.md, validation.md and ignored evidence/legacy/manifest.json. Business reconciliation and external-writer closure remain open.

## Required evidence

| Artifact | Required contents | Verification |
|---|---|---|
| Schema export | Tables, columns/types, keys, constraints, defaults, computed columns, indexes, sequences, synonyms, procedures, views, functions and triggers; database options, collation and compatibility level | Compare object counts with restored database; identify encrypted/unavailable definitions explicitly |
| Anonymized backup | Representative relational data and financial edge cases; stable source identifiers and consistent relationships | Restore into isolation; DBCC CHECKDB; counts, orphan checks and reconciliation totals before/after anonymization |
| Scheduling inventory | Separate SQL Agent job definitions, schedules, steps, owners, enabled states, proxies and database references; Windows tasks and external writers | Confirm with database/operations owner, including absence of jobs where applicable |
| Environment manifest | SQL Server version/edition/build, OS, authentication method, TLS/certificate setup, database options, export date and responsible owner | Test actual driver connectivity and SQL Server 2014 behavior |
| Financial examples | Monthly/quarterly/semiannual/annual accounts, debit and credit openings, partial/excess payments, reversals, inactive accounts, year rollover and historical exceptions | Business owner approves expected balances and interpretation |
| Evidence manifest | File names, SHA-256 hashes, capture time, source snapshot identifier, anonymization method and limitations | Confirm every artifact belongs to the same snapshot or document timing differences |

Explicitly include sp_FlagQuarterlyPay, sp_FlagSemiPay, sp_CustomerGetQuarterBalance, sp_CustomerGetSemiBalance and sp_PnL. Do not assume source references enumerate all database objects.

## Collection sequence

1. Establish the authorized source and read-only access path with its owner. Prefer an existing backup or isolated restore. Do not launch the desktop application: its startup performs upgrades.
2. Obtain the full schema and separate server scheduling inventory. Record missing definitions and permissions rather than treating an incomplete export as complete.
3. Have the authorized database custodian back up and restore into a controlled sanitization environment. Anonymize there; never anonymize the source database.
4. Replace names, contact details, addresses, payer aliases, free text and identifying transaction references consistently. Remove credentials, tokens and sensitive integration configuration. Preserve relationships and matching characteristics needed for approved test cases.
5. Inspect free-text, job steps, module definitions and exported configuration for secrets. Do not copy server credentials/proxies as usable credentials.
6. Validate referential integrity and financial totals. If financial values must be transformed, document the transformation and validate equivalent invariants. Never claim original-value reconciliation for transformed amounts.
7. Produce a new anonymized backup, restore that artifact again in isolation and validate it. Disable outbound integrations and scheduled jobs in all test environments.
8. Hash artifacts and retain the manifest with access-controlled evidence. Keep backups, raw exports and secrets outside source control. Document the secure storage location without credentials.

## Isolation and analysis

Maintain two separate databases: the legacy evidence restore and the new application test database. Never apply application migrations to the evidence restore. Use a read-only identity for legacy analysis, a restricted runtime identity for the application, and a separate deployment identity for versioned scripts.

Compare balances, customer_statement, invoicehistory, paidtoday, invoicepayment and invoice headers/lines without counting overlapping representations as separate cash movements. Inventory duplicates, orphans, negative/null values, yearly discrepancies and trigger/job side effects. Record unresolved rules with owner and evidence; do not invent corrections.

## Financial gate

Financial import and posting remain blocked until object definitions and external writers are inventoried, source-to-target precedence is approved, representative equations reconcile, and exceptions have an agreed treatment. The foundation can use synthetic data meanwhile. The first milestone is only validated after the actual isolated database and browser flow pass acceptance.

