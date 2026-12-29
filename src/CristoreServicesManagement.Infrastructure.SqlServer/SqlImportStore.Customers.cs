using ClosedXML.Excel;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

public sealed partial class SqlImportStore
{
    private static readonly string[] CustomerHeaders = ["Name", "M-Pesa name", "Tel", "Second tel", "ID number", "Type", "Estate", "House no.", "Road",
        "Payment period", "Charges", "Account date", "First payment month", "First payment year", "Opening balance", "Last pay date", "SMS allowed",
        "WhatsApp allowed", "Pickup day"];
    private static readonly string[] Types = ["Cash", "Credit"];
    private static readonly (string Label, int Value)[] Periods = [("Monthly", 1), ("Quarterly", 3), ("Half yearly", 6), ("Yearly", 12)];

    private sealed record EstateRow(int Id, string Code, string Name, decimal Charges);

    private static readonly (string Column, string Rule)[] Instructions =
    [
        ("Name", "Required."),
        ("M-Pesa name", "Required: the name M-Pesa shows for this customer's payments."),
        ("Tel", "Required: 10 digits starting with 0, e.g. 0712345678 (254… is rewritten). Must not belong to another customer."),
        ("Second tel", "Optional, same format; different from Tel."),
        ("ID number", "Required only when the company requires ID numbers. Must be unique."),
        ("Type", "Required: Cash or Credit (Invoice is taken as Credit)."),
        ("Estate", "Required: an estate code or name that already exists. Import estates first."),
        ("House no.", "Optional."),
        ("Road", "Optional."),
        ("Payment period", "Monthly, Quarterly, Half yearly or Yearly. Blank: Monthly."),
        ("Charges", "Blank: the estate's charges."),
        ("Account date", "Date joined, this year up to today, e.g. 2026-12-29. Blank: today."),
        ("First payment month", "January to December. Blank: the same default as New customer."),
        ("First payment year", "This year or next. Blank: next year when the month is before the account date's month, otherwise this year."),
        ("Opening balance", "What the customer owes at onboarding. Blank: 0."),
        ("Last pay date", "Blank: the account date."),
        ("SMS allowed", "Yes or No. Blank: Yes."),
        ("WhatsApp allowed", "Yes or No. Blank: No."),
        ("Pickup day", "Monday to Saturday, or blank (not set)."),
    ];

    public async Task<byte[]> CustomersTemplate(CancellationToken ct)
    {
        await using var c = await connections.OpenAsync(ct);
        var codes = (await c.QueryAsync<string>(new CommandDefinition("SELECT estate_no FROM dbo.estate WHERE ISNULL(estate_no,'')<>'' ORDER BY estate_no", cancellationToken: ct))).ToList();
        var (book, ws) = Template("Customers", CustomerHeaders, "Tel", "Second tel", "ID number", "House no.");

        Example(ws, "EXAMPLE CUSTOMER " + ExampleMarker, "EXAMPLE CUSTOMER", "0712345678", null, null, "Cash", codes.FirstOrDefault() ?? "EX1", "A1", "Main Road",
            "Monthly", 300, BusinessTime.Now(clock.GetUtcNow()).ToString("yyyy-MM-dd"), "January", null, 0, null, "Yes", "No", "Monday");
        var help = book.AddWorksheet("Instructions");
        help.Cell(1, 1).Value = "Column"; help.Cell(1, 2).Value = "How to fill it";
        help.Row(1).Style.Font.Bold = true;
        for (var i = 0; i < Instructions.Length; i++) { help.Cell(i + 2, 1).Value = Instructions[i].Column; help.Cell(i + 2, 2).Value = Instructions[i].Rule; }
        help.Cell(Instructions.Length + 3, 1).Value = "Fill the Customers sheet from row 3. Row 2 is an example: it is skipped while its name ends with " + ExampleMarker + "; delete it or overwrite it. Check the file before saving; nothing is saved while any row has a problem.";
        help.Column(1).Width = 22; help.Column(2).Width = 110;

        // Drop-down sources on a hidden sheet: Type, Payment period, months, pickup days, current estate codes.
        var lists = book.AddWorksheet("Lists");
        IXLRange Fill(int column, string header, IReadOnlyList<string> values)
        {
            lists.Cell(1, column).Value = header;
            for (var i = 0; i < values.Count; i++) lists.Cell(i + 2, column).Value = values[i];
            return lists.Range(2, column, Math.Max(2, values.Count + 1), column);
        }
        var drop = new (string Header, IXLRange Source, bool Strict)[]
        {
            ("Type", Fill(1, "Type", Types), true),
            ("Payment period", Fill(2, "Payment period", Periods.Select(p => p.Label).ToList()), true),
            ("First payment month", Fill(3, "Month", CustomerRules.Months), true),
            ("Pickup day", Fill(4, "Pickup day", CustomerRules.PickupDays), true),
            ("Estate", Fill(5, "Estate code", codes), false), // a name may be typed instead of a code
        };
        foreach (var (header, source, strict) in drop)
        {
            var column = Array.IndexOf(CustomerHeaders, header) + 1;
            var validation = ws.Range(2, column, MaxRows + 1, column).CreateDataValidation();
            validation.List(source, true);
            validation.ShowErrorMessage = strict;
        }
        lists.Hide();
        return Bytes(book);
    }

    /// <summary>Each row runs New customer (SqlCustomerStore.CreateIn) with the template defaults; Status is always Active.</summary>
    public Task<ImportResult> Customers(ImportFile file, bool save, Actor actor, CancellationToken ct) =>
        Run(file, save, "Customers", CustomerHeaders, ["Name", "M-Pesa name", "Tel", "Type", "Estate"], "Name", async (c, tx) =>
        {
            var estates = (await c.QueryAsync<EstateRow>(new CommandDefinition(
                "SELECT id AS Id, ISNULL(estate_no,'') AS Code, ISNULL(estate,'') AS Name, charges AS Charges FROM dbo.estate", transaction: tx, cancellationToken: ct))).ToList();
            var currentMonthAsStart = await c.QuerySingleOrDefaultAsync<bool?>(new CommandDefinition(
                "SELECT TOP (1) CurrentMonthAsStartMonth FROM dbo.company_details ORDER BY idcompany", transaction: tx, cancellationToken: ct)) ?? false;
            var today = BusinessTime.Now(clock.GetUtcNow()).Date;
            var customers = new SqlCustomerStore(connections, clock);
            return row => customers.CreateIn(c, tx, ToInput(row, estates, today, currentMonthAsStart), actor, ct);
        }, ct);

    private static CustomerInput ToInput(Row row, IReadOnlyList<EstateRow> estates, DateTime today, bool currentMonthAsStart)
    {
        var typed = row.Text("Type")?.ToLowerInvariant();
        var category = typed switch
        {
            "cash" => "Cash",
            "credit" or "invoice" => "Credit",
            _ => throw new CellException("Type", "Type must be Cash or Credit."),
        };
        var estateText = row.Text("Estate") ?? throw new CellException("Estate", "Estate is required.");
        var estate = estates.FirstOrDefault(e => string.Equals(e.Code.Trim(), estateText, StringComparison.OrdinalIgnoreCase))
            ?? estates.FirstOrDefault(e => string.Equals(e.Name.Trim(), estateText, StringComparison.OrdinalIgnoreCase))
            ?? throw new CellException("Estate", $"Estate {estateText} not found. Import estates first.");
        var periodText = row.Text("Payment period");
        var period = periodText is null ? 1
            : Periods.FirstOrDefault(p => string.Equals(p.Label, periodText.Replace("-", " "), StringComparison.OrdinalIgnoreCase) || p.Value.ToString() == periodText) is { Label: not null } match ? match.Value
            : throw new CellException("Payment period", "Payment period must be Monthly, Quarterly, Half yearly or Yearly.");
        var accountDate = row.Date("Account date") ?? today;
        var monthText = row.Text("First payment month");
        var month = monthText is null ? CustomerRules.DefaultFirstPaymentMonth(accountDate, currentMonthAsStart)
            : CustomerRules.Months.FirstOrDefault(m => string.Equals(m, monthText, StringComparison.OrdinalIgnoreCase))
              ?? throw new CellException("First payment month", "First payment month must be January to December.");
        return new CustomerInput(
            row.Text("Name") ?? "", row.Text("M-Pesa name") ?? "", row.Text("Tel") ?? "", row.Text("Second tel") ?? "", "Active", accountDate,
            category, estate.Id, row.Text("House no.") ?? "", row.Text("Road") ?? "", period, row.Number("Charges") ?? estate.Charges,
            row.Date("Last pay date") ?? accountDate, row.Number("Opening balance") ?? 0, row.YesNo("SMS allowed") ?? true,
            row.YesNo("WhatsApp allowed") ?? false, month, row.Text("ID number") ?? "", row.Whole("First payment year"), row.Text("Pickup day") ?? "");
    }
}
