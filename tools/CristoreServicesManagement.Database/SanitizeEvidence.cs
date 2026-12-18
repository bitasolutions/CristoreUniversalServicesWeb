using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;

internal static class SanitizeEvidence
{
    private const string Snapshot = "CristoreServicesManagement_LegacySnapshot_20261218";
    private const string Target = "CristoreServicesManagement_LegacyAnonymized_20261218";
    private static readonly Dictionary<string, string> Tokens = new(StringComparer.Ordinal);
    private static string Quote(string name) => "[" + name.Replace("]", "]]") + "]";
    private static string Token(string value)
    {
        if (Tokens.TryGetValue(value, out var token)) return token;
        var number = Tokens.Count + 1;
        if (number >= 1_679_616) throw new InvalidOperationException("Token space exhausted.");
        const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        var digits = new char[4];
        for (var i = 3; i >= 0; i--) { digits[i] = alphabet[number % 36]; number /= 36; }
        token = "X" + new string(digits); Tokens.Add(value, token); return token;
    }
    private static string Sanitize(string table, string column, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        var col = column.ToLowerInvariant();
        // Only explicitly classified operational values survive. All other text is tokenized.
        if (col is "status" or "state" or "category" or "role" && new[] { "active", "inactive", "cash", "credit", "admin", "administrator", "user", "disabled", "true", "false", "0", "1" }.Contains(value.ToLowerInvariant())) return value;
        if (col is "firstpaymentmonth" or "paidmonth" or "month" or "monthyear" or "firstquarter" or "secondquarter" or "thirdquarter" or "fourthquarter" or "firsthalf" or "secondhalf")
            if (Regex.IsMatch(value, @"^[0-9/\- .]+$") || DateTime.TryParseExact(value, ["MMMM", "MMM", "MMMM yyyy", "MMM yyyy", "yyyy-MM", "MM/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return value;
        if (col is "date" or "transaction_date" or "transaction_time" or "queueddate" or "licensedate" or "trxTime")
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return value;
        if (table.Equals("PendingBalances_new", StringComparison.OrdinalIgnoreCase) && col == "charges" && decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _)) return value;
        if (table.Equals("tblWhatsAppSending", StringComparison.OrdinalIgnoreCase) && col == "customerid" && long.TryParse(value, out _)) return value;
        if (table.Equals("user", StringComparison.OrdinalIgnoreCase) && col == "password") return "RESET_REQUIRED";
        return Token(value);
    }
    public static async Task<int> Run(string[] args)
    {
        if (args.Length != 4 || args[3] != "--isolated-evidence") throw new ArgumentException("Usage: sanitize <schema.sql> <output-directory> --isolated-evidence; set CRISTORE_EVIDENCE_CONNECTION to the read-only evidence snapshot.");
        var settings = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CRISTORE_EVIDENCE_CONNECTION") ?? throw new InvalidOperationException("Set CRISTORE_EVIDENCE_CONNECTION."));
        if (!settings.InitialCatalog.Equals(Snapshot, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Only the designated read-only legacy snapshot is permitted.");
        await using var source = new SqlConnection(settings.ConnectionString); await source.OpenAsync();
        if (await source.QuerySingleAsync<string>("SELECT CONVERT(nvarchar(20),DATABASEPROPERTYEX(DB_NAME(),'Updateability'))") != "READ_ONLY") throw new InvalidOperationException("Snapshot must be read-only.");
        settings.InitialCatalog = "master";
        await using var master = new SqlConnection(settings.ConnectionString); await master.OpenAsync();
        if (await master.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.databases WHERE name=@Target", new { Target }) != 0) throw new InvalidOperationException("Anonymized target already exists; refusing overwrite.");
        await master.ExecuteAsync($"CREATE DATABASE {Quote(Target)} COLLATE SQL_Latin1_General_CP1_CI_AS", commandTimeout: 120);
        settings.InitialCatalog = Target;
        await using var target = new SqlConnection(settings.ConnectionString); await target.OpenAsync();
        var schema = (await File.ReadAllTextAsync(args[1])).TrimStart('\uFEFF');
        foreach (var batch in Regex.Split(schema, @"^\s*GO\s*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (!string.IsNullOrWhiteSpace(batch)) await target.ExecuteAsync(batch, commandTimeout: 120);
        var tables = await source.QueryAsync<(string SchemaName, string TableName)>("SELECT SCHEMA_NAME(schema_id),name FROM sys.tables WHERE is_ms_shipped=0 ORDER BY schema_id,name");
        var metrics = new List<object>();
        foreach (var (schemaName, tableName) in tables)
        {
            var qualified = Quote(schemaName) + "." + Quote(tableName);
            var data = new DataTable();
            using (var adapter = new SqlDataAdapter($"SELECT * FROM {qualified}", source)) { adapter.SelectCommand.CommandTimeout = 120; adapter.Fill(data); }
            foreach (DataRow row in data.Rows)
                foreach (DataColumn column in data.Columns)
                {
                    if (row.IsNull(column)) continue;
                    if (column.DataType == typeof(string)) row[column] = Sanitize(tableName, column.ColumnName, (string)row[column]);
                    if (column.DataType == typeof(byte[])) row[column] = Array.Empty<byte>();
                    if (tableName == "tblsmssettings" && column.ColumnName == "pin") row[column] = 0;
                    if (tableName is "customer" or "customer_01" && column.ColumnName.ToLowerInvariant() is "smsallowed" or "whatsappallowed" or "smsgatewayallowed") row[column] = false;
                    if (tableName == "company_details" && column.DataType == typeof(bool) && column.ColumnName != "CurrentMonthAsStartMonth") row[column] = false;
                    if (tableName == "tblWhatsAppSending" && column.ColumnName == "IsSent") row[column] = true;
                }
            using var bulk = new SqlBulkCopy(target, SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.KeepNulls | SqlBulkCopyOptions.CheckConstraints, null) { DestinationTableName = qualified, BatchSize = 5000, BulkCopyTimeout = 180 };
            foreach (DataColumn col in data.Columns) bulk.ColumnMappings.Add(col.ColumnName, col.ColumnName);
            await bulk.WriteToServerAsync(data);
            var count = await target.QuerySingleAsync<long>($"SELECT COUNT_BIG(*) FROM {qualified}");
            if (count != data.Rows.Count) throw new InvalidOperationException($"Row count mismatch for {qualified}.");
            var numeric = await source.QueryAsync<string>("SELECT c.name FROM sys.columns c JOIN sys.types t ON t.user_type_id=c.user_type_id WHERE c.object_id=OBJECT_ID(@qualified) AND t.name IN ('decimal','numeric','money','smallmoney','float','real')", new { qualified });
            var totals = new Dictionary<string, string>();
            foreach (var column in numeric)
            {
                var sql = $"SELECT COALESCE(CONVERT(varchar(100),SUM(CONVERT(decimal(38,6),{Quote(column)}))),'<null>') FROM {qualified}";
                var before = await source.QuerySingleAsync<string>(sql); var after = await target.QuerySingleAsync<string>(sql);
                if (before != after) throw new InvalidOperationException($"Financial total mismatch: {qualified}.{column}");
                totals[column] = after;
            }
            metrics.Add(new { Schema = schemaName, Table = tableName, Rows = count, FinancialTotals = totals });
            Console.WriteLine($"Sanitized {qualified}: {count} rows; financial aggregates verified.");
        }
        // Target never received raw identifying text. Do not restore jobs or carry over login credentials.
        await target.ExecuteAsync("DBCC CHECKDB WITH NO_INFOMSGS", commandTimeout: 180);
        Directory.CreateDirectory(args[2]);
        await File.WriteAllTextAsync(Path.Combine(args[2], "sanitization-report.json"), JsonSerializer.Serialize(new { Source = Snapshot, Target, CapturedUtc = DateTime.UtcNow, TokenCount = Tokens.Count, Method = "Fresh schema plus sanitized bulk copy. Shared in-memory nonreversible lookup tokens for nonempty unclassified text; no token map exported. Typed financial values/dates/internal numeric IDs retained. Raw message bodies and binary images removed; credentials reset; outbound flags disabled. Retained financial histories require custodian review for residual identification risk.", Tables = metrics }, new JsonSerializerOptions { WriteIndented = true }));
        await target.CloseAsync();
        SqlConnection.ClearPool(target);
        await master.ExecuteAsync($"ALTER DATABASE {Quote(Target)} SET READ_ONLY", commandTimeout: 120);
        Tokens.Clear();
        Console.WriteLine("Sanitized database is read-only. Produce and restore-verify its checksum backup before handover.");
        return 0;
    }
}
