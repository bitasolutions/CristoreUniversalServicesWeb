using System.Data.Common;
using System.Globalization;
using ClosedXML.Excel;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M34: Excel import for new-company onboarding (docs/superpowers/specs/2026-12-29-excel-import-design.md). The desktop import
/// (Frm/Client/CustomerList, ExcelDataReader) saved rows unchecked and without balance rows; here every row runs through the same
/// create code as the forms, inside one transaction with a savepoint per row. A check always rolls back; a save commits only
/// when no row failed, so a file is fully saved or not at all.
/// </summary>
public sealed partial class SqlImportStore(ITenantConnectionFactory connections, TimeProvider clock) : IImportStore
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public const int MaxRows = 5000;
    /// <summary>The template's example row (row 2) is skipped while its name still ends with this marker.</summary>
    public const string ExampleMarker = "(ignored on import)";

    /// <summary>A cell that cannot be read as its column needs; Column names the template header.</summary>
    private sealed class CellException(string column, string message) : ArgumentException(message)
    {
        public string Column { get; } = column;
    }

    /// <summary>Header text as matched: lower case, no dots or asterisks, single spaces.</summary>
    private static string Key(string header) =>
        string.Join(' ', header.Replace(".", "").Replace("*", "").Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static XLWorkbook OpenBook(ImportFile? file)
    {
        if (file is null || string.IsNullOrWhiteSpace(file.Content)) throw new ArgumentException("Choose the .xlsx file to import.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(file.Content); }
        catch (FormatException) { throw new ArgumentException("The file could not be read. Upload the .xlsx template."); }
        if (bytes.Length > MaxBytes) throw new ArgumentException("The file is larger than 5 MB.");
        try { return new XLWorkbook(new MemoryStream(bytes)); }
        catch (Exception) { throw new ArgumentException("The file could not be read. Upload the .xlsx template."); }
    }

    /// <summary>One data row: reads cells by template header and throws <see cref="CellException"/> for a bad value.</summary>
    private sealed class Row(IXLWorksheet ws, int number, IReadOnlyDictionary<string, int> columns)
    {
        public int Line => number;
        private IXLCell? Cell(string header) => columns.TryGetValue(Key(header), out var c) ? ws.Cell(number, c) : null;

        public bool IsEmpty => columns.Values.All(c => Blank(ws.Cell(number, c)));
        private static bool Blank(IXLCell cell) => cell.Value.IsBlank || (cell.Value.IsText && string.IsNullOrWhiteSpace(cell.Value.GetText()));

        /// <summary>Trimmed text; numbers without a decimal part are written without one (a tel typed as 712345678).</summary>
        public string? Text(string header)
        {
            var cell = Cell(header);
            if (cell is null || Blank(cell)) return null;
            var v = cell.Value;
            if (v.IsNumber) return v.GetNumber().ToString("0.##########", CultureInfo.InvariantCulture);
            if (v.IsDateTime) return v.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (v.IsBoolean) return v.GetBoolean() ? "Yes" : "No";
            return v.IsText ? v.GetText().Trim() : cell.GetString().Trim();
        }

        public decimal? Number(string header)
        {
            var cell = Cell(header);
            if (cell is null || Blank(cell)) return null;
            if (cell.Value.IsNumber) return (decimal)cell.Value.GetNumber();
            var text = (Text(header) ?? "").Replace(",", "");
            return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)
                ? d : throw new CellException(header, $"{header} must be a number.");
        }

        public int? Whole(string header) =>
            Number(header) is not { } d ? null
            : d == decimal.Truncate(d) && d is >= int.MinValue and <= int.MaxValue ? (int)d
            : throw new CellException(header, $"{header} must be a whole number.");

        private static readonly string[] DateFormats = ["yyyy-MM-dd", "yyyy-M-d", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "yyyy/MM/dd"];

        public DateTime? Date(string header)
        {
            var cell = Cell(header);
            if (cell is null || Blank(cell)) return null;
            var v = cell.Value;
            if (v.IsDateTime) return v.GetDateTime().Date;
            if (v.IsNumber)
            {
                var n = v.GetNumber();
                if (n is > 0 and < 2958466) return DateTime.FromOADate(n).Date;
            }
            return DateTime.TryParseExact(Text(header), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.Date : throw new CellException(header, $"{header} must be a date, e.g. 2026-12-29.");
        }

        public bool? YesNo(string header) => Text(header)?.ToLowerInvariant() switch
        {
            null => null,
            "yes" or "y" or "true" or "1" => true,
            "no" or "n" or "false" or "0" => false,
            _ => throw new CellException(header, $"{header} must be Yes or No.")
        };
    }

    /// <summary>
    /// Reads the sheet, then runs <paramref name="prepare"/>'s row handler for every non-empty row inside one transaction, one
    /// savepoint per row. Validation errors (ArgumentException, ConcurrencyConflictException) are collected per row; anything else
    /// aborts the import. Commits only when <paramref name="save"/> and no row failed.
    /// </summary>
    private async Task<ImportResult> Run(ImportFile file, bool save, string sheet, string[] headers, string[] required, string exampleHeader,
        Func<SqlConnection, DbTransaction, Task<Func<Row, Task>>> prepare, CancellationToken ct)
    {
        using var book = OpenBook(file);
        if (!book.TryGetWorksheet(sheet, out var ws)) throw new ArgumentException($"The file has no \"{sheet}\" sheet. Use the downloaded template.");
        var columns = new Dictionary<string, int>();
        var headerRow = ws.Row(1);
        foreach (var cell in headerRow.CellsUsed())
        {
            var key = Key(cell.GetString());
            if (key.Length > 0 && headers.Any(h => Key(h) == key)) columns.TryAdd(key, cell.Address.ColumnNumber);
        }
        var errors = required.Where(h => !columns.ContainsKey(Key(h))).Select(h => new ImportError(1, h, $"The {h} column is missing. Use the downloaded template.")).ToList();
        if (errors.Count > 0) return new(0, errors, 0);

        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        var rows = Enumerable.Range(2, Math.Max(0, last - 1)).Select(n => new Row(ws, n, columns)).Where(r => !r.IsEmpty && !IsExample(r, exampleHeader)).ToList();
        if (rows.Count > MaxRows) throw new ArgumentException($"The file has {rows.Count} rows; import at most {MaxRows} at a time.");

        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var handle = await prepare(c, tx);
        foreach (var row in rows)
        {
            await tx.SaveAsync("importrow", ct);
            try { await handle(row); }
            catch (Exception ex) when (ex is ArgumentException or ConcurrencyConflictException)
            {
                await tx.RollbackAsync("importrow", ct);
                errors.Add(new(row.Line, ex is CellException cell ? cell.Column : "", ex.Message));
            }
        }
        if (save && errors.Count == 0)
        {
            await tx.CommitAsync(ct);
            return new(rows.Count, errors, rows.Count);
        }
        await tx.RollbackAsync(ct);
        return new(rows.Count, errors, 0);
    }

    private static bool IsExample(Row row, string header) => row.Text(header)?.EndsWith(ExampleMarker, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Writes the greyed example row (row 2) of a template.</summary>
    private static void Example(IXLWorksheet ws, params object?[] values)
    {
        for (var i = 0; i < values.Length; i++) if (values[i] is { } v) ws.Cell(2, i + 1).Value = XLCellValue.FromObject(v);
        ws.Row(2).Style.Font.Italic = true;
        ws.Row(2).Style.Font.FontColor = XLColor.Gray;
    }

    /// <summary>A template workbook: one data sheet with bold, frozen headers; <paramref name="textColumns"/> keep leading zeros.</summary>
    private static (XLWorkbook Book, IXLWorksheet Sheet) Template(string sheet, string[] headers, params string[] textColumns)
    {
        var book = new XLWorkbook();
        var ws = book.AddWorksheet(sheet);
        for (var i = 0; i < headers.Length; i++)
        {
            ws.Cell(1, i + 1).Value = headers[i];
            if (textColumns.Contains(headers[i])) ws.Column(i + 1).Style.NumberFormat.Format = "@";
        }
        ws.Row(1).Style.Font.Bold = true;
        ws.SheetView.FreezeRows(1);
        ws.Columns(1, headers.Length).Width = 18;
        return (book, ws);
    }

    private static byte[] Bytes(XLWorkbook book)
    {
        using (book)
        using (var stream = new MemoryStream())
        {
            book.SaveAs(stream);
            return stream.ToArray();
        }
    }
}
