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
        // M07 grants UPDATE on app.Users (RoleName, Enabled) only: passwords, stamps, usernames and protection stay out of reach (230 = column denied).
        foreach (var sql in new[] { "UPDATE app.OpeningBalances SET Reason=N'tampered'", "DELETE app.OpeningBalances", "UPDATE app.AuditEvents SET Details=N'tampered'", "DELETE app.AuditEvents",
                     "DELETE app.Users", "UPDATE app.Users SET PasswordHash=N'tampered'", "UPDATE app.Users SET SecurityStamp=N'tampered'", "UPDATE app.Users SET Username=N'tampered'",
                     "UPDATE app.Users SET IsProtectedAdministrator=0", "UPDATE app.Users SET MustChangePassword=0" })
        {
            await db.ExecuteAsync("EXECUTE AS USER=N'CristoreRoleProbe'");
            try { var exception = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(sql)); Assert.Equal(sql.StartsWith("UPDATE app.Users", StringComparison.Ordinal) ? 230 : 229, exception.Number); }
            finally { await db.ExecuteAsync("REVERT"); }
        }
        // Granted writes are still bound by the triggers: peter's role and the built-in roles are permanent.
        foreach (var sql in new[] { "UPDATE app.Users SET RoleName=N'user' WHERE Username=N'peter'", "UPDATE app.Users SET Enabled=0 WHERE Username=N'peter'",
                     "UPDATE app.Roles SET Name=N'Boss' WHERE Code=N'admin'", "UPDATE app.Roles SET Name=N'Staff' WHERE Code=N'user'" })
        {
            await db.ExecuteAsync("EXECUTE AS USER=N'CristoreRoleProbe'");
            try { var exception = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(sql)); Assert.Contains(exception.Number, new[] { 50000, 547 }); } // trigger or CK_Users_ProtectedAdmin
            finally { await db.ExecuteAsync("REVERT"); }
        }
    }
}
