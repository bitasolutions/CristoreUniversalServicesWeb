using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M04 customers on the canonical desktop tables. Port of Frm/Client/Customer.SaveCustomer, CustomerList and
/// CustomerService (UniversalServices; identical in -lic). The desktop ran these steps as separate statements;
/// here create/update are single transactions with locks on the numbering rows. See docs/modules/M04-customers-plan.md.
/// </summary>
public sealed partial class SqlCustomerStore(ITenantConnectionFactory connections, TimeProvider clock) : ICustomerStore
{
    private const string Columns = """
        c.idcustomer AS Id, c.account AS Account, c.name AS Name, c.mpesaname AS MpesaName, c.contact1 AS Contact1, c.contact2 AS Contact2,
        c.status AS Status, c.account_date AS AccountDate, c.category AS Category, c.estateid AS EstateId, e.estate AS EstateName,
        c.estate_no AS HouseCode, c.gate_house_no AS HouseNo, c.CustomerRd AS Road, c.paymentperiod AS PaymentPeriod, c.charges AS Charges,
        c.previouspaydate AS PreviousPayDate, c.currentbalance AS CurrentBalance, c.smsallowed AS SmsAllowed, c.whatsappallowed AS WhatsAppAllowed,
        c.FirstPaymentMonth AS FirstPaymentMonth, c.IdNo AS IdNo, c.SystemAccountNo AS SystemAccountNo, c.PickupDay AS PickupDay
        """;
    private const string From = "FROM dbo.customer c LEFT JOIN dbo.estate e ON e.id=c.estateid";
    // Owner order: estate, house no., then house code; customers without an estate and blank house nos. sort last.
    private const string Order = """
        CASE WHEN e.estate IS NULL THEN 1 ELSE 0 END, e.estate, CASE WHEN ISNULL(c.gate_house_no,'')='' THEN 1 ELSE 0 END, c.gate_house_no, c.estate_no, c.idcustomer
        """;

    private static string Like(string value) => value.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");

    private DateTime Now() => BusinessTime.Now(clock.GetUtcNow());
    private static DbString Ansi(string? value, int length) => new() { Value = value, IsAnsi = true, Length = length };
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);

    public async Task<CustomerPage> Customers(string? search, string? status, int? estateId, string? houseNo, int skip, int take, CancellationToken ct, string? sort = null, bool descending = false, bool groupByEstate = false, string? pickupDay = null)
    {
        // Only server-owned SQL expressions may participate in ordering; never interpolate a browser field.
        var column = sort switch
        {
            null or "" => null, "name" => "c.name", "contact1" => "c.contact1", "estateName" => "e.estate",
            "houseNo" => "c.gate_house_no", "houseCode" => "c.estate_no", "accountDate" => "c.account_date",
            "paymentPeriod" => "c.paymentperiod", "status" => "c.status", "charges" => "c.charges", "currentBalance" => "c.currentbalance",
            "idNo" => "c.IdNo", "systemAccountNo" => "LEN(c.SystemAccountNo)",
            // M33: week order, not set last.
            "pickupDay" => "CASE c.PickupDay WHEN 'Monday' THEN 1 WHEN 'Tuesday' THEN 2 WHEN 'Wednesday' THEN 3 WHEN 'Thursday' THEN 4 WHEN 'Friday' THEN 5 WHEN 'Saturday' THEN 6 ELSE 7 END",
            _ => throw new ArgumentException("Unknown customer sort field.")
        };
        var direction = descending ? "DESC" : "ASC";
        // System account numbers share one company letter, so length then text gives K2 before K10.
        if (sort == "systemAccountNo") column = $"LEN(c.SystemAccountNo) {direction}, c.SystemAccountNo";
        var order = column is null ? Order : $"{column} {direction}, c.idcustomer";
        if (groupByEstate && column is not null && sort != "estateName") order = "CASE WHEN e.estate IS NULL THEN 1 ELSE 0 END, e.estate, " + order;
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (term is { Length: > 100 }) throw new ArgumentException("Search must be at most 100 characters.");
        if (status is not null && !CustomerRules.Statuses.Contains(status)) throw new ArgumentException("Unknown status filter.");
        var house = string.IsNullOrWhiteSpace(houseNo) ? null : houseNo.Trim();
        // M33: a weekday, or "none" for customers without a pickup day.
        var noDay = string.Equals(pickupDay?.Trim(), "none", StringComparison.OrdinalIgnoreCase);
        var day = noDay ? null : CustomerRules.NormalizePickupDay(pickupDay);
        if (house is { Length: > 45 }) throw new ArgumentException("House no. filter must be at most 45 characters.");
        // Desktop filter: name, M-Pesa name, tel 1, tel 2; extended with account and house code. Server-side because the list is large.
        var pattern = term is null ? null : "%" + Like(term) + "%";
        // Owner filter: house no. (gate_house_no), offered once an estate is chosen; prefix match.
        var housePattern = house is null ? null : Like(house) + "%";
        const string where = """
            WHERE (@status IS NULL OR c.status=@status) AND (@pattern IS NULL OR c.name LIKE @pattern OR c.mpesaname LIKE @pattern
              OR c.contact1 LIKE @pattern OR c.contact2 LIKE @pattern OR c.account LIKE @pattern OR c.estate_no LIKE @pattern
              OR c.SystemAccountNo LIKE @pattern OR c.IdNo LIKE @pattern)
              AND (@estateId IS NULL OR c.estateid=@estateId) AND (@housePattern IS NULL OR c.gate_house_no LIKE @housePattern)
              AND (@day IS NULL OR c.PickupDay=@day) AND (@noDay=0 OR c.PickupDay IS NULL)
            """;
        var args = new { status = Ansi(status, 45), pattern = Ansi(pattern, 255), estateId, housePattern = Ansi(housePattern, 100), day = Ansi(day, 9), noDay, skip, take }; // DbString with a null value binds as SQL NULL
        await using var c = await Open(ct);
        var total = await c.QuerySingleAsync<int>(new CommandDefinition($"SELECT COUNT(*) {From} {where}", args, cancellationToken: ct));
        var items = (await c.QueryAsync<CustomerView>(new CommandDefinition(
            $"SELECT {Columns} {From} {where} ORDER BY {order} OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, cancellationToken: ct))).AsList();
        return new(items, total);
    }

    public async Task<CustomerView?> Customer(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await Load(c, null, id, ct);
    }

    public async Task<CustomerDefaults> Defaults(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var next = await c.QuerySingleOrDefaultAsync<long?>(new CommandDefinition("SELECT TOP (1) customer_acc FROM dbo.system_code ORDER BY idsystem_code", cancellationToken: ct));
        var today = Now().Date;
        return new(next is null ? "" : "CA" + next.Value.ToString(CultureInfo.InvariantCulture), today,
            CustomerRules.DefaultFirstPaymentMonth(today, await CurrentMonthAsStart(c, null, ct)));
    }

    public async Task<CustomerView> Create(CustomerInput input, Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var created = await CreateIn(c, tx, input, actor, ct);
        await tx.CommitAsync(ct);
        return created;
    }

    /// <summary>M34: New customer on an open transaction (the Excel import runs every row through it).</summary>
    internal async Task<CustomerView> CreateIn(SqlConnection c, DbTransaction tx, CustomerInput input, Actor actor, CancellationToken ct)
    {
        var v = Normalize(input ?? throw new ArgumentException("Customer details are required."));
        // Deviation: the desktop crashed after inserting a customer without an estate (FlagEstateCode on a null estate),
        // leaving no statement/balance. An estate is therefore required to create a customer.
        if (v.EstateId is null) throw new ArgumentException("Select an estate.");
        var now = Now();
        CustomerRules.AccountDateInCurrentYear(v.AccountDate, now);
        var fpYear = CustomerRules.FirstPaymentYear(v.AccountDate, v.FirstPaymentMonth, input.FirstPaymentYear);
        var phones = CustomerRules.Phones(v.Contact1, v.Contact2);
        var idNo = SystemAccountRules.NormalizeIdNo(input.IdNo);
        var pickupDay = CustomerRules.NormalizePickupDay(input.PickupDay);
        // M21: the counter is locked first (as AssignNumbers does) so number assignment and creates never deadlock.
        var systemAccount = await SqlAutomationStore.NextSystemAccount(c, tx, ct);
        await EnsureIdNo(c, tx, 0, idNo, ct);
        await EnsurePhonesFree(c, tx, 0, phones, v.Contact1, ct);
        var estate = await LockEstate(c, tx, v.EstateId.Value, ct);
        var code = await c.QuerySingleOrDefaultAsync<CodeRow>(new CommandDefinition(
            "SELECT TOP (1) idsystem_code AS Id, customer_acc AS Next FROM dbo.system_code WITH (UPDLOCK, HOLDLOCK) ORDER BY idsystem_code", transaction: tx, cancellationToken: ct))
            ?? throw new InvalidOperationException("The account numbering record (system_code) is missing.");
        var account = "CA" + code.Next.ToString(CultureInfo.InvariantCulture);
        if (await c.QuerySingleAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.customer WITH (UPDLOCK, HOLDLOCK) WHERE account=@account", new { account = Ansi(account, 45) }, tx, cancellationToken: ct)) > 0)
            throw new ConcurrencyConflictException($"The next account number {account} is already in use. Check the account numbering before creating customers.");
        var houseCode = CustomerRules.HouseCode(estate.Code, estate.StartNo);

        var id = await c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.customer(account,name,contact1,contact2,status,account_date,category,estate_no,gate_house_no,paymentperiod,charges,
              previouspaydate,mpesaname,estateid,currentbalance,smsallowed,whatsappallowed,CustomerRd,FirstPaymentMonth,IdNo,SystemAccountNo,PickupDay)
            VALUES(@account,@Name,@Contact1,@Contact2,@Status,@AccountDate,@Category,@houseCode,@HouseNo,@PaymentPeriod,@Charges,
              @PreviousPayDate,@MpesaName,@EstateId,@OpeningBalance,@SmsAllowed,@WhatsAppAllowed,@Road,@FirstPaymentMonth,@idNo,@systemAccount,@pickupDay);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """, Parameters(v, new { account = Ansi(account, 45), houseCode = Ansi(houseCode, 255), idNo, systemAccount = Ansi(systemAccount, 20), pickupDay = Ansi(pickupDay, 9) }), tx, cancellationToken: ct));
        // Desktop FlagAccountCodeAsync / FlagEstateCode.
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.system_code SET customer_acc=customer_acc+1 WHERE idsystem_code=@Id", new { code.Id }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.estate SET start_no=start_no+1 WHERE id=@Id", new { estate.Id }, tx, cancellationToken: ct));

        // Desktop SaveStatementAsync: opening-balance line, always written (IsOpeningAcc=1 keeps zero lines from invoicing cleanup).
        var statement = new
        {
            invoice = Ansi($"OB/{account}", 45), account = Ansi(account, 45), date = now.Date, amount = v.OpeningBalance,
            memo = Ansi($"Opening Balance:FP {v.FirstPaymentMonth}", 55),
            comment = Ansi("Account Opening: " + (v.AccountDate + now.TimeOfDay).ToString("yyyy-MM-dd h:mm:ss tt", CultureInfo.InvariantCulture), 100),
            year = now.Year
        };
        await c.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.customer_statement(invoice_no,cust_acc,date,amount,paid,memo,entrydate,statementcomment,billyear,IsOpeningAcc)
            VALUES(@invoice,@account,@date,@amount,0,@memo,@date,@comment,@year,1)
            """, statement, tx, cancellationToken: ct));

        // Desktop MonthlyBilling, only for Cash + Monthly (2024+ branch; OpeningBalance/bf/CBalance come from an always-zero field).
        object? balance = null;
        if (v.Category == "Cash" && v.PaymentPeriod == 1 && fpYear > now.Year)
        {
            // M33: first payment next year (e.g. registered December, first payment January): only that year's row,
            // billing from the first payment month, nothing prepaid and no row for the registration year.
            var start = Array.IndexOf(CustomerRules.Months, v.FirstPaymentMonth) + 1;
            await c.ExecuteAsync(new CommandDefinition("""
                INSERT dbo.balance(account,code,january,february,march,april,may,june,july,august,september,october,november,december,[year],estateid,charges,cbalance,openingbalance,bf,StartingMonth)
                VALUES(@account,'',0,0,0,0,0,0,0,0,0,0,0,0,@year,@EstateId,@Charges,0,0,0,@start)
                """, new { account = Ansi(account, 45), year = fpYear, v.EstateId, v.Charges, start }, tx, cancellationToken: ct));
            balance = new { year = fpYear, startingMonth = start };
        }
        else if (v.Category == "Cash" && v.PaymentPeriod == 1)
        {
            await c.ExecuteAsync(new CommandDefinition("""
                INSERT dbo.balance(account,code,january,february,march,april,may,june,july,august,september,october,november,december,[year],estateid,charges,cbalance)
                VALUES(@account,'',0,0,0,0,0,0,0,0,0,0,0,0,@year,@EstateId,@Charges,0)
                """, new { account = Ansi(account, 45), year = now.Year, v.EstateId, v.Charges }, tx, cancellationToken: ct));
            var prepaid = CustomerRules.PrepaidMonths(v.AccountDate, v.FirstPaymentMonth, v.Charges);
            if (prepaid is { } p) // column name comes from the fixed invariant month list, never from input
                await c.ExecuteAsync(new CommandDefinition($"UPDATE dbo.balance SET [{p.Month.ToLowerInvariant()}]=@Amount WHERE account=@account AND [year]=@year",
                    new { p.Amount, account = Ansi(account, 45), year = now.Year }, tx, cancellationToken: ct));
            await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.balance SET openingbalance=0,bf=0,cbalance=0 WHERE account=@account AND [year]=@year",
                new { account = Ansi(account, 45), year = now.Year }, tx, cancellationToken: ct));
            balance = new { year = now.Year, prepaid };
        }

        var created = (await Load(c, tx, id, ct))!;
        await Audit(c, tx, actor, "CustomerCreated", id, new { after = created, statement = new { invoice = $"OB/{account}", v.OpeningBalance, billYear = now.Year }, balance }, ct);
        return created;
    }

    public async Task<CustomerView?> Update(int id, CustomerUpdate update, Actor actor, CancellationToken ct)
    {
        if (update?.Original is null || update.Changes is null) throw new ArgumentException("Original and changed customer details are required.");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await Load(c, tx, id, ct, locked: true);
        if (before is null) { await tx.RollbackAsync(ct); return null; }
        if (!SameAsLoaded(before, update.Original))
        { await tx.RollbackAsync(ct); throw new ConcurrencyConflictException("This customer was changed since you opened it. Reload it and try again."); }
        var x = update.Changes;
        var v = CustomerRules.Normalize(x.Name, x.MpesaName, x.Contact1, x.Contact2, x.Status, x.AccountDate, x.Category, x.EstateId, x.HouseNo, x.Road,
            x.PaymentPeriod, x.Charges, x.PreviousPayDate, 0, x.SmsAllowed, x.WhatsAppAllowed, x.FirstPaymentMonth, before.Status, before.Category,
            before.Contact1, before.Contact2);
        // New rules apply to what the edit changes, so existing rows (older account dates, legacy shared or old-format tels) stay editable.
        if (v.AccountDate.Date != before.AccountDate.Date) CustomerRules.AccountDateInCurrentYear(v.AccountDate, Now());
        var kept = new[] { before.Contact1?.Trim() ?? "", before.Contact2?.Trim() ?? "" };
        var keptKeys = kept.Select(k => CustomerRules.PhoneKey(k) ?? k).ToArray();
        var changed = new[] { v.Contact1, v.Contact2 }.Where(p => p.Length > 0 && !keptKeys.Contains(CustomerRules.PhoneKey(p) ?? p)).ToArray();
        if (changed.Length > 0 || v.Contact1 != kept[0] || v.Contact2 != kept[1]) CustomerRules.Phones(v.Contact1, v.Contact2);
        if (changed.Length > 0) await EnsurePhonesFree(c, tx, id, changed, v.Contact1, ct);
        // M21: an ID number left out (older browser copy) keeps the stored one; an empty one clears it. The system number is never edited.
        var idNo = x.IdNo is null ? before.IdNo : SystemAccountRules.NormalizeIdNo(x.IdNo);
        await EnsureIdNo(c, tx, id, idNo == before.IdNo ? null : idNo, ct, check: idNo is null);
        // M33: left out (older browser copy) keeps the stored pickup day; "" clears it.
        var pickupDay = x.PickupDay is null ? before.PickupDay : CustomerRules.NormalizePickupDay(x.PickupDay);
        // Desktop defect fixed: edits no longer replace the house code with the bare estate code. Owner decision:
        // unchanged estate keeps the house code; a different estate assigns that estate's next number.
        var houseCode = before.HouseCode;
        if (v.EstateId != before.EstateId)
        {
            if (v.EstateId is null) throw new ArgumentException("Select an estate.");
            var estate = await LockEstate(c, tx, v.EstateId.Value, ct);
            houseCode = CustomerRules.HouseCode(estate.Code, estate.StartNo);
            await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.estate SET start_no=start_no+1 WHERE id=@Id", new { estate.Id }, tx, cancellationToken: ct));
        }
        // Account and opening balance (currentbalance) are not editable here.
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.customer SET name=@Name,mpesaname=@MpesaName,contact1=@Contact1,contact2=@Contact2,status=@Status,account_date=@AccountDate,
              category=@Category,estateid=@EstateId,estate_no=@houseCode,gate_house_no=@HouseNo,CustomerRd=@Road,paymentperiod=@PaymentPeriod,
              charges=@Charges,previouspaydate=@PreviousPayDate,smsallowed=@SmsAllowed,whatsappallowed=@WhatsAppAllowed,FirstPaymentMonth=@FirstPaymentMonth,
              IdNo=@idNo,PickupDay=@pickupDay
            WHERE idcustomer=@id
            """, Parameters(v, new { id, houseCode = Ansi(houseCode, 255), idNo, pickupDay = Ansi(pickupDay, 9) }), tx, cancellationToken: ct));
        var after = (await Load(c, tx, id, ct))!;
        await Audit(c, tx, actor, "CustomerUpdated", id, new { before, after }, ct);
        await tx.CommitAsync(ct);
        return after;
    }

    public async Task<CustomerView?> UpdateContact(int id, CustomerContactUpdate update, Actor actor, CancellationToken ct)
    {
        if (update is null) throw new ArgumentException("The tel number is required.");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await Load(c, tx, id, ct, locked: true);
        if (before is null) { await tx.RollbackAsync(ct); return null; }
        var stored = before.Contact1?.Trim() ?? "";
        if (!string.Equals(stored, (update.OriginalContact1 ?? "").Trim(), StringComparison.Ordinal))
        { await tx.RollbackAsync(ct); throw new ConcurrencyConflictException("This customer was changed since you opened it. Reload it and try again."); }
        // Only the number is checked: 07 form, not the second tel, not used by another customer. The rest of the row is left as it is.
        var contact1 = CustomerRules.NormalizePhone(update.Contact1, "Tel number", stored);
        if (contact1.Length == 0) throw new ArgumentException("Enter the tel number.");
        var key = CustomerRules.PhoneKey(contact1) ?? contact1;
        if (key != (CustomerRules.PhoneKey(stored) ?? stored))
        {
            var second = before.Contact2?.Trim() ?? "";
            if (second.Length > 0 && key == (CustomerRules.PhoneKey(second) ?? second)) throw new ArgumentException("Tel number must differ from the second tel number.");
            await EnsurePhonesFree(c, tx, id, [contact1], contact1, ct);
        }
        var name = (update.Name ?? "").Trim();
        if (name.Length == 0) name = before.Name;
        if (name.Length > 100) throw new ArgumentException("Name: up to 100 characters.");
        // An ID number is taken only when none is stored; a required one must then be given.
        var idNo = before.IdNo;
        if (string.IsNullOrWhiteSpace(before.IdNo))
        {
            idNo = SystemAccountRules.NormalizeIdNo(update.IdNo);
            await EnsureIdNo(c, tx, id, idNo, ct);
        }
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.customer SET name=@name,contact1=@contact1,IdNo=@idNo WHERE idcustomer=@id",
            new { id, name = Ansi(name, 100), contact1 = Ansi(contact1, 10), idNo }, tx, cancellationToken: ct));
        var after = (await Load(c, tx, id, ct))!;
        await Audit(c, tx, actor, "CustomerContactUpdated", id, new { before = new { before.Name, before.Contact1, before.IdNo }, after = new { after.Name, after.Contact1, after.IdNo } }, ct);
        await tx.CommitAsync(ct);
        return after;
    }

    /// <summary>
    /// Owner 29 Dec 2026: delete a customer added by mistake, only with no payment history at all. Anything showing money received
    /// (payments, month entries, paid statement lines, month edits, receipts) or an invoice keeps the customer; deactivate it instead.
    /// Its billing rows and unpaid statement lines (opening balance, bills) go with it. Logs that name the account are kept as history.
    /// </summary>
    public async Task<bool> Delete(int id, CustomerDeleteInput input, Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await Load(c, tx, id, ct, locked: true);
        if (before is null) { await tx.RollbackAsync(ct); return false; }
        if (!string.Equals(before.Account, (input?.Account ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            throw new ConcurrencyConflictException("This customer was changed since you opened it. Reload the list and try again.");
        var account = Ansi(before.Account, 45);
        var h = await c.QuerySingleAsync<(int Payments, int Edits, int Receipts, int Invoices)>(new CommandDefinition("""
            SELECT
              (SELECT COUNT(*) FROM dbo.regular_payment WHERE account=@account)
              + (SELECT COUNT(*) FROM dbo.paidtoday WHERE customer=@account)
              + (SELECT COUNT(*) FROM dbo.customer_statement WHERE cust_acc=@account AND ISNULL(paid,0)<>0)
              + (SELECT COUNT(*) FROM dbo.balance WHERE account=@account AND (ISNULL(january,0)<>0 OR ISNULL(february,0)<>0 OR ISNULL(march,0)<>0
                  OR ISNULL(april,0)<>0 OR ISNULL(may,0)<>0 OR ISNULL(june,0)<>0 OR ISNULL(july,0)<>0 OR ISNULL(august,0)<>0 OR ISNULL(september,0)<>0
                  OR ISNULL(october,0)<>0 OR ISNULL(november,0)<>0 OR ISNULL(december,0)<>0)),
              (SELECT COUNT(*) FROM dbo.regular_month_edit WHERE account=@account),
              (SELECT COUNT(*) FROM dbo.customer_receipt WHERE customerid=@id),
              (SELECT COUNT(*) FROM dbo.sales_invoice WHERE customerid=@id)
            """, new { account, id }, tx, cancellationToken: ct));
        var found = new List<string>();
        if (h.Payments > 0) found.Add("payments");
        if (h.Edits > 0) found.Add("month edits");
        if (h.Receipts > 0) found.Add("receipts");
        if (h.Invoices > 0) found.Add("invoices");
        if (found.Count > 0)
            throw new ArgumentException($"{before.Account} {before.Name} has payment history ({string.Join(", ", found)}) and cannot be deleted. Make the customer inactive instead.");

        var removed = await c.QuerySingleAsync<(int Statement, int Balance)>(new CommandDefinition("""
            DELETE dbo.customer_statement WHERE cust_acc=@account; DECLARE @s int = @@ROWCOUNT;
            DELETE dbo.balance WHERE account=@account; DECLARE @b int = @@ROWCOUNT;
            DELETE dbo.customer WHERE idcustomer=@id;
            SELECT @s, @b;
            """, new { account, id }, tx, cancellationToken: ct));
        await Audit(c, tx, actor, "CustomerDeleted", id, new { before, removed = new { statementLines = removed.Statement, balanceRows = removed.Balance } }, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static CustomerRules.Values Normalize(CustomerInput x) => CustomerRules.Normalize(x.Name, x.MpesaName, x.Contact1, x.Contact2, x.Status,
        x.AccountDate, x.Category, x.EstateId, x.HouseNo, x.Road, x.PaymentPeriod, x.Charges, x.PreviousPayDate, x.OpeningBalance,
        x.SmsAllowed, x.WhatsAppAllowed, x.FirstPaymentMonth);

    private static DynamicParameters Parameters(CustomerRules.Values v, object extra)
    {
        var p = new DynamicParameters(extra);
        p.AddDynamicParams(new
        {
            Name = Ansi(v.Name, 100), MpesaName = Ansi(v.MpesaName, 255), Contact1 = Ansi(v.Contact1, 10), Contact2 = Ansi(v.Contact2, 10),
            Status = Ansi(v.Status, 45), v.AccountDate, Category = Ansi(v.Category, 45), HouseNo = Ansi(v.HouseNo, 45), v.PaymentPeriod, v.Charges,
            v.PreviousPayDate, v.EstateId, v.OpeningBalance, v.SmsAllowed, v.WhatsAppAllowed, Road = Ansi(v.Road, 150),
            FirstPaymentMonth = Ansi(v.FirstPaymentMonth, 50)
        });
        return p;
    }

    /// <summary>Compares the stored row with the values the client loaded (legacy NULLs equal empty text).</summary>
    private static bool SameAsLoaded(CustomerView b, CustomerInput o)
    {
        static bool S(string? x, string? y) => string.Equals((x ?? "").Trim(), (y ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        return S(b.Name, o.Name) && S(b.MpesaName, o.MpesaName) && S(b.Contact1, o.Contact1) && S(b.Contact2, o.Contact2) && S(b.Status, o.Status)
            && b.AccountDate.Date == o.AccountDate.Date && S(b.Category, o.Category) && (b.EstateId ?? 0) == (o.EstateId ?? 0) && S(b.HouseNo, o.HouseNo)
            && S(b.Road, o.Road) && (b.PaymentPeriod ?? 0) == o.PaymentPeriod && b.Charges == o.Charges && b.PreviousPayDate?.Date == o.PreviousPayDate?.Date
            && b.SmsAllowed == o.SmsAllowed && b.WhatsAppAllowed == o.WhatsAppAllowed && S(b.FirstPaymentMonth, o.FirstPaymentMonth)
            // M21: a copy loaded before ID numbers existed carries none (null); "" and a stored NULL are equal.
            && (o.IdNo is null || S(b.IdNo, o.IdNo))
            // M33: likewise a copy loaded before pickup days existed.
            && (o.PickupDay is null || S(b.PickupDay, o.PickupDay));
    }

    /// <summary>
    /// M21 ID number rules: a new value must not belong to another customer (locked like tel numbers); when the company
    /// requires ID numbers, the saved value cannot be blank. <paramref name="check"/> runs the required rule for a value that is not new.
    /// </summary>
    private static async Task EnsureIdNo(SqlConnection c, DbTransaction tx, int id, string? newIdNo, CancellationToken ct, bool check = true)
    {
        if (newIdNo is null)
        {
            if (check && await c.QuerySingleOrDefaultAsync<bool?>(new CommandDefinition("SELECT TOP (1) RequireIdNo FROM dbo.company_details ORDER BY idcompany", transaction: tx, cancellationToken: ct)) == true)
                throw new ArgumentException("ID number is required.");
            return;
        }
        var owner = await c.QueryFirstOrDefaultAsync<PhoneOwner>(new CommandDefinition(
            "SELECT TOP (1) account AS Account, name AS Name FROM dbo.customer WITH (UPDLOCK, HOLDLOCK) WHERE IdNo=@newIdNo AND idcustomer<>@id",
            new { newIdNo, id }, tx, cancellationToken: ct));
        if (owner is not null) throw new ArgumentException($"ID number {newIdNo} is already used by customer {owner.Account} ({owner.Name}).");
    }

    private static Task<CustomerView?> Load(SqlConnection c, DbTransaction? tx, int id, CancellationToken ct, bool locked = false) =>
        c.QuerySingleOrDefaultAsync<CustomerView>(new CommandDefinition(
            $"SELECT {Columns} FROM dbo.customer c {(locked ? "WITH (UPDLOCK, HOLDLOCK)" : "")} LEFT JOIN dbo.estate e ON e.id=c.estateid WHERE c.idcustomer=@id",
            new { id }, tx, cancellationToken: ct));

    private sealed record CodeRow(int Id, long Next);
    private sealed record EstateRow(int Id, string Code, int StartNo);

    private static async Task<EstateRow> LockEstate(SqlConnection c, DbTransaction tx, int estateId, CancellationToken ct) =>
        await c.QuerySingleOrDefaultAsync<EstateRow>(new CommandDefinition(
            "SELECT id AS Id, estate_no AS Code, start_no AS StartNo FROM dbo.estate WITH (UPDLOCK, HOLDLOCK) WHERE id=@estateId", new { estateId }, tx, cancellationToken: ct))
        ?? throw new ArgumentException("The selected estate is not available.");

    private sealed record PhoneOwner(string Account, string Name);
    private sealed record PhoneRow(string Account, string Name, string? Contact1, string? Contact2);

    /// <summary>
    /// Another customer whose tel or second tel is this number (owner rule: tel numbers are not shared). Numbers compare in
    /// 07 form (CustomerRules.PhoneKey), so a stored 254712345678 is the same number as 0712345678; an unreadable old value
    /// compares exactly. When locked (a save), the caller's transaction first takes the one phone-numbers lock, so phone saves
    /// wait in line instead of locking every other customer's row (two saves on two customers could deadlock that way).
    /// </summary>
    private static async Task<PhoneOwner?> PhoneOwnerOf(SqlConnection c, DbTransaction? tx, int exceptId, string number, CancellationToken ct, bool locked = false)
    {
        var key = CustomerRules.PhoneKey(number);
        if (locked) await TakePhoneLock(c, tx!, ct);
        if (key is null)
            return await c.QueryFirstOrDefaultAsync<PhoneOwner>(new CommandDefinition(
                $"SELECT TOP (1) account AS Account, name AS Name FROM dbo.customer WHERE (contact1=@number OR contact2=@number) AND idcustomer<>@exceptId ORDER BY idcustomer",
                new { number = Ansi(number.Trim(), 15), exceptId }, tx, cancellationToken: ct));
        var rows = await c.QueryAsync<PhoneRow>(new CommandDefinition($"""
            SELECT account AS Account, name AS Name, contact1 AS Contact1, contact2 AS Contact2 FROM dbo.customer
            WHERE (RIGHT(LTRIM(RTRIM(contact1)),9)=@last9 OR RIGHT(LTRIM(RTRIM(contact2)),9)=@last9) AND idcustomer<>@exceptId ORDER BY idcustomer
            """, new { last9 = Ansi(key[1..], 9), exceptId }, tx, cancellationToken: ct));
        return rows.Where(r => CustomerRules.PhoneKey(r.Contact1) == key || CustomerRules.PhoneKey(r.Contact2) == key).Select(r => new PhoneOwner(r.Account, r.Name)).FirstOrDefault();
    }

    /// <summary>Exclusive, transaction-owned; taking it again in the same transaction is harmless.</summary>
    private static async Task TakePhoneLock(SqlConnection c, DbTransaction tx, CancellationToken ct)
    {
        var result = await c.QuerySingleAsync<int>(new CommandDefinition("""
            DECLARE @r int;
            EXEC @r = sys.sp_getapplock @Resource = N'cristore-customer-phones', @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 30000;
            SELECT @r;
            """, transaction: tx, cancellationToken: ct, commandTimeout: 40));
        if (result < 0) throw new ConcurrencyConflictException("Another phone number is being saved; try again.");
    }

    public async Task<PhoneCheck> PhoneInUse(string? number, int? exceptId, CancellationToken ct)
    {
        var n = (number ?? "").Trim();
        if (n.Length is 0 or > 15) throw new ArgumentException("Enter a tel number.");
        await using var c = await Open(ct);
        var owner = await PhoneOwnerOf(c, null, exceptId ?? 0, n, ct);
        return new(owner is not null, owner?.Account, owner?.Name);
    }

    private static async Task EnsurePhonesFree(SqlConnection c, DbTransaction tx, int id, IEnumerable<string> phones, string contact1, CancellationToken ct)
    {
        // dbo.customer has a unique index on contact1 only; the owner also refuses a number used as anyone's second tel.
        foreach (var phone in phones)
            if (await PhoneOwnerOf(c, tx, id, phone, ct, locked: true) is { } owner)
                throw new ArgumentException($"{(phone == contact1 ? "Tel number" : "Second tel number")} {phone} is already used by customer {owner.Account} ({owner.Name}).");
    }

    private static async Task<bool> CurrentMonthAsStart(SqlConnection c, DbTransaction? tx, CancellationToken ct) =>
        await c.QuerySingleOrDefaultAsync<bool?>(new CommandDefinition("SELECT TOP (1) CurrentMonthAsStartMonth FROM dbo.company_details ORDER BY idcompany", transaction: tx, cancellationToken: ct)) ?? false;

    private async Task Audit(SqlConnection c, DbTransaction tx, Actor actor, string action, int id, object details, CancellationToken ct) =>
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,@action,N'Customer',@entityId,@details,@now,@CorrelationId)",
            new { actor.Id, action, entityId = id, details = JsonSerializer.Serialize(details), now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId }, tx, cancellationToken: ct));
}
