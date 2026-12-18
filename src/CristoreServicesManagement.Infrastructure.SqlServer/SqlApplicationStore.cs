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
        var permissions = await c.QueryAsync<string>(new CommandDefinition("SELECT Permission FROM app.UserPermissions WHERE UserId=@userId", new { userId }, cancellationToken: ct));
        return new(user.Id, user.Username, permissions.ToArray(), user.RoleName, MustChangePassword: user.MustChangePassword);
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
    public async Task<IReadOnlyList<AccountView>> VisibleUsers(long actorId, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return (await c.QueryAsync<AccountView>(new CommandDefinition(
            "SELECT Id,Username,RoleName FROM app.Users WHERE IsProtectedAdministrator=0 OR Id=@actorId ORDER BY Username", new { actorId }, cancellationToken: ct))).AsList();
    }
    public async Task AuditLogout(Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,N'Logout',N'User',@Id,N'Session ended',@now,@CorrelationId)", new { actor.Id, actor.CorrelationId, now = clock.GetUtcNow().UtcDateTime }, cancellationToken: ct));
    }
    public async Task<IReadOnlyList<EstateView>> Estates(CancellationToken ct)
    {
        await using var c = await Open(ct);
        return (await c.QueryAsync<EstateView>(new CommandDefinition("SELECT TOP (200) Id,Code,Name,DefaultCharge FROM app.Estates ORDER BY Id DESC", cancellationToken: ct))).AsList();
    }
    public async Task<EstateView> CreateEstate(EstateInput input, Actor actor, CancellationToken ct)
    {
        Rules.Text(input.Code, "Code", 30); Rules.Text(input.Name, "Name", 150); Rules.Amount(input.DefaultCharge, true);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var estate = await c.QuerySingleAsync<EstateView>(new CommandDefinition("INSERT app.Estates(Code,Name,DefaultCharge) OUTPUT INSERTED.Id,INSERTED.Code,INSERTED.Name,INSERTED.DefaultCharge VALUES(@Code,@Name,@DefaultCharge)", new { Code = input.Code.Trim().ToUpperInvariant(), Name = input.Name.Trim(), input.DefaultCharge }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,N'EstateCreated',N'Estate',@entityId,@details,@now,@CorrelationId)", new { actor.Id, entityId = estate.Id, details = System.Text.Json.JsonSerializer.Serialize(estate), now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct); return estate;
    }
    public async Task<IReadOnlyList<CustomerView>> Customers(CancellationToken ct)
    {
        await using var c = await Open(ct);
        return (await c.QueryAsync<CustomerView>(new CommandDefinition("SELECT TOP (200) Id,AccountNumber,EstateId,Name,Contact,BillingStartDate FROM app.Customers ORDER BY Id DESC", cancellationToken: ct))).AsList();
    }
    public async Task<CustomerView> CreateCustomer(CustomerInput input, Actor actor, CancellationToken ct)
    {
        Rules.Text(input.Name, "Name", 150); Rules.Text(input.Contact, "Contact", 100); Rules.Text(input.OpeningReason, "Opening reason", 500);
        var today = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Africa/Nairobi")).Date;
        Rules.Amount(input.OpeningAmount); Rules.BusinessDate(input.OpeningDate, today);
        Rules.BusinessDate(input.BillingStartDate, today, true);
        if (input.EstateId <= 0 || input.Currency is null || !System.Text.RegularExpressions.Regex.IsMatch(input.Currency, "^[A-Z]{3}$")) throw new ArgumentException("Select an estate and a three-letter uppercase currency.");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var id = await c.QuerySingleAsync<long>(new CommandDefinition("INSERT app.Customers(EstateId,Name,Contact,BillingStartDate) OUTPUT INSERTED.Id VALUES(@EstateId,@Name,@Contact,@BillingStartDate)", new { input.EstateId, Name = input.Name.Trim(), input.Contact, input.BillingStartDate }, tx, cancellationToken: ct));
        var now = clock.GetUtcNow().UtcDateTime;
        await c.ExecuteAsync(new CommandDefinition("INSERT app.OpeningBalances(CustomerId,Amount,BusinessDate,Currency,Reason,Provenance,ActorId,RecordedUtc,CorrelationId) VALUES(@id,@OpeningAmount,@OpeningDate,@Currency,@OpeningReason,N'Synthetic test fixture',@actorId,@now,@CorrelationId)", new { id, input.OpeningAmount, input.OpeningDate, input.Currency, input.OpeningReason, actorId = actor.Id, now, actor.CorrelationId }, tx, cancellationToken: ct));
        var customer = await c.QuerySingleAsync<CustomerView>(new CommandDefinition("SELECT Id,AccountNumber,EstateId,Name,Contact,BillingStartDate FROM app.Customers WHERE Id=@id", new { id }, tx, cancellationToken: ct));
        var details = System.Text.Json.JsonSerializer.Serialize(new { customer, input.OpeningAmount, input.OpeningDate, input.Currency, input.OpeningReason, Provenance = "Synthetic test fixture" });
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@actorId,N'CustomerRegisteredWithOpening',N'Customer',@id,@details,@now,@CorrelationId)", new { actorId = actor.Id, id, details, now, actor.CorrelationId }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct); return customer;
    }
    public async Task<CustomerDetail?> Customer(long id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        using var results = await c.QueryMultipleAsync(new CommandDefinition("SELECT Id,AccountNumber,EstateId,Name,Contact,BillingStartDate FROM app.Customers WHERE Id=@id; SELECT o.CustomerId,o.Amount,o.BusinessDate,o.Currency,o.Reason,o.Provenance,CASE WHEN u.IsProtectedAdministrator=1 THEN N'Protected account' ELSE u.Username END AS Actor,o.RecordedUtc,o.CorrelationId FROM app.OpeningBalances o JOIN app.Users u ON u.Id=o.ActorId WHERE o.CustomerId=@id;", new { id }, cancellationToken: ct));
        var customer = await results.ReadSingleOrDefaultAsync<CustomerView>();
        var opening = await results.ReadSingleOrDefaultAsync<OpeningView>();
        return customer is null || opening is null ? null : new(customer, opening);
    }
}
