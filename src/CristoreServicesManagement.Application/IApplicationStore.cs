using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Application;

public static class Permissions
{
    public static readonly string[] All = ["estates.read", "estates.write", "customers.read", "customers.write", "opening-balances.read", "opening-balances.write", "settings.read", "settings.write", "messages.read", "messages.write", "messages.send", "mpesa.read", "mpesa.delete", "users.manage", "expenses.read", "expenses.write", "expenses.pay", "services.read", "services.write", "invoices.read", "invoices.write", "payments.receive", "accounts.read", "accounts.write", "billing.read", "billing.generate", "billing.payments", "billing.reverse", "billing.edit"];
}

public sealed class ConcurrencyConflictException(string message) : Exception(message);
/// <summary>The caller is signed in and holds the endpoint permission but may not make this particular change (HTTP 403).</summary>
public sealed class ForbiddenOperationException(string message) : Exception(message);
public sealed record Actor(long Id, string CorrelationId);
public sealed record UserRecord(long Id, string Username, string PasswordHash, bool Enabled, int FailedAttempts, DateTime? LockedUntilUtc, string SecurityStamp, string RoleName = "user", bool MustChangePassword = false, bool IsProtectedAdministrator = false);
public interface IApplicationStore
{
    Task<UserRecord?> FindUser(string username, CancellationToken ct);
    Task<SessionView?> GetSession(long userId, string securityStamp, CancellationToken ct);
    Task<bool> RecordLogin(UserRecord user, bool success, string correlationId, CancellationToken ct);
    Task<bool> ChangeOwnPassword(UserRecord user, string newHash, string newStamp, Actor actor, CancellationToken ct);
    Task AuditLogout(Actor actor, CancellationToken ct);
    Task<IReadOnlyList<EstateView>> Estates(CancellationToken ct);
    Task<EstateView?> Estate(int id, CancellationToken ct);
    Task<EstateView> CreateEstate(EstateInput input, Actor actor, CancellationToken ct);
    /// <returns>null when the estate does not exist; throws ConcurrencyConflictException when it changed since loaded.</returns>
    Task<EstateView?> UpdateEstate(int id, EstateUpdate update, Actor actor, CancellationToken ct);
}

/// <summary>M04 customers on canonical dbo.customer (desktop Customer/CustomerList/CustomerService port).</summary>
public interface ICustomerStore
{
    /// <summary>Sorted by estate, house no., house code. houseNo is a prefix filter on gate_house_no.</summary>
    Task<CustomerPage> Customers(string? search, string? status, int? estateId, string? houseNo, int skip, int take, CancellationToken ct, string? sort = null, bool descending = false, bool groupByEstate = false, string? pickupDay = null);
    Task<PhoneCheck> PhoneInUse(string? number, int? exceptId, CancellationToken ct);
    /// <summary>M28: shared, entered-twice and not-in-07-form numbers.</summary>
    Task<IReadOnlyList<PhoneIssue>> PhoneIssues(CancellationToken ct);
    /// <summary>M28 admin: converts readable numbers to 07 form when the 07 form is free; one transaction per customer.</summary>
    Task<PhoneConvertResult> ConvertPhones(Actor actor, CancellationToken ct);
    Task<CustomerView?> Customer(int id, CancellationToken ct);
    Task<CustomerDefaults> Defaults(CancellationToken ct);
    /// <summary>Desktop parity: customer + account/house numbering + OB statement line + (Cash, Monthly) balance row, in one transaction.</summary>
    Task<CustomerView> Create(CustomerInput input, Actor actor, CancellationToken ct);
    /// <returns>null when not found; throws ConcurrencyConflictException when changed since loaded.</returns>
    Task<CustomerView?> Update(int id, CustomerUpdate update, Actor actor, CancellationToken ct);
    /// <summary>Changes only name / tel / a missing required ID number; checks only those. null when not found; 409 when the tel changed since loaded.</summary>
    Task<CustomerView?> UpdateContact(int id, CustomerContactUpdate update, Actor actor, CancellationToken ct);
    /// <summary>Deletes a customer with no payment history (with its billing rows and unpaid statement lines). false when not found; 409 when the account no longer matches.</summary>
    Task<bool> Delete(int id, CustomerDeleteInput input, Actor actor, CancellationToken ct);
}

/// <summary>M05 opening balances on canonical dbo.balance (desktop GeneralList + CustomerOpeningBalance port), one year row at a time.</summary>
public interface IOpeningBalanceStore
{
    Task<IReadOnlyList<int>> Years(CancellationToken ct);
    Task<BalancePage> Rows(int year, string? search, int? estateId, int skip, int take, CancellationToken ct);
    Task<BalanceRowView?> Row(int id, CancellationToken ct);
    /// <returns>null when not found; throws ConcurrencyConflictException when changed since loaded.</returns>
    Task<BalanceRowView?> ChangeOpening(int id, OpeningBalanceChange change, Actor actor, CancellationToken ct);
    /// <returns>null when not found; throws ConcurrencyConflictException when changed since loaded.</returns>
    Task<BalanceRowView?> ChangeCharges(int id, BalanceChargesChange change, Actor actor, CancellationToken ct);
}

/// <summary>M06 tenant settings (desktop CompanyDetail + SmsSettings port). Stale saves throw ConcurrencyConflictException.</summary>
public interface ISettingsStore
{
    Task<CompanySettingsView?> Company(CancellationToken ct);
    /// <returns>null when no logo is stored.</returns>
    Task<byte[]?> Logo(CancellationToken ct);
    Task<CompanySettingsView> SaveCompany(CompanySettingsUpdate update, Actor actor, CancellationToken ct);
    Task<SmsSettingsView?> Sms(CancellationToken ct);
    Task<SmsSettingsView> SaveSms(SmsSettingsUpdate update, Actor actor, CancellationToken ct);
    Task<MpesaApiSettingsView?> MpesaApi(CancellationToken ct);
    Task<MpesaApiSettingsView> SaveMpesaApi(MpesaApiSettingsUpdate update, Actor actor, CancellationToken ct);
}

/// <summary>The signed-in user manager: Admin, or a holder of users.manage limited to the permissions they hold themselves.</summary>
public sealed record UserManager(Actor Actor, bool IsAdmin, IReadOnlySet<string> Permissions);

/// <summary>M07 roles with default permissions and web user accounts (app schema).</summary>
public interface IAccessStore
{
    Task<IReadOnlyList<RoleView>> Roles(CancellationToken ct);
    Task<RoleView?> Role(int id, CancellationToken ct);
    Task<RoleView> CreateRole(RoleInput input, Actor actor, CancellationToken ct);
    /// <returns>null when the role does not exist.</returns>
    Task<RoleView?> UpdateRole(int id, RoleUpdate update, Actor actor, CancellationToken ct);
    /// <returns>false when the role does not exist.</returns>
    Task<bool> DeleteRole(int id, RoleDelete request, Actor actor, CancellationToken ct);
    Task<IReadOnlyList<UserAccountView>> Users(UserManager manager, CancellationToken ct);
    Task<UserAccountView?> User(long id, UserManager manager, CancellationToken ct);
    /// <param name="passwordHash">Hash of the already validated temporary password.</param>
    Task<UserAccountView> CreateUser(UserCreate input, string passwordHash, UserManager manager, CancellationToken ct);
    /// <returns>null when the account does not exist or is hidden from the manager.</returns>
    Task<UserAccountView?> UpdateUser(long id, UserUpdate update, UserManager manager, CancellationToken ct);
    /// <returns>null when the account does not exist or is hidden from the manager.</returns>
    Task<UserAccountView?> ResetPassword(long id, string? version, string passwordHash, UserManager manager, CancellationToken ct);
}

/// <summary>M08 message templates on canonical dbo.TblSms (type Sms).</summary>
public interface IMessageTemplateStore
{
    Task<MessageTemplatePage> Templates(string? search, int skip, int take, CancellationToken ct);
    Task<MessageTemplateView?> Template(int id, CancellationToken ct);
    Task<MessageTemplateView> Create(MessageTemplateInput input, Actor actor, CancellationToken ct);
    /// <returns>null when the template does not exist.</returns>
    Task<MessageTemplateView?> Update(int id, MessageTemplateUpdate update, Actor actor, CancellationToken ct);
}

/// <summary>M09 M-Pesa payments and raw messages (canonical dbo.mpesa_details / mpesa_message).</summary>
public interface IMpesaStore
{
    Task<MpesaPaymentPage> Payments(MpesaPaymentQuery query, int skip, int take, CancellationToken ct);
    /// <summary>All rows of the filter for the Excel export (capped).</summary>
    Task<IReadOnlyList<MpesaPaymentView>> PaymentsForExport(MpesaPaymentQuery query, CancellationToken ct);
    /// <returns>false when the payment does not exist.</returns>
    Task<bool> DeletePayment(int id, MpesaDeleteRequest request, Actor actor, CancellationToken ct);
    Task<MpesaMessagePage> Messages(DateTime? day, string? search, int skip, int take, CancellationToken ct);
}

/// <summary>Sends the desktop SMS settings test message through the tenant's SMS API (live external call).</summary>
public interface ISmsTestSender
{
    Task<SmsTestResult> SendTest(SmsTestRequest request, Actor actor, CancellationToken ct);
}

/// <summary>Desktop-compatible protection of the SMS API key (desktop AesEncryptionService). Keys come from server secrets only.</summary>
public interface IDesktopSecretProtector
{
    bool Configured { get; }
    string Protect(string plainText);
    /// <summary>Server-side only, for calling the SMS API (desktop CommunicationService.SendMessage). Never returned to a client or logged.</summary>
    string Unprotect(string cipherText);
}

/// <summary>M12 money accounts. Cash and M-Pesa use the seeded Petty cash and Mobile money accounts; users add bank accounts. No deletes.</summary>
public interface IMoneyStore
{
    Task<IReadOnlyList<MoneyAccountView>> Accounts(CancellationToken ct);
    Task<MoneyAccountView?> Account(int id, CancellationToken ct);
    Task<MoneyAccountView> CreateBankAccount(MoneyAccountInput input, Actor actor, CancellationToken ct);
    Task<MoneyAccountView?> UpdateAccount(int id, MoneyAccountUpdate update, Actor actor, CancellationToken ct);
    Task<MoneyMovementPage?> Movements(int id, int skip, int take, CancellationToken ct);
    /// <summary>M13 income between two dates (inclusive); source: null, "regular" or "invoice". Newest first.</summary>
    Task<IncomePage> Income(DateTime from, DateTime to, int? accountId, string? source, int skip, int take, CancellationToken ct);
    Task<ProfitLossReport> ProfitLoss(DateTime from, DateTime to, CancellationToken ct);
}

/// <summary>M12 invoices for credit customers, payments received against them and invoice receivables. No deletes: invoices are cancelled, payments reversed.</summary>
public interface IInvoiceStore
{
    Task<IReadOnlyList<CreditCustomerView>> CreditCustomers(string? search, CancellationToken ct);
    /// <summary>status: all, unpaid (unpaid, part paid or overdue), paid, overdue, cancelled. Dates are inclusive.</summary>
    Task<InvoicePage> Invoices(string? search, string? status, int? customerId, DateTime? from, DateTime? to, int skip, int take, CancellationToken ct);
    Task<InvoiceView?> Invoice(int id, CancellationToken ct);
    Task<InvoiceView> CreateInvoice(InvoiceInput input, Actor actor, CancellationToken ct);
    Task<InvoiceView?> CancelInvoice(int id, InvoiceCancelInput input, Actor actor, CancellationToken ct);
    Task<InvoicePrintView?> InvoicePrint(int id, CancellationToken ct);
    Task<ReceiptPage> Receipts(string? search, int? customerId, DateTime? from, DateTime? to, int skip, int take, CancellationToken ct);
    Task<ReceiptView?> Receipt(int id, CancellationToken ct);
    Task<ReceiptView> ReceivePayment(ReceiptInput input, Actor actor, CancellationToken ct);
    Task<ReceiptView?> ReverseReceipt(int id, ReceiptReverseInput input, Actor actor, CancellationToken ct);
    Task<ReceiptPrintView?> ReceiptPrint(int id, CancellationToken ct);
    /// <summary>Open invoice balances grouped by customer, largest balance first.</summary>
    Task<ReceivablePage> Receivables(string? search, int skip, int take, CancellationToken ct);
}

/// <summary>M11 expenses and payables, expense types, suppliers and services (receivables moved to IInvoiceStore in M12). No deletes, like the desktop.</summary>
public interface IExpenseStore
{
    Task<IReadOnlyList<NamedItemView>> ExpenseTypes(CancellationToken ct);
    Task<NamedItemView> CreateExpenseType(NamedItemInput input, Actor actor, CancellationToken ct);
    Task<NamedItemView?> UpdateExpenseType(int id, NamedItemUpdate update, Actor actor, CancellationToken ct);
    Task<IReadOnlyList<ServiceView>> Services(CancellationToken ct);
    Task<ServiceView> CreateService(ServiceInput input, Actor actor, CancellationToken ct);
    Task<ServiceView?> UpdateService(int id, ServiceUpdate update, Actor actor, CancellationToken ct);
    Task<IReadOnlyList<SupplierView>> Suppliers(CancellationToken ct);
    Task<SupplierView> CreateSupplier(SupplierInput input, Actor actor, CancellationToken ct);
    Task<SupplierView?> UpdateSupplier(int id, SupplierUpdate update, Actor actor, CancellationToken ct);
    /// <summary>status: all, paid, unpaid. Dates are inclusive.</summary>
    Task<ExpensePage> Expenses(DateTime? from, DateTime? to, int? typeId, int? supplierId, string? status, string? search, int skip, int take, CancellationToken ct);
    Task<ExpenseView?> Expense(int id, CancellationToken ct);
    Task<ExpenseView> CreateExpense(ExpenseInput input, Actor actor, CancellationToken ct);
    Task<ExpenseView?> UpdateExpense(int id, ExpenseUpdate update, Actor actor, CancellationToken ct);
    Task<ExpenseView?> PayExpense(int id, ExpensePaymentInput input, Actor actor, CancellationToken ct);
    Task<PayablesView> Payables(CancellationToken ct);
}

/// <summary>M24: matches stored API payments (payment_inbox matchstate pending) to exactly one customer. Returns rows tried.</summary>
public interface IAutoMatchStore
{
    Task<int> MatchPending(int max, CancellationToken ct);
}

/// <summary>M23 admin dashboard (read-only). Year and month default to today (EAT).</summary>
public interface IDashboardStore
{
    Task<DashboardView> Dashboard(int? year, int? month, int? estateId, CancellationToken ct);
}

/// <summary>M13 regular-customer billing on the desktop balance/customer_statement/paidtoday tables. Nothing is edited or deleted: runs only fill gaps.</summary>
public interface IBillingStore
{
    Task<BillingDebtPage> WhoOwes(BillingDebtQuery query, CancellationToken ct);
    Task<CollectionsPage> Collections(CollectionsQuery query, CancellationToken ct);
    Task<EstateStatementPage?> EstateStatements(int estateId, int year, int skip, int take, bool all, CancellationToken ct);
    Task<IReadOnlyList<int>?> StatementYears(string account, CancellationToken ct);
    Task<CustomerStatementPage?> Statement(string account, int year, int skip, int take, bool all, CancellationToken ct);
    Task<IReadOnlyList<MpesaMatchCandidate>?> MpesaCandidates(int id, CancellationToken ct);
    Task<RegularPaymentView?> MatchMpesa(int id, MpesaMatchInput input, Actor actor, CancellationToken ct);
    /// <summary>M28 Match several: one proposed customer per unmatched payment (at most 200), read only.</summary>
    Task<IReadOnlyList<BulkMatchRow>> BulkMatchPreview(BulkMatchQuery query, CancellationToken ct);
    /// <summary>M28 Match several: posts each ticked payment in its own transaction; skipped ones carry the reason.</summary>
    Task<BulkMatchResult> BulkMatch(BulkMatchRequest request, Actor actor, CancellationToken ct);
    /// <summary>flag: one of BillingRules.AllFlags or null.</summary>
    /// <summary>excludeUnpaid: totals leave out the "No payment 12 months" customers and ToInactivate counts them (M32).</summary>
    Task<BillingPreview> Preview(int year, int? estateId, string? flag, bool excludeUnpaid, int skip, int take, CancellationToken ct);
    Task<BillingRunView> Generate(BillingRunInput input, Actor actor, CancellationToken ct);
    /// <summary>M32: the customers a run set InActive; null when the run does not exist.</summary>
    Task<BillingRunInactivePage?> RunInactive(int id, int skip, int take, CancellationToken ct);
    /// <summary>M32: an InActive customer becomes Active and gets the rows and bills of the billed years they missed; null when not found.</summary>
    Task<CustomerReactivation?> Reactivate(int customerId, Actor actor, CancellationToken ct);
    Task<BillingRunList> Runs(int skip, int take, CancellationToken ct);
    Task<BillingRunPage?> Run(int id, string? search, int skip, int take, CancellationToken ct);
    /// <summary>The desktop GeneralList: active customers' rows for a year, month by month, by estate, house number and name.
    /// GapsOnly: only rows with a skipped month. All: every matching row (printing and Excel), ignoring Skip and Take.</summary>
    Task<BillingMonthlyPage> Monthly(BillingMonthlyQuery query, CancellationToken ct);
    /// <summary>Sets one month of a balance row (billing.edit); null when the row does not exist.</summary>
    Task<RegularMonthEditView?> EditMonth(int rowId, int month, RegularMonthEditInput input, Actor actor, CancellationToken ct);
    Task<RegularMonthEditView?> MonthEdit(int id, CancellationToken ct);
    /// <summary>The current EAT business year of the customer with its open months; empty when that year is not generated.</summary>
    Task<IReadOnlyList<RegularOpenMonths>> OpenMonths(string account, CancellationToken ct);
    /// <summary>The company name, address and footers printed on billing lists.</summary>
    Task<PrintHeader> PrintHeader(CancellationToken ct);
    /// <summary>Payments and month edits, newest first. mode: Cash, M-Pesa or Bank transfer; kind: Payment or Edit; account: one customer only (exact account number).</summary>
    Task<PaymentEntryPage> Entries(string? search, DateTime? from, DateTime? to, string? mode, string? kind, int skip, int take, CancellationToken ct, string? account = null);
    /// <summary>Customers with at least one balance row (any status), max 20.</summary>
    Task<IReadOnlyList<RegularCustomerView>> Customers(string? search, CancellationToken ct);
    Task<RegularPaymentPage> Payments(string? search, DateTime? from, DateTime? to, int skip, int take, CancellationToken ct);
    Task<RegularPaymentView?> Payment(int id, CancellationToken ct);
    Task<RegularPaymentView> ReceivePayment(RegularPaymentInput input, Actor actor, CancellationToken ct);
    Task<RegularPaymentView?> ReversePayment(int id, RegularPaymentReverseInput input, Actor actor, CancellationToken ct);
}
