namespace CristoreServicesManagement.Contracts;

public sealed record LoginRequest(string Username, string Password, string? TenantCode = null);
public sealed record TenantSessionView(Guid Id, string Code, string Name);
/// <summary>Superadmin: the protected administrator (peter) after his first password change; the only account that manages companies.</summary>
public sealed record SessionView(long Id, string Username, string[] Permissions, string Role = "user", TenantSessionView? Tenant = null, bool MustChangePassword = false, bool Superadmin = false);
// Canonical desktop dbo.estate (estate_no, estate, start_no, charges). See docs/modules/M03-estates-plan.md.
public sealed record EstateInput(string Code, string Name, int StartNo, decimal Charges);
public sealed record EstateView(int Id, string Code, string Name, int StartNo, decimal Charges);
/// <summary>Original = values as last loaded; the update is rejected with 409 if the row changed since.</summary>
public sealed record EstateUpdate(EstateInput Original, EstateInput Changes);
// Canonical desktop dbo.customer. See docs/modules/M04-customers-plan.md.
// OpeningBalance is used on create only (read-only afterwards; corrections belong to M05).
public sealed record CustomerInput(string Name, string MpesaName, string Contact1, string? Contact2, string Status, DateTime AccountDate,
    string Category, int? EstateId, string? HouseNo, string? Road, int PaymentPeriod, decimal Charges, DateTime? PreviousPayDate,
    decimal OpeningBalance, bool SmsAllowed, bool WhatsAppAllowed, string FirstPaymentMonth, string? IdNo = null,
    int? FirstPaymentYear = null, string? PickupDay = null);
/// <summary>HouseCode = dbo.customer.estate_no (estate code + number); HouseNo = gate_house_no.</summary>
public sealed record CustomerView(int Id, string Account, string Name, string? MpesaName, string Contact1, string Contact2, string Status,
    DateTime AccountDate, string Category, int? EstateId, string? EstateName, string HouseCode, string HouseNo, string? Road, int? PaymentPeriod,
    decimal Charges, DateTime? PreviousPayDate, decimal CurrentBalance, bool SmsAllowed, bool WhatsAppAllowed, string FirstPaymentMonth,
    string? IdNo = null, string? SystemAccountNo = null, string? PickupDay = null);
public sealed record CustomerUpdate(CustomerInput Original, CustomerInput Changes);
/// <summary>Quick fix from the SMS screen: tel (validated), name (blank keeps it) and an ID number only when the company requires one and none is stored.</summary>
public sealed record CustomerContactUpdate(string? OriginalContact1, string? Contact1, string? Name, string? IdNo);
/// <summary>The account the user saw, so a stale screen cannot delete a different customer.</summary>
public sealed record CustomerDeleteInput(string? Account);
public sealed record CustomerPage(IReadOnlyList<CustomerView> Items, int Total);
/// <summary>NextAccount is indicative only; the server assigns the real account at save.</summary>
public sealed record CustomerDefaults(string NextAccount, DateTime Today, string FirstPaymentMonth);
/// <summary>Whether another customer already uses a tel number as tel or second tel (owner rule: refused on save).</summary>
public sealed record PhoneCheck(bool InUse, string? Account, string? Name);

// M05 opening balances: one canonical dbo.balance year row (Id = idbalance). See docs/modules/M05-opening-balances-plan.md.
// Paid = sum of the twelve month columns (amounts paid per month). Statement* describe the OB/{account} line, if any.
public sealed record BalanceRowView(int Id, string Account, string? Name, string? HouseCode, int? EstateId, string? EstateName, int Year,
    decimal Charges, decimal Bf, decimal OpeningBalance, decimal CBalance, decimal Paid, decimal? CustomerCharges,
    decimal? StatementAmount = null, int? StatementYear = null, int? FirstYear = null, int? LastYear = null);
public sealed record BalancePage(IReadOnlyList<BalanceRowView> Items, int Total);
/// <summary>Values as last loaded; a correction is rejected with 409 if the row changed since.</summary>
public sealed record BalanceSnapshot(decimal Charges, decimal Bf, decimal OpeningBalance, decimal CBalance, decimal Paid);
public sealed record OpeningBalanceChange(BalanceSnapshot Original, decimal? Annual, decimal? Bf, decimal Charges, string Reason);
public sealed record BalanceChargesChange(BalanceSnapshot Original, decimal Charges, string Reason);

// M06 tenant settings: canonical dbo.company_details and dbo.tblsmssettings (one row each). Secrets are write-only:
// views carry only *Set flags; inputs carry New* values (null or empty = keep the stored secret). Version = opaque stale-check token.
public sealed record CompanySettingsView(int Id, string Name, string Address, string Contact, string Email, string Footer1, string Footer2, string Lnm,
    bool SendPaymentReceipt, bool AutoClear, bool EnableWhatsApp, bool MpesaApi, string ServerUrl, bool UseWhatApi, string WhatApiBaseUrl,
    bool WhatApiKeySet, string InstanceName, string SenderNo, bool CurrentMonthAsStartMonth, bool UseSmsGatewayApp, bool HasLogo, string Version,
    bool ManualMatchReceipt = false);
/// <summary>LogoBase64: a new PNG/JPEG/BMP logo (max 1 MB), or null to keep the stored logo. Required when no company row exists yet.</summary>
public sealed record CompanySettingsInput(string Name, string Address, string Contact, string? Email, string? Footer1, string? Footer2, string? Lnm,
    bool SendPaymentReceipt, bool AutoClear, bool EnableWhatsApp, bool MpesaApi, string? ServerUrl, bool UseWhatApi, string? WhatApiBaseUrl,
    string? NewWhatApiKey, string? InstanceName, string? SenderNo, bool CurrentMonthAsStartMonth, bool UseSmsGatewayApp, string? LogoBase64 = null,
    bool? ManualMatchReceipt = null);
public sealed record CompanySettingsUpdate(string? Version, CompanySettingsInput Changes);
/// <summary>ApiKeyEditable is false until the desktop-compatible cipher is configured on the server.</summary>
public sealed record SmsSettingsView(int Id, string ComNo, int? Baud, int? GsmTimeOut, string ApiAddress, bool ApiKeySet, bool ApiKeyEditable,
    string SenderId, string PartnerId, int? Mode, int? Pin, string WhatsApp, string Version);
public sealed record SmsSettingsInput(string? ComNo, int? Baud, int? GsmTimeOut, string? ApiAddress, string? NewApiKey, string? SenderId,
    string? PartnerId, int? Mode, int? Pin, string? WhatsApp);
public sealed record SmsSettingsUpdate(string? Version, SmsSettingsInput Changes);
/// <summary>M10 desktop MpesaApiSettings (dbo.tblMpesaApiAuth). Consumer key/secret and initiator password are write-only: only "set" flags are returned.</summary>
public sealed record MpesaApiSettingsView(int Id, string Shortcode, string HoCode, string Initiator, string BaseUrl, bool KeySet, bool SecretSet,
    bool SecuritySet, string Version);
/// <summary>New* secrets: null or empty keeps the stored value; required when none is stored. BaseUrl empty keeps the stored/default address.</summary>
public sealed record MpesaApiSettingsInput(string? Shortcode, string? HoCode, string? Initiator, string? BaseUrl, string? NewKey, string? NewSecret,
    string? NewSecurity);
public sealed record MpesaApiSettingsUpdate(string? Version, MpesaApiSettingsInput Changes);

/// <summary>M08 desktop SmsTemplate (dbo.TblSms). Placeholders: the tokens the message uses, derived from the text on save.</summary>
/// <summary>M09 desktop ProcessedMpesa (dbo.mpesa_details). Matched = status 1 (posted to the customer's statement). FromApi/BillRef (M22): received
/// through a payment link or pull, and the account the customer typed.</summary>
public sealed record MpesaPaymentView(int Id, string TransactionNumber, string? CustomerName, DateTime? EntryDate, string? TransactionDate,
    string? TransactionTime, string? Tel, decimal? Amount, bool Matched, int MatchRevision = 0, bool FromApi = false, string? BillRef = null);
public sealed record MpesaPaymentPage(IReadOnlyList<MpesaPaymentView> Items, int Total, decimal TotalAmount);
public sealed record MpesaPaymentQuery(DateTime? From, DateTime? To, string? Search, bool UnmatchedOnly);
/// <summary>Owner decision (19 Dec 2026): only unmatched payments can be deleted; a reason is required and audited.</summary>
public sealed record MpesaDeleteRequest(string? Reason);
/// <summary>M14 source code/amount are stale checks only; posting uses the locked receipt's authoritative values.</summary>
public sealed record MpesaMatchInput(string Account, int Year, int Month, DateTime Date, string ExpectedTransactionNumber, decimal ExpectedAmount, int ExpectedMatchRevision);
public sealed record MpesaMatchCandidate(string Account, string Name, string? Contact, string? EstateName, string HouseNo, string Status,
    decimal Charges, int? Year, decimal? Balance, string MatchReason);
/// <summary>M09 desktop MpesaFullMessages (dbo.mpesa_message): the raw M-Pesa SMS received.</summary>
public sealed record MpesaMessageView(int Id, DateTime? Date, string? Message, long? Used);
public sealed record MpesaMessagePage(IReadOnlyList<MpesaMessageView> Items, int Total);

/// <summary>Desktop SmsSettings test send: fixed text "This is Test Message" to one number through the tenant's SMS API.</summary>
public sealed record SmsTestRequest(string? Tel);
public sealed record SmsTestResult(bool Sent, string Mobile, string Description);
/// <summary>Desktop "SMS Balance" in the top bar. Credit is null when the provider is not set up or did not answer 200 (shown nothing).</summary>
public sealed record SmsBalanceView(decimal? Credit);

public sealed record MessageTemplateView(int Id, string Title, string Template, IReadOnlyList<string> Placeholders, string Version);
public sealed record MessageTemplatePage(IReadOnlyList<MessageTemplateView> Items, int Total);
public sealed record MessageTemplateInput(string? Title, string? Template);
public sealed record MessageTemplateUpdate(string? Version, MessageTemplateInput Changes);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
// M07 roles (default permissions) and web users. Effective permissions = role defaults + individual extras; Admin = everything.
public sealed record RoleView(int Id, string Code, string Name, bool IsAdmin, bool IsBuiltIn, IReadOnlyList<string> Permissions, int Users, string Version);
public sealed record RoleInput(string? Name, IReadOnlyList<string>? Permissions);
public sealed record RoleUpdate(string? Version, RoleInput Changes);
public sealed record RoleDelete(string? Version);
/// <summary>Editable: the signed-in manager may change this account (never their own, never the protected administrator).</summary>
public sealed record UserAccountView(long Id, string Username, string Role, string RoleName, bool Enabled, bool MustChangePassword, bool Locked,
    IReadOnlyList<string> ExtraPermissions, IReadOnlyList<string> Permissions, bool Self, bool Editable, string Version);
public sealed record UserCreate(string? Username, string? Role, string? Password, IReadOnlyList<string>? ExtraPermissions);
public sealed record UserChanges(string? Role, bool Enabled, IReadOnlyList<string>? ExtraPermissions);
public sealed record UserUpdate(string? Version, UserChanges Changes);
public sealed record UserPasswordReset(string? Version, string? Password);

// M11 expenses, suppliers, services, payables and receivables. Desktop tables: dbo.expenses_category, dbo.monthly_expense,
// dbo.service; new: dbo.supplier, dbo.expense_payment. See docs/modules/M11-expenses-payables-plan.md.
public sealed record NamedItemView(int Id, string Name, string Version);
public sealed record NamedItemInput(string? Name);
public sealed record NamedItemUpdate(string? Version, NamedItemInput Changes);
public sealed record ServiceView(int Id, string Name, decimal Charges, string Version);
public sealed record ServiceInput(string? Name, decimal Charges);
public sealed record ServiceUpdate(string? Version, ServiceInput Changes);
public sealed record SupplierView(int Id, string Name, string? Phone, string? Notes, bool Active, decimal Owed, string Version);
public sealed record SupplierInput(string? Name, string? Phone, string? Notes, bool Active = true);
public sealed record SupplierUpdate(string? Version, SupplierInput Changes);
/// <summary>PayLater = a bill (onaccount): paid later with payments. Otherwise paid when entered with PaymentMode.</summary>
public sealed record ExpenseInput(int TypeId, decimal Amount, DateTime Date, string? Memo, int? SupplierId, bool PayLater, DateTime? DueDate,
    string? PaymentMode, string? Reference, int? AccountId = null);
public sealed record ExpenseUpdate(string? Version, ExpenseInput Changes);
public sealed record ExpensePaymentView(int Id, decimal Amount, DateTime Date, string PaymentMode, string? Reference, string Username, string? AccountName = null);
public sealed record ExpenseView(int Id, int? TypeId, string? TypeName, decimal Amount, DateTime Date, string? Memo, int? SupplierId, string? SupplierName,
    bool PayLater, DateTime? DueDate, string? PaymentMode, string? Reference, decimal Paid, decimal Balance, string Status, string Username,
    IReadOnlyList<ExpensePaymentView> Payments, string Version, string? AccountName = null);
public sealed record ExpensePage(IReadOnlyList<ExpenseView> Items, int Total, decimal TotalAmount, decimal TotalBalance);
/// <summary>M12: AccountId is the bank account for Bank transfer; Cash and M-Pesa use Petty cash and Mobile money.</summary>
public sealed record ExpensePaymentInput(string? Version, decimal Amount, DateTime Date, string? PaymentMode, string? Reference, int? AccountId = null);
public sealed record PayableSupplierView(int? SupplierId, string SupplierName, int Bills, decimal Balance, decimal Overdue);
public sealed record PayablesView(IReadOnlyList<PayableSupplierView> Suppliers, IReadOnlyList<ExpenseView> Bills, decimal Total, decimal Overdue);

// M12 money accounts (owner decision 19 December 2026): Petty cash and Mobile money are seeded; users add bank accounts.
// New tables only (dbo.money_account, dbo.money_movement); the unused desktop dbo.accounts is not touched.
public sealed record MoneyAccountView(int Id, string Name, string Kind, string? BankName, string? AccountNumber, decimal OpeningBalance, DateTime OpeningDate,
    bool Active, decimal Balance, string Version);
public sealed record MoneyAccountInput(string? Name, string? BankName, string? AccountNumber, decimal OpeningBalance, DateTime OpeningDate, bool Active);
public sealed record MoneyAccountUpdate(string? Version, MoneyAccountInput Changes);
/// <summary>Balance is the running balance after this movement.</summary>
public sealed record MoneyMovementView(int Id, DateTime Date, string Description, decimal In, decimal Out, decimal Balance, string SourceKind, int SourceId, string Username);
/// <summary>Movements newest first.</summary>
public sealed record MoneyMovementPage(IReadOnlyList<MoneyMovementView> Items, int Total, decimal OpeningBalance, decimal Balance);

// M12 invoices for credit customers (new dbo.sales_invoice / dbo.sales_invoice_line; desktop invoice tables are not used).
public sealed record CreditCustomerView(int Id, string Account, string Name, string? Contact, string? EstateName, string HouseNo, decimal InvoiceBalance);
public sealed record InvoiceLineInput(int? ServiceId, string? Description, decimal Quantity, decimal UnitPrice);
/// <summary>DueDate null = invoice date + 30 days.</summary>
public sealed record InvoiceInput(int CustomerId, DateTime Date, DateTime? DueDate, string? Notes, IReadOnlyList<InvoiceLineInput>? Lines);
public sealed record InvoiceLineView(int Id, int? ServiceId, string Description, decimal Quantity, decimal UnitPrice, decimal Total);
public sealed record InvoicePaymentView(int ReceiptId, string ReceiptNumber, DateTime Date, decimal Amount, string Mode, bool Reversed);
/// <summary>Status: Unpaid, Part paid, Paid, Overdue or Cancelled. Paid counts payments that were not reversed. List rows carry no lines or payments.</summary>
public sealed record InvoiceView(int Id, string Number, int CustomerId, string CustomerAccount, string CustomerName, DateTime Date, DateTime DueDate, string? Notes,
    decimal Total, decimal Paid, decimal Balance, string Status, string Username, string? CancelReason, IReadOnlyList<InvoiceLineView> Lines,
    IReadOnlyList<InvoicePaymentView> Payments, string Version);
public sealed record InvoicePage(IReadOnlyList<InvoiceView> Items, int Total, decimal TotalAmount, decimal TotalBalance);
public sealed record InvoiceCancelInput(string? Version, string? Reason);
/// <summary>The company masthead for printed documents (dbo.company_details), so printing needs no settings permission.</summary>
public sealed record PrintHeader(string Name, string Address, string Contact, string Email, string Footer1, string Footer2);
public sealed record InvoicePrintView(PrintHeader Company, InvoiceView Invoice, string? CustomerContact, string? EstateName, string HouseNo);

// M12 payments received against invoices (dbo.customer_receipt + allocations). Modes: Cash, M-Pesa, Bank transfer.
public sealed record ReceiptAllocationInput(int InvoiceId, decimal Amount);
/// <summary>Allocations null = applied to the customer's open invoices oldest first. AccountId is the bank account for Bank transfer.</summary>
public sealed record ReceiptInput(int CustomerId, DateTime Date, decimal Amount, string? Mode, int? AccountId, string? Reference, string? Notes,
    IReadOnlyList<ReceiptAllocationInput>? Allocations);
public sealed record ReceiptAllocationView(int InvoiceId, string InvoiceNumber, decimal Amount);
public sealed record ReceiptView(int Id, string Number, int CustomerId, string CustomerAccount, string CustomerName, DateTime Date, decimal Amount, string Mode,
    int AccountId, string AccountName, string? Reference, string? Notes, string Username, bool Reversed, string? ReverseReason,
    IReadOnlyList<ReceiptAllocationView> Allocations, string Version);
public sealed record ReceiptPage(IReadOnlyList<ReceiptView> Items, int Total, decimal TotalAmount);
public sealed record ReceiptReverseInput(string? Version, string? Reason);
public sealed record ReceiptPrintView(PrintHeader Company, ReceiptView Receipt);
/// <summary>M12 receivables: customers' unpaid invoice balances (owner: invoices only, not regular service balances).</summary>
public sealed record ReceivableView(int CustomerId, string Account, string Name, string? Contact, string? EstateName, string HouseNo, int Invoices,
    decimal Balance, decimal Overdue, DateTime OldestDate);
public sealed record ReceivablePage(IReadOnlyList<ReceivableView> Items, int Total, decimal TotalBalance, decimal TotalOverdue);

/// <summary>M13 billing preview: one line per regular customer the year still needs (a new row, or missing bill lines on an existing row).</summary>
public sealed record BillingPreviewLine(string Account, string Name, string? EstateName, string HouseNo, decimal Charges, int StartingMonth,
    decimal? PreviousBf, decimal? PreviousReceived, decimal NewBf, int BillLines, string[] Flags);
public sealed record BillingPreview(int Year, IReadOnlyList<BillingPreviewLine> Items, int Total, int Customers, int BillLines, decimal TotalBf,
    IReadOnlyDictionary<string, int> FlagCounts, int ToInactivate = 0);
/// <summary>ExcludeUnpaid: customers with no payment in 12 months who owe get no row and are set InActive (M32).</summary>
public sealed record BillingRunInput(int Year, bool ExcludeUnpaid = false);
public sealed record BillingRunView(int Id, int Year, string Username, DateTime RecordedUtc, int Customers, int RowsCreated, int BillLines, decimal TotalBf, int Inactivated = 0);
/// <summary>M32: a customer a run set InActive, and when and by whom they were reactivated.</summary>
public sealed record BillingRunInactiveLine(int? CustomerId, string Account, string Name, decimal NewBf, string Status, DateTime? ReactivatedUtc, string? ReactivatedBy);
public sealed record BillingRunInactivePage(IReadOnlyList<BillingRunInactiveLine> Items, int Total);
/// <summary>M32: the customer is Active again; YearsAdded are the billing years whose row and bills were added.</summary>
public sealed record CustomerReactivation(int CustomerId, string Account, IReadOnlyList<int> YearsAdded);
public sealed record BillingRunList(IReadOnlyList<BillingRunView> Items, int Total);
public sealed record BillingRunLineView(string Account, string Name, int BalanceId, bool RowCreated, int BillLines, int StartingMonth,
    decimal? PreviousCharges, decimal? PreviousBf, decimal? PreviousReceived, decimal NewBf, string Flags);
public sealed record BillingRunPage(BillingRunView Run, IReadOnlyList<BillingRunLineView> Items, int Total);

/// <summary>One desktop balance row month by month (GeneralList). Months[0] is January. A payment is a lump sum in the month it is for,
/// so a month is judged by the running balance: States[i] is "none" (before StartingMonth), "skipped" (due, nothing in it and still
/// owing then), "short" (due, paid below the charge and still owing then), "covered" (nothing in it but paid ahead), "paid", or
/// "future" (not due yet, nothing in it). Gaps counts skipped months, Short counts short ones. A month is due up to UpToMonth.</summary>
public sealed record BillingMonthlyRow(int RowId, string Account, string Name, string? Contact, string? HouseNo, string? EstateName, decimal Charges,
    decimal Bf, int StartingMonth, IReadOnlyList<decimal> Months, decimal Paid, decimal Balance, int Gaps, int Short, IReadOnlyList<string> States,
    int PaymentPeriod);
/// <summary>UpToMonth: 12 for a closed year, this month for the current year, 0 for a future year.</summary>
public sealed record BillingMonthlyPage(int Year, int UpToMonth, IReadOnlyList<BillingMonthlyRow> Items, int Total, IReadOnlyList<decimal> MonthTotals, int CustomersWithGaps);
/// <summary>balance: "owing" (balance above zero), "clear" (zero or credit) or null. period: the customer's payment period (1, 3, 6, 12) or null.</summary>
public sealed record BillingMonthlyQuery(int Year, int? EstateId, string? Search, bool GapsOnly, string? Balance, int? Period, int Skip, int Take, bool All = false);
/// <summary>M13 regular customer for receiving payments: the latest balance row's year and its balance now.</summary>
public sealed record RegularCustomerView(string Account, string Name, string? Contact, string? EstateName, string HouseNo, string Status, decimal Charges,
    int? Year, decimal? Balance);
/// <summary>A generated year of a customer: Open lists the billed months (StartingMonth to December) with nothing paid yet.</summary>
public sealed record RegularOpenMonths(int Year, int StartingMonth, decimal Charges, IReadOnlyList<decimal> Months, IReadOnlyList<int> Open);
/// <summary>Year must be the current EAT business year; Date must be in that year. Month is a billed month with nothing paid; the amount is one lump sum.</summary>
public sealed record RegularPaymentInput(string? Account, DateTime Date, decimal Amount, string? Mode, int? AccountId, string? Reference, string? Notes,
    int? Year = null, int? Month = null);
/// <summary>One value a payment or its reversal changed. Column "(new row)" means a row was added; After is then its amount.</summary>
public sealed record PaymentEffectView(bool Reversal, string Table, int RowId, string Column, decimal? Before, decimal? After);
/// <summary>Year and Month: the month the payment is for.</summary>
public sealed record RegularPaymentView(int Id, string Number, string Account, string Name, DateTime Date, int Year, int Month, decimal Amount, string Mode,
    string AccountName, string? Reference, string? Notes, string Username, DateTime RecordedUtc, bool Reversed, string? ReverseReason, string? ReversedBy,
    IReadOnlyList<PaymentEffectView> Effects, ReceiptNotice? Receipt = null);
/// <summary>What happened to the receipt SMS of a payment matched by hand: Sending (to Phone, 07 form) or not sent (Reason). Null when receipts are off.</summary>
public sealed record ReceiptNotice(bool Sending, string? Phone, string? Reason);
public sealed record RegularPaymentPage(IReadOnlyList<RegularPaymentView> Items, int Total, decimal TotalAmount);
public sealed record RegularPaymentReverseInput(string? Reason);
/// <summary>Set one month of a balance row to Amount. Expected is the amount the user saw (a different current amount is a conflict).
/// The difference is income (rise) or a correction (drop) in the money account of Mode on Date.</summary>
public sealed record RegularMonthEditInput(decimal Expected, decimal Amount, DateTime Date, string? Mode, int? AccountId, string? Reference, string? Reason);
public sealed record RegularMonthEditView(int Id, string Number, string Account, string Name, int Year, int Month, decimal Before, decimal After,
    DateTime Date, string Mode, string AccountName, string? Reference, string Reason, string Username, DateTime RecordedUtc, IReadOnlyList<PaymentEffectView> Effects);
/// <summary>A payment (Kind "Payment") or a month edit (Kind "Edit"). Amount: the payment, or After - Before for an edit.</summary>
public sealed record PaymentEntryView(string Kind, int Id, string Number, DateTime Date, DateTime RecordedUtc, string Account, string Name, int Year, int Month,
    decimal Amount, decimal? Before, decimal? After, string Mode, string AccountName, string? Reference, string? Note, string Username, bool Reversed);
public sealed record ModeTotal(string Mode, int Count, decimal Amount);
/// <summary>TotalAmount and ByMode leave reversed payments out.</summary>
public sealed record PaymentEntryPage(IReadOnlyList<PaymentEntryView> Items, int Total, decimal TotalAmount, IReadOnlyList<ModeTotal> ByMode);

/// <summary>M13 income: money received into the money accounts (regular payments and invoice payments, net of reversals).</summary>
public sealed record IncomeLineView(int Id, DateTime Date, string AccountName, string Source, int SourceId, string Description, decimal Amount, string Username);
public sealed record IncomeAccountTotal(string AccountName, decimal Amount);
public sealed record IncomePage(IReadOnlyList<IncomeLineView> Items, int Total, decimal TotalAmount, IReadOnlyList<IncomeAccountTotal> ByAccount);
/// <summary>M27 Profit & Loss line: an income source or an expense type with its total for the dates.</summary>
public sealed record ProfitLossLine(string Label, decimal Amount);
/// <summary>M27 Profit & Loss: income = money received (as the Income screen), expenses by expense date and type, profit = income - expenses.</summary>
public sealed record ProfitLossReport(DateTime From, DateTime To, IReadOnlyList<ProfitLossLine> Income, decimal TotalIncome,
    IReadOnlyList<ProfitLossLine> Expenses, decimal TotalExpenses, decimal Profit);

// M15: saved canonical statement entries only; totals do not synthesize annual B/F.
public sealed record CustomerStatementLine(int Id, string Number, DateTime Date, DateTime? EntryDate, decimal Amount, decimal Paid,
    string? Memo, string? Comment, bool Opening, string? ReceiptDate, int ReceiptMatches);
public sealed record CustomerStatementPage(string Account, string Name, string? EstateName, string? HouseNo, int Year,
    IReadOnlyList<CustomerStatementLine> Items, int Total, decimal TotalAmount, decimal TotalPaid);
public sealed record EstateStatementPage(int EstateId, string EstateName, int Year, IReadOnlyList<CustomerStatementPage> Items,
    int Total, int TotalEntries, decimal TotalAmount, decimal TotalPaid, bool Complete);

public sealed record BillingDebtQuery(int Year, int? EstateId, string? Search, string? Balance, int? Period,
    int Skip, int Take, bool All = false, string? Sort = null, bool Descending = false, bool GroupByEstate = false);
public sealed record BillingDebtRow(int RowId, string Account, string Name, string? Contact, string? HouseNo, string? EstateName,
    int PaymentPeriod, int StartingMonth, decimal Charges, decimal Bf, decimal Paid, decimal Balance);
public sealed record BillingDebtPage(int Year, int UpToMonth, DateTime AsOf, int? EstateId, string? EstateName, string Search, string BalanceFilter,
    int? PaymentPeriod, IReadOnlyList<BillingDebtRow> Items, int Total, decimal TotalBf, decimal TotalPaid, decimal TotalBalance,
    decimal TotalOwing, decimal TotalCredit, bool Complete);
/// <summary>M20 Collections by date: every dbo.paidtoday row (desktop and web, reversals negative) whose entry date is in the range.</summary>
public sealed record CollectionsQuery(DateTime From, DateTime To, int? EstateId, string? Search, string? Mode, int Skip, int Take, bool All = false);
public sealed record CollectionRow(int Id, DateTime EntryDate, DateTime Date, string? Account, string? Name, string? EstateName, string? PaidMonth,
    string Mode, string? Reference, string? MpesaDate, decimal Amount, string Username);
public sealed record CollectionDay(DateTime Date, int Count, decimal Amount);
public sealed record CollectionMode(string Mode, int Count, decimal Amount);
public sealed record CollectionsPage(DateTime From, DateTime To, int? EstateId, string? EstateName, string Search, string? Mode,
    IReadOnlyList<CollectionRow> Items, int Total, decimal TotalAmount, IReadOnlyList<CollectionDay> ByDay, IReadOnlyList<CollectionMode> ByMode, bool Complete);
