using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Application;

public static class Permissions
{
    public static readonly string[] All = ["estates.read", "estates.write", "customers.read", "customers.write", "opening-balances.read", "users.manage"];
}

public sealed class ConcurrencyConflictException(string message) : Exception(message);
public sealed record Actor(long Id, string CorrelationId);
public sealed record UserRecord(long Id, string Username, string PasswordHash, bool Enabled, int FailedAttempts, DateTime? LockedUntilUtc, string SecurityStamp, string RoleName = "user", bool MustChangePassword = false, bool IsProtectedAdministrator = false);
public interface IApplicationStore
{
    Task<UserRecord?> FindUser(string username, CancellationToken ct);
    Task<SessionView?> GetSession(long userId, string securityStamp, CancellationToken ct);
    Task<bool> RecordLogin(UserRecord user, bool success, string correlationId, CancellationToken ct);
    Task<bool> ChangeOwnPassword(UserRecord user, string newHash, string newStamp, Actor actor, CancellationToken ct);
    Task<IReadOnlyList<AccountView>> VisibleUsers(long actorId, CancellationToken ct);
    Task AuditLogout(Actor actor, CancellationToken ct);
    Task<IReadOnlyList<EstateView>> Estates(CancellationToken ct);
    Task<EstateView?> Estate(int id, CancellationToken ct);
    Task<EstateView> CreateEstate(EstateInput input, Actor actor, CancellationToken ct);
    /// <returns>null when the estate does not exist; throws ConcurrencyConflictException when it changed since loaded.</returns>
    Task<EstateView?> UpdateEstate(int id, EstateUpdate update, Actor actor, CancellationToken ct);
}

/// <summary>M04 customers on canonical dbo.customer (desktop Customer/CustomerList/CustomerService port).</summary>
public interface ICustomerStore
{
    Task<CustomerPage> Customers(string? search, string? status, int skip, int take, CancellationToken ct);
    Task<CustomerView?> Customer(int id, CancellationToken ct);
    Task<CustomerDefaults> Defaults(CancellationToken ct);
    /// <summary>Desktop parity: customer + account/house numbering + OB statement line + (Cash, Monthly) balance row, in one transaction.</summary>
    Task<CustomerView> Create(CustomerInput input, Actor actor, CancellationToken ct);
    /// <returns>null when not found; throws ConcurrencyConflictException when changed since loaded.</returns>
    Task<CustomerView?> Update(int id, CustomerUpdate update, Actor actor, CancellationToken ct);
}
