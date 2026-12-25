using System.Data.Common;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

internal sealed record ReminderSource(int RowId, string Account, string Name, string? Contact, string? Status,
    bool? SmsAllowed, int Year, int Copies, decimal Balance, decimal Paid, bool? WhatsAppAllowed, string? SystemAccountNo = null);
internal sealed record ReminderCustomerSource(int CustomerId, string Account, string Name, string? Contact, string Status,
    int? EstateId, string? EstateName, string? HouseNo, string? Road, int PaymentPeriod, bool SmsAllowed, bool WhatsAppAllowed,
    int? RowId, int Copies, decimal? Balance, decimal? Paid, string? SystemAccountNo = null);

public sealed partial class SqlBillingStore
{
    private const string SelectedIdsSql = """
        DECLARE @idsDocument xml=CONVERT(xml,@idsXml);
        DECLARE @selected TABLE(id int NOT NULL PRIMARY KEY);
        INSERT @selected(id) SELECT n.v.value('(text())[1]','int') FROM @idsDocument.nodes('/ids/i') n(v);
        """;

    internal static async Task<IReadOnlyList<ReminderSource>> ReminderSources(SqlConnection c, DbTransaction tx, int[] ids, DateTime today, CancellationToken ct) =>
        (await c.QueryAsync<ReminderSource>(new CommandDefinition(SelectedIdsSql + Environment.NewLine + MonthlyCte + """

            SELECT b.idbalance AS RowId,b.account AS Account,ISNULL(c.name,'') AS Name,c.contact1 AS Contact,c.status AS Status,
                c.smsallowed AS SmsAllowed,b.[year] AS Year,
                (SELECT COUNT(*) FROM dbo.balance d WHERE d.account=b.account AND d.[year]=b.[year]) AS Copies,
                ISNULL(x.Balance,0) AS Balance,ISNULL(x.Paid,0) AS Paid,c.whatsappallowed AS WhatsAppAllowed,c.SystemAccountNo AS SystemAccountNo
            FROM dbo.balance b LEFT JOIN dbo.customer c ON c.account=b.account LEFT JOIN x ON x.RowId=b.idbalance
            WHERE b.idbalance IN (SELECT id FROM @selected)
            """, new { idsXml = IdsXml(ids), year = today.Year, currentYear = today.Year, upTo = today.Month,
                estateId = (int?)null, period = (int?)null, pattern = StoreSql.Search(null) }, tx, cancellationToken: ct, commandTimeout: 120))).AsList();

    /// <summary>M25: current-year billing rows of Active customers who owe today, oldest row first.</summary>
    internal static async Task<int[]> OwingRows(SqlConnection c, DbTransaction tx, DateTime today, CancellationToken ct) =>
        (await c.QueryAsync<int>(new CommandDefinition(MonthlyCte + Environment.NewLine + "SELECT x.RowId FROM x WHERE x.Balance > 0 ORDER BY x.RowId",
            new { year = today.Year, currentYear = today.Year, upTo = today.Month, estateId = (int?)null, period = (int?)null, pattern = StoreSql.Search(null) },
            tx, cancellationToken: ct, commandTimeout: 120))).ToArray();

    internal static string IdsXml(int[] ids) => "<ids>" + string.Concat(ids.Select(id => "<i>" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) + "</i>")) + "</ids>";

    internal static async Task<IReadOnlyList<ReminderCustomerSource>> ReminderCustomers(SqlConnection c, DbTransaction tx,
        DateTime today, int[]? ids, int? estate, string? road, string? search, int? period, string? status, CancellationToken ct)
    {
        // Reuse the financial expression unchanged, while displaying saved inactive members too.
        var cte = MonthlyCte.Replace("(@year<@currentYear OR c.status='Active')", "1=1", StringComparison.Ordinal);
        return (await c.QueryAsync<ReminderCustomerSource>(new CommandDefinition(SelectedIdsSql + Environment.NewLine + cte + """

            SELECT c.idcustomer AS CustomerId,c.account AS Account,c.name AS Name,c.contact1 AS Contact,c.status AS Status,
                c.estateid AS EstateId,e.estate AS EstateName,c.gate_house_no AS HouseNo,c.CustomerRd AS Road,
                ISNULL(c.paymentperiod,1) AS PaymentPeriod,ISNULL(c.smsallowed,0) AS SmsAllowed,ISNULL(c.whatsappallowed,0) AS WhatsAppAllowed,
                CASE WHEN n.Copies=1 THEN r.RowId END AS RowId,n.Copies,
                CASE WHEN n.Copies=1 THEN r.Balance END AS Balance,CASE WHEN n.Copies=1 THEN r.Paid END AS Paid,c.SystemAccountNo AS SystemAccountNo
            FROM dbo.customer c LEFT JOIN dbo.estate e ON e.id=c.estateid
            CROSS APPLY(SELECT COUNT(*) AS Copies FROM dbo.balance b WHERE b.account=c.account AND b.[year]=@year) n
            OUTER APPLY(SELECT TOP (1) x.RowId,x.Balance,x.Paid FROM x WHERE x.Account=c.account ORDER BY x.RowId) r
            WHERE (@idsXml IS NULL OR c.idcustomer IN (SELECT id FROM @selected))
                AND (@location IS NULL OR c.estateid=@location) AND (@road IS NULL OR LTRIM(RTRIM(c.CustomerRd))=@road)
                AND (@customerPeriod IS NULL OR ISNULL(c.paymentperiod,1)=@customerPeriod) AND (@status IS NULL OR c.status=@status)
                AND (@customerPattern IS NULL OR c.name LIKE @customerPattern OR c.account LIKE @customerPattern OR c.contact1 LIKE @customerPattern OR c.gate_house_no LIKE @customerPattern)
            ORDER BY e.estate,c.gate_house_no,c.name,c.account,c.idcustomer
            """, new { year = today.Year, currentYear = today.Year, upTo = today.Month,
                estateId = (int?)null, period = (int?)null, pattern = StoreSql.Search(null), idsXml = ids is null ? null : IdsXml(ids),
                location = estate, road = StoreSql.Ansi(road, 150), customerPeriod = period, status = StoreSql.Ansi(status, 45), customerPattern = StoreSql.Search(search) },
            tx, cancellationToken: ct, commandTimeout: 120))).AsList();
    }
}
