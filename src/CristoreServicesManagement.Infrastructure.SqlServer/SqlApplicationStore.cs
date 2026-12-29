using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using CristoreServicesManagement.Application.Tenancy;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

public sealed class SqlApplicationStore : IApplicationStore
{
    private readonly string? connectionString;
    private readonly ITenantConnectionFactory? connections;
    private readonly TimeProvider clock;

    // Retained for explicit legacy operator/test callers; HTTP always uses the tenant factory.
    public SqlApplicationStore(string connectionString, TimeProvider clock)
    { this.connectionString = connectionString; this.clock = clock; }

    public SqlApplicationStore(ITenantConnectionFactory connections, TimeProvider clock)
    { this.connections = connections; this.clock = clock; }

    private async Task<SqlConnection> Open(CancellationToken ct)
    {
        if (connections is not null) return (SqlConnection)await connections.OpenAsync(ct);
        if (!ApplicationDatabase.IsAllowed(new SqlConnectionStringBuilder(connectionString).InitialCatalog))
            throw new InvalidOperationException("Configure the approved universal database or the isolated CristoreServicesManagement_Test database.");
        var c = new SqlConnection(connectionString);
        try { await c.OpenAsync(ct); return c; } catch { await c.DisposeAsync(); throw; }
    }
    public async Task<UserRecord?> FindUser(string username, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await c.QuerySingleOrDefaultAsync<UserRecord>(new CommandDefinition(
            "SELECT Id,Username,PasswordHash,Enabled,FailedAttempts,LockedUntilUtc,SecurityStamp,RoleName,MustChangePassword,IsProtectedAdministrator FROM app.Users WHERE Username=@username", new { username }, cancellationToken: ct));
    }
    public async Task<SessionView?> GetSession(long userId, string securityStamp, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var user = await c.QuerySingleOrDefaultAsync<UserRecord>(new CommandDefinition(
            "SELECT Id,Username,PasswordHash,Enabled,FailedAttempts,LockedUntilUtc,SecurityStamp,RoleName,MustChangePassword,IsProtectedAdministrator FROM app.Users WHERE Id=@userId AND SecurityStamp=@securityStamp AND Enabled=1", new { userId, securityStamp }, cancellationToken: ct));
        if (user is null || user.LockedUntilUtc > clock.GetUtcNow().UtcDateTime) return null;
        // M07 live role permissions: the role's defaults plus the user's individual extras (re-read on every request).
        var permissions = await c.QueryAsync<string>(new CommandDefinition(
            "SELECT Permission FROM app.UserPermissions WHERE UserId=@userId UNION SELECT Permission FROM app.RolePermissions WHERE RoleCode=@RoleName",
            new { userId, user.RoleName }, cancellationToken: ct));
        // Owner, 27 Dec 2026: the name shown in the top bar is the company's own (Company settings); TenantSession.Bind falls
        // back to the platform registry name when it is blank. Only Name is set here; Bind fills in the tenant id and code.
        var company = await c.QueryFirstOrDefaultAsync<string?>(new CommandDefinition(
            "IF OBJECT_ID(N'dbo.company_details', N'U') IS NOT NULL SELECT TOP (1) NULLIF(LTRIM(RTRIM(name)), '') FROM dbo.company_details ORDER BY idcompany",
            cancellationToken: ct));
        return new(user.Id, user.Username, permissions.ToArray(), user.RoleName, company is null ? null : new(Guid.Empty, "", company),
            user.MustChangePassword, user.IsProtectedAdministrator && !user.MustChangePassword);
    }
    public async Task<bool> RecordLogin(UserRecord user, bool success, string correlationId, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var current = await c.QuerySingleAsync<UserRecord>(new CommandDefinition(
            "SELECT Id,Username,PasswordHash,Enabled,FailedAttempts,LockedUntilUtc,SecurityStamp,RoleName,MustChangePassword,IsProtectedAdministrator FROM app.Users WITH (UPDLOCK,HOLDLOCK) WHERE Id=@Id", new { user.Id }, tx, cancellationToken: ct));
        var now = clock.GetUtcNow().UtcDateTime;
        var allowed = current.Enabled && !(current.LockedUntilUtc > now) && current.SecurityStamp == user.SecurityStamp && current.PasswordHash == user.PasswordHash;
        if (!allowed) { await tx.RollbackAsync(ct); return false; }
        var failures = success ? 0 : (current.LockedUntilUtc.HasValue ? 1 : current.FailedAttempts + 1);
        DateTime? lockedUntil = failures >= 5 ? now.AddMinutes(15) : null;
        await c.ExecuteAsync(new CommandDefinition("UPDATE app.Users SET FailedAttempts=@failures,LockedUntilUtc=@lockedUntil WHERE Id=@Id", new { failures, lockedUntil, user.Id }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,@action,N'User',@Id,N'Authentication attempt',@now,@correlationId)", new { user.Id, action = success ? "LoginSucceeded" : "LoginFailed", now, correlationId }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return success;
    }
    public async Task<bool> ChangeOwnPassword(UserRecord user, string newHash, string newStamp, Actor actor, CancellationToken ct)
    {
        if (actor.Id != user.Id) return false;
        await using var c = await Open(ct);
        return await c.QuerySingleAsync<bool>(new CommandDefinition("app.ChangeOwnPassword",
            new { ActorId = actor.Id, OldHash = user.PasswordHash, Stamp = user.SecurityStamp, NewHash = newHash, NewStamp = newStamp, actor.CorrelationId },
            commandType: System.Data.CommandType.StoredProcedure, cancellationToken: ct));
    }
    public async Task AuditLogout(Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,N'Logout',N'User',@Id,N'Session ended',@now,@CorrelationId)", new { actor.Id, actor.CorrelationId, now = clock.GetUtcNow().UtcDateTime }, cancellationToken: ct));
    }
    // M03 estates: canonical desktop dbo.estate (EstateService/frmEstate port). The prototype app.Estates
    // table is preserved untouched; only the prototype customer endpoints below still reference it.
    private const string EstateColumns = "id AS Id, estate_no AS Code, estate AS Name, start_no AS StartNo, charges AS Charges";
    private static DbString Ansi(string value, int length) => new() { Value = value, IsAnsi = true, Length = length };

    public async Task<IReadOnlyList<EstateView>> Estates(CancellationToken ct)
    {
        await using var c = await Open(ct);
        return (await c.QueryAsync<EstateView>(new CommandDefinition($"SELECT {EstateColumns} FROM dbo.estate ORDER BY estate_no", cancellationToken: ct))).AsList();
    }
    public async Task<EstateView?> Estate(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await c.QuerySingleOrDefaultAsync<EstateView>(new CommandDefinition($"SELECT {EstateColumns} FROM dbo.estate WHERE id=@id", new { id }, cancellationToken: ct));
    }
    public async Task<EstateView> CreateEstate(EstateInput input, Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var estate = await CreateEstateIn(c, tx, input, actor, ct);
        await tx.CommitAsync(ct); return estate;
    }
    /// <summary>M34: New estate on an open transaction (the Excel import runs every row through it).</summary>
    internal async Task<EstateView> CreateEstateIn(SqlConnection c, System.Data.Common.DbTransaction tx, EstateInput input, Actor actor, CancellationToken ct)
    {
        var v = EstateRules.Normalize(input.Code, input.Name, input.StartNo, input.Charges);
        await EnsureEstateUnique(c, tx, 0, v, ct);
        var id = await c.QuerySingleAsync<int>(new CommandDefinition(
            "INSERT dbo.estate(estate_no,estate,start_no,charges) VALUES(@Code,@Name,@StartNo,@Charges); SELECT CONVERT(int,SCOPE_IDENTITY());",
            new { Code = Ansi(v.Code, EstateRules.CodeMax), Name = Ansi(v.Name, EstateRules.NameMax), v.StartNo, v.Charges }, tx, cancellationToken: ct));
        var estate = await c.QuerySingleAsync<EstateView>(new CommandDefinition($"SELECT {EstateColumns} FROM dbo.estate WHERE id=@id", new { id }, tx, cancellationToken: ct));
        await AuditEstate(c, tx, actor, "EstateCreated", id, new { after = estate }, ct);
        return estate;
    }
    public async Task<EstateView?> UpdateEstate(int id, EstateUpdate update, Actor actor, CancellationToken ct)
    {
        if (update?.Original is null || update.Changes is null) throw new ArgumentException("Original and changed estate values are required.");
        var v = EstateRules.Normalize(update.Changes.Code, update.Changes.Name, update.Changes.StartNo, update.Changes.Charges);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await c.QuerySingleOrDefaultAsync<EstateView>(new CommandDefinition($"SELECT {EstateColumns} FROM dbo.estate WITH (UPDLOCK, HOLDLOCK) WHERE id=@id", new { id }, tx, cancellationToken: ct));
        if (before is null) { await tx.RollbackAsync(ct); return null; }
        // Desktop saved every column from the open form; a stale form could rewind start_no (customer numbering).
        var o = update.Original;
        if (!string.Equals(before.Code, o.Code, StringComparison.OrdinalIgnoreCase) || !string.Equals(before.Name, o.Name, StringComparison.OrdinalIgnoreCase)
            || before.StartNo != o.StartNo || before.Charges != o.Charges)
        { await tx.RollbackAsync(ct); throw new ConcurrencyConflictException("This estate was changed since you opened it. Reload it and try again."); }
        await EnsureEstateUnique(c, tx, id, v, ct);
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.estate SET estate_no=@Code,estate=@Name,start_no=@StartNo,charges=@Charges WHERE id=@id",
            new { id, Code = Ansi(v.Code, EstateRules.CodeMax), Name = Ansi(v.Name, EstateRules.NameMax), v.StartNo, v.Charges }, tx, cancellationToken: ct));
        var after = await c.QuerySingleAsync<EstateView>(new CommandDefinition($"SELECT {EstateColumns} FROM dbo.estate WHERE id=@id", new { id }, tx, cancellationToken: ct));
        await AuditEstate(c, tx, actor, "EstateUpdated", id, new { before, after }, ct);
        await tx.CommitAsync(ct); return after;
    }
    private static async Task EnsureEstateUnique(SqlConnection c, System.Data.Common.DbTransaction tx, int id, EstateRules.Values v, CancellationToken ct)
    {
        // Desktop checked the code only and counted the row being edited (so edits always failed). The database
        // collation is case-insensitive and both columns have unique indexes, which remain the final guard.
        var clash = await c.QueryFirstOrDefaultAsync<int?>(new CommandDefinition(
            "SELECT TOP (1) CASE WHEN estate_no=@Code THEN 1 ELSE 2 END AS Clash FROM dbo.estate WITH (UPDLOCK, HOLDLOCK) WHERE (estate_no=@Code OR estate=@Name) AND id<>@id ORDER BY Clash",
            new { id, Code = Ansi(v.Code, EstateRules.CodeMax), Name = Ansi(v.Name, EstateRules.NameMax) }, tx, cancellationToken: ct));
        if (clash == 1) throw new ArgumentException("Estate code is not unique.");
        if (clash == 2) throw new ArgumentException("Estate name is not unique.");
    }
    private async Task AuditEstate(SqlConnection c, System.Data.Common.DbTransaction tx, Actor actor, string action, int id, object details, CancellationToken ct) =>
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,@action,N'Estate',@entityId,@details,@now,@CorrelationId)",
            new { actor.Id, action, entityId = id, details = System.Text.Json.JsonSerializer.Serialize(details), now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId }, tx, cancellationToken: ct));
}
