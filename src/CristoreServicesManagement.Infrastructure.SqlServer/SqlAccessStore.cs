using System.Data.Common;
using System.Security.Cryptography;
using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M07 roles with default permissions and web user accounts (web-only; no desktop equivalent). Effective permissions are the
/// role's defaults plus individual extras, re-read on every request, so a change applies at the user's next request.
/// Admin is fixed with full access. A non-Admin user manager can only hand out, and only manage accounts within, the
/// permissions they hold themselves. Nobody edits their own account here, and the protected administrator is invisible to
/// everyone but himself and cannot be changed (database triggers and app.ResetUserPassword enforce this too).
/// </summary>
public sealed class SqlAccessStore(ITenantConnectionFactory connections, TimeProvider clock) : IAccessStore
{
    private const string RoleStale = "This role was changed since you opened it. Reload it and try again.";
    private const string UserStale = "This user was changed since you opened it. Reload it and try again.";

    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);
    private static string Token(object value) => Convert.ToBase64String(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)))[..22];

    // ---- Roles -------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<RoleView>> Roles(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var roles = await c.QueryAsync<RoleRow>(new CommandDefinition("SELECT Id, Code, Name FROM app.Roles", cancellationToken: ct));
        var perms = await RolePermissions(c, null, ct);
        var counts = (await c.QueryAsync<(string Code, int Users)>(new CommandDefinition(
            "SELECT RoleName, COUNT(*) FROM app.Users WHERE IsProtectedAdministrator=0 GROUP BY RoleName", cancellationToken: ct))).ToDictionary(x => x.Code, x => x.Users);
        return roles.Select(r => ToRoleView(r, perms, counts.GetValueOrDefault(r.Code)))
            .OrderBy(r => r.Code == AccessRules.AdminRole ? 0 : r.Code == AccessRules.UserRole ? 1 : 2).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<RoleView?> Role(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await LoadRole(c, null, id, ct);
    }

    public async Task<RoleView> CreateRole(RoleInput input, Actor actor, CancellationToken ct)
    {
        var name = AccessRules.RoleName(input?.Name);
        var permissions = AccessRules.Permissions(input?.Permissions, Permissions.All);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await EnsureRoleNameFree(c, tx, 0, name, ct);
        var code = "role-" + Guid.NewGuid().ToString("N")[..12];
        var id = await c.QuerySingleAsync<int>(new CommandDefinition(
            "INSERT app.Roles(Code, Name) VALUES(@code, @name); SELECT CONVERT(int, SCOPE_IDENTITY());", new { code, name }, tx, cancellationToken: ct));
        await WriteRolePermissions(c, tx, code, permissions, ct);
        var after = (await LoadRole(c, tx, id, ct))!;
        await Audit(c, tx, actor, "RoleCreated", "Role", id, new { after = Describe(after) }, ct);
        await tx.CommitAsync(ct);
        return after;
    }

    public async Task<RoleView?> UpdateRole(int id, RoleUpdate update, Actor actor, CancellationToken ct)
    {
        var x = update?.Changes ?? throw new ArgumentException("Role details are required.");
        var name = AccessRules.RoleName(x.Name);
        var permissions = AccessRules.Permissions(x.Permissions, Permissions.All);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadRole(c, tx, id, ct, locked: true);
        if (before is null) return null;
        if (before.IsAdmin) throw new ForbiddenOperationException("The Admin role always has full access and can't be changed.");
        if (update.Version != before.Version) throw new ConcurrencyConflictException(RoleStale);
        if (before.IsBuiltIn && name != before.Name) throw new ArgumentException($"The built-in {before.Name} role can't be renamed.");
        if (!string.Equals(name, before.Name, StringComparison.OrdinalIgnoreCase)) await EnsureRoleNameFree(c, tx, id, name, ct);
        if (name != before.Name)
            await c.ExecuteAsync(new CommandDefinition("UPDATE app.Roles SET Name=@name WHERE Id=@id", new { id, name }, tx, cancellationToken: ct));
        await WriteRolePermissions(c, tx, before.Code, permissions, ct);
        var after = (await LoadRole(c, tx, id, ct))!;
        await Audit(c, tx, actor, "RoleUpdated", "Role", id, new { before = Describe(before), after = Describe(after) }, ct);
        await tx.CommitAsync(ct);
        return after;
    }

    public async Task<bool> DeleteRole(int id, RoleDelete request, Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadRole(c, tx, id, ct, locked: true);
        if (before is null) return false;
        if (before.IsBuiltIn) throw new ForbiddenOperationException($"The built-in {before.Name} role can't be deleted.");
        if (request?.Version != before.Version) throw new ConcurrencyConflictException(RoleStale);
        var users = await c.QuerySingleAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM app.Users WITH (UPDLOCK, HOLDLOCK) WHERE RoleName=@Code", new { before.Code }, tx, cancellationToken: ct));
        if (users > 0) throw new ArgumentException($"{users} user{(users == 1 ? " has" : "s have")} this role. Move them to another role first.");
        await c.ExecuteAsync(new CommandDefinition("DELETE app.RolePermissions WHERE RoleCode=@Code; DELETE app.Roles WHERE Id=@id",
            new { before.Code, id }, tx, cancellationToken: ct));
        await Audit(c, tx, actor, "RoleDeleted", "Role", id, new { before = Describe(before) }, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static async Task<Dictionary<string, List<string>>> RolePermissions(SqlConnection c, DbTransaction? tx, CancellationToken ct) =>
        (await c.QueryAsync<(string Code, string Permission)>(new CommandDefinition("SELECT RoleCode, Permission FROM app.RolePermissions", transaction: tx, cancellationToken: ct)))
            .GroupBy(x => x.Code).ToDictionary(g => g.Key, g => g.Select(x => x.Permission).ToList());

    private static RoleView ToRoleView(RoleRow r, IReadOnlyDictionary<string, List<string>> perms, int users)
    {
        var isAdmin = r.Code == AccessRules.AdminRole;
        // Admin has no rows: it is shown with everything it can do. Others are listed in the canonical order.
        var list = isAdmin ? Permissions.All : Permissions.All.Where(p => perms.GetValueOrDefault(r.Code)?.Contains(p) == true).ToArray();
        return new(r.Id, r.Code, r.Name, isAdmin, AccessRules.IsBuiltIn(r.Code), list, users, Token(new { r.Code, r.Name, list }));
    }

    private static async Task<RoleView?> LoadRole(SqlConnection c, DbTransaction? tx, int id, CancellationToken ct, bool locked = false)
    {
        var row = await c.QuerySingleOrDefaultAsync<RoleRow>(new CommandDefinition(
            $"SELECT Id, Code, Name FROM app.Roles {(locked ? "WITH (UPDLOCK, HOLDLOCK)" : "")} WHERE Id=@id", new { id }, tx, cancellationToken: ct));
        if (row is null) return null;
        var perms = (await c.QueryAsync<string>(new CommandDefinition(
            "SELECT Permission FROM app.RolePermissions WHERE RoleCode=@Code", new { row.Code }, tx, cancellationToken: ct))).ToList();
        var users = await c.QuerySingleAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM app.Users WHERE RoleName=@Code AND IsProtectedAdministrator=0", new { row.Code }, tx, cancellationToken: ct));
        return ToRoleView(row, new Dictionary<string, List<string>> { [row.Code] = perms }, users);
    }

    private static async Task EnsureRoleNameFree(SqlConnection c, DbTransaction tx, int id, string name, CancellationToken ct)
    {
        var taken = await c.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT TOP (1) Id FROM app.Roles WITH (UPDLOCK, HOLDLOCK) WHERE UPPER(Name)=UPPER(@name) AND Id<>@id", new { name, id }, tx, cancellationToken: ct));
        if (taken is not null) throw new ArgumentException($"A role named {name} already exists. Choose another name.");
    }

    private static async Task WriteRolePermissions(SqlConnection c, DbTransaction tx, string code, IReadOnlyList<string> permissions, CancellationToken ct)
    {
        await c.ExecuteAsync(new CommandDefinition("DELETE app.RolePermissions WHERE RoleCode=@code", new { code }, tx, cancellationToken: ct));
        foreach (var permission in permissions)
            await c.ExecuteAsync(new CommandDefinition("INSERT app.RolePermissions(RoleCode, Permission) VALUES(@code, @permission)", new { code, permission }, tx, cancellationToken: ct));
    }

    private static object Describe(RoleView r) => new { r.Code, r.Name, r.Permissions };

    // ---- Users -------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<UserAccountView>> Users(UserManager manager, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var rows = await c.QueryAsync<UserRow>(new CommandDefinition(
            $"{UserSelect} WHERE u.IsProtectedAdministrator=0 OR u.Id=@Id ORDER BY u.Username", new { manager.Actor.Id }, cancellationToken: ct));
        var extras = (await c.QueryAsync<(long UserId, string Permission)>(new CommandDefinition("SELECT UserId, Permission FROM app.UserPermissions", cancellationToken: ct)))
            .GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.Permission).ToList());
        var perms = await RolePermissions(c, null, ct);
        return rows.Select(r => UserView(r, extras.GetValueOrDefault(r.Id) ?? [], perms.GetValueOrDefault(r.Role) ?? [], manager)).ToList();
    }

    public async Task<UserAccountView?> User(long id, UserManager manager, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return (await LoadUser(c, null, id, manager, ct))?.View;
    }

    public async Task<UserAccountView> CreateUser(UserCreate input, string passwordHash, UserManager manager, CancellationToken ct)
    {
        var username = AccessRules.Username(input?.Username);
        var extras = AccessRules.Permissions(input?.ExtraPermissions, Permissions.All);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var role = await RoleFor(c, tx, input?.Role, ct);
        if (role.Code == AccessRules.AdminRole) extras = [];
        if (!manager.IsAdmin) EnsureWithin(manager, role, [], extras);
        var taken = await c.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT TOP (1) Id FROM app.Users WITH (UPDLOCK, HOLDLOCK) WHERE UPPER(Username)=UPPER(@username)", new { username }, tx, cancellationToken: ct));
        if (taken is not null) throw new ArgumentException($"The username {username} is already taken. Choose another.");
        var id = await c.QuerySingleAsync<long>(new CommandDefinition("""
            INSERT app.Users(Username, PasswordHash, SecurityStamp, RoleName, Enabled, MustChangePassword) OUTPUT INSERTED.Id
            VALUES(@username, @passwordHash, @stamp, @Code, 1, 1)
            """, new { username, passwordHash, stamp = Guid.NewGuid().ToString(), role.Code }, tx, cancellationToken: ct));
        await WriteExtras(c, tx, id, extras, ct);
        var after = (await LoadUser(c, tx, id, manager, ct))!.View;
        await Audit(c, tx, manager.Actor, "UserCreated", "User", id, new { after = Describe(after) }, ct);
        await tx.CommitAsync(ct);
        return after;
    }

    public async Task<UserAccountView?> UpdateUser(long id, UserUpdate update, UserManager manager, CancellationToken ct)
    {
        var x = update?.Changes ?? throw new ArgumentException("User details are required.");
        var extras = AccessRules.Permissions(x.ExtraPermissions, Permissions.All);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var current = await LoadUser(c, tx, id, manager, ct, locked: true);
        if (current is null) return null;
        var before = current.View;
        EnsureMayManage(manager, current);
        if (update.Version != before.Version) throw new ConcurrencyConflictException(UserStale);
        var role = await RoleFor(c, tx, x.Role, ct);
        if (role.Code == AccessRules.AdminRole) extras = [];
        if (!manager.IsAdmin)
            EnsureWithin(manager, role.Code == before.Role ? null : role, before.ExtraPermissions, extras);
        await c.ExecuteAsync(new CommandDefinition("UPDATE app.Users SET RoleName=@Code, Enabled=@Enabled WHERE Id=@id",
            new { id, role.Code, x.Enabled }, tx, cancellationToken: ct));
        await WriteExtras(c, tx, id, extras, ct);
        var after = (await LoadUser(c, tx, id, manager, ct))!.View;
        await Audit(c, tx, manager.Actor, "UserUpdated", "User", id, new { before = Describe(before), after = Describe(after) }, ct);
        await tx.CommitAsync(ct);
        return after;
    }

    public async Task<UserAccountView?> ResetPassword(long id, string? version, string passwordHash, UserManager manager, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var current = await LoadUser(c, tx, id, manager, ct, locked: true);
        if (current is null) return null;
        if (current.View.Self) throw new ForbiddenOperationException("Use Change password for your own account.");
        EnsureMayManage(manager, current);
        if (version != current.View.Version) throw new ConcurrencyConflictException(UserStale);
        var done = await c.QuerySingleAsync<bool>(new CommandDefinition("app.ResetUserPassword",
            new { ActorId = manager.Actor.Id, UserId = id, NewHash = passwordHash, NewStamp = Guid.NewGuid().ToString(), manager.Actor.CorrelationId },
            tx, commandType: System.Data.CommandType.StoredProcedure, cancellationToken: ct));
        if (!done) throw new ForbiddenOperationException("This password can't be reset.");
        var after = (await LoadUser(c, tx, id, manager, ct))!.View;
        await tx.CommitAsync(ct);
        return after;
    }

    private const string UserSelect = """
        SELECT u.Id, u.Username, u.RoleName AS Role, r.Name AS RoleName, u.Enabled, u.MustChangePassword, u.LockedUntilUtc, u.IsProtectedAdministrator
        FROM app.Users u JOIN app.Roles r ON r.Code = u.RoleName
        """;

    private async Task<LoadedUser?> LoadUser(SqlConnection c, DbTransaction? tx, long id, UserManager manager, CancellationToken ct, bool locked = false)
    {
        var row = await c.QuerySingleOrDefaultAsync<UserRow>(new CommandDefinition(
            $"{UserSelect.Replace("app.Users u", locked ? "app.Users u WITH (UPDLOCK, HOLDLOCK)" : "app.Users u")} WHERE u.Id=@id", new { id }, tx, cancellationToken: ct));
        // The protected administrator is invisible to everyone but himself.
        if (row is null || (row.IsProtectedAdministrator && row.Id != manager.Actor.Id)) return null;
        var extras = (await c.QueryAsync<string>(new CommandDefinition("SELECT Permission FROM app.UserPermissions WHERE UserId=@id", new { id }, tx, cancellationToken: ct))).ToList();
        var rolePerms = (await c.QueryAsync<string>(new CommandDefinition("SELECT Permission FROM app.RolePermissions WHERE RoleCode=@Role", new { row.Role }, tx, cancellationToken: ct))).ToList();
        return new(row, UserView(row, extras, rolePerms, manager));
    }

    private UserAccountView UserView(UserRow r, IReadOnlyCollection<string> extras, IReadOnlyCollection<string> rolePerms, UserManager manager)
    {
        var isAdmin = r.Role == AccessRules.AdminRole;
        var extraList = Permissions.All.Where(extras.Contains).ToArray();
        var effective = isAdmin ? Permissions.All : Permissions.All.Where(p => extras.Contains(p) || rolePerms.Contains(p)).ToArray();
        var self = r.Id == manager.Actor.Id;
        var editable = !self && !r.IsProtectedAdministrator && (manager.IsAdmin || (!isAdmin && effective.All(manager.Permissions.Contains)));
        var locked = r.LockedUntilUtc > clock.GetUtcNow().UtcDateTime;
        return new(r.Id, r.Username, r.Role, r.RoleName, r.Enabled, r.MustChangePassword, locked, extraList, effective, self, editable,
            Token(new { r.Username, r.Role, r.Enabled, extraList }));
    }

    private static void EnsureMayManage(UserManager manager, LoadedUser target)
    {
        if (target.View.Self) throw new ForbiddenOperationException("You can't change your own account here. Ask another user manager.");
        if (target.Row.IsProtectedAdministrator) throw new ForbiddenOperationException("This account can't be changed.");
        if (!target.View.Editable)
            throw new ForbiddenOperationException(target.View.Role == AccessRules.AdminRole
                ? "Only an Admin can change an Admin account."
                : "This account has permissions you don't have, so only an Admin can change it.");
    }

    /// <summary>A non-Admin manager may only grant what they hold: no Admin role, no role or added extra beyond their permissions.</summary>
    private static void EnsureWithin(UserManager manager, RoleView? newRole, IReadOnlyList<string> previousExtras, IReadOnlyList<string> extras)
    {
        if (newRole is not null)
        {
            if (newRole.IsAdmin) throw new ForbiddenOperationException("Only an Admin can give the Admin role.");
            if (!newRole.Permissions.All(manager.Permissions.Contains))
                throw new ForbiddenOperationException($"The {newRole.Name} role has permissions you don't have, so only an Admin can give it.");
        }
        var added = extras.Except(previousExtras).Where(p => !manager.Permissions.Contains(p)).ToList();
        if (added.Count > 0) throw new ForbiddenOperationException($"You can't grant permissions you don't have: {string.Join(", ", added)}.");
    }

    private static async Task<RoleView> RoleFor(SqlConnection c, DbTransaction tx, string? code, CancellationToken ct)
    {
        var id = string.IsNullOrWhiteSpace(code) ? null : await c.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT Id FROM app.Roles WITH (HOLDLOCK) WHERE Code=@code", new { code = code.Trim() }, tx, cancellationToken: ct));
        return (id is null ? null : await LoadRole(c, tx, id.Value, ct)) ?? throw new ArgumentException("Choose a role.");
    }

    private static async Task WriteExtras(SqlConnection c, DbTransaction tx, long id, IReadOnlyList<string> extras, CancellationToken ct)
    {
        await c.ExecuteAsync(new CommandDefinition("DELETE app.UserPermissions WHERE UserId=@id", new { id }, tx, cancellationToken: ct));
        foreach (var permission in extras)
            await c.ExecuteAsync(new CommandDefinition("INSERT app.UserPermissions(UserId, Permission) VALUES(@id, @permission)", new { id, permission }, tx, cancellationToken: ct));
    }

    private static object Describe(UserAccountView u) => new { u.Username, u.Role, u.Enabled, u.ExtraPermissions };

    private async Task Audit(SqlConnection c, DbTransaction tx, Actor actor, string action, string entityType, long id, object details, CancellationToken ct) =>
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,@action,@entityType,@entityId,@details,@now,@CorrelationId)",
            new { actor.Id, action, entityType, entityId = id, details = JsonSerializer.Serialize(details), now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId }, tx, cancellationToken: ct));

    private sealed record RoleRow(int Id, string Code, string Name);
    private sealed record UserRow(long Id, string Username, string Role, string RoleName, bool Enabled, bool MustChangePassword, DateTime? LockedUntilUtc, bool IsProtectedAdministrator);
    private sealed record LoadedUser(UserRow Row, UserAccountView View);
}
