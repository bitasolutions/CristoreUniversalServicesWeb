using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

public class SqlPermissionsTests
{
    [SqlFact]
    public async Task RuntimeRoleCannotRewriteOrDeleteOpeningsAndAudit()
    {
        await using var host = new TestHost();
        await using var db = host.Database(); await db.OpenAsync();
        await db.ExecuteAsync("IF DATABASE_PRINCIPAL_ID(N'CristoreRoleProbe') IS NULL BEGIN CREATE USER CristoreRoleProbe WITHOUT LOGIN; ALTER ROLE app_runtime ADD MEMBER CristoreRoleProbe; END");
        foreach (var sql in new[] { "UPDATE app.OpeningBalances SET Reason=N'tampered'", "DELETE app.OpeningBalances", "UPDATE app.AuditEvents SET Details=N'tampered'", "DELETE app.AuditEvents", "UPDATE app.Users SET RoleName=N'admin'" })
        {
            await db.ExecuteAsync("EXECUTE AS USER=N'CristoreRoleProbe'");
            try { var exception = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(sql)); Assert.Equal(sql.StartsWith("UPDATE app.Users", StringComparison.Ordinal) ? 230 : 229, exception.Number); }
            finally { await db.ExecuteAsync("REVERT"); }
        }
    }
}
