using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Application;

public static class Permissions
{
    public static readonly string[] All = ["estates.read", "estates.write", "customers.read", "customers.write", "opening-balances.read", "opening-balances.write", "settings.read", "settings.write", "messages.read", "messages.write", "messages.send", "mpesa.read", "mpesa.delete", "users.manage"];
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
    /// <summary>Sorted by estate, house no., house code. houseNo is a prefix filter on gate_house_no.</summary>
    Task<CustomerPage> Customers(string? search, string? status, int? estateId, string? houseNo, int skip, int take, CancellationToken ct);
    Task<PhoneCheck> PhoneInUse(string? number, int? exceptId, CancellationToken ct);
    Task<CustomerView?> Customer(int id, CancellationToken ct);
    Task<CustomerDefaults> Defaults(CancellationToken ct);
    /// <summary>Desktop parity: customer + account/house numbering + OB statement line + (Cash, Monthly) balance row, in one transaction.</summary>
    Task<CustomerView> Create(CustomerInput input, Actor actor, CancellationToken ct);
    /// <returns>null when not found; throws ConcurrencyConflictException when changed since loaded.</returns>
    Task<CustomerView?> Update(int id, CustomerUpdate update, Actor actor, CancellationToken ct);
}

/// <summary>M05 opening balances on canonical dbo.balance (desktop GeneralList + CustomerOpeningBalance port), one year row at a time.</summary>
public interface IOpeningBalanceStore
{
    Task<IReadOnlyList<int>> Years(CancellationToken ct);
    Task<BalancePage> Rows(int year, string? search, int? estateId, int skip, int take, CancellationToken ct);
    Task<BalanceRowView?> Row(int id, CancellationToken ct);
    /// <returns>null when not found; throws ConcurrencyConflictException when changed since loaded.</returns>
    Task<BalanceRowView?> ChangeOpening(int id, OpeningBalanceChange change, Actor actor, CancellationToken ct);
    /// <returns>null when not found; throws ConcurrencyConflictException when changed since loaded.</returns>
    Task<BalanceRowView?> ChangeCharges(int id, BalanceChargesChange change, Actor actor, CancellationToken ct);
}

/// <summary>M06 tenant settings (desktop CompanyDetail + SmsSettings port). Stale saves throw ConcurrencyConflictException.</summary>
public interface ISettingsStore
{
    Task<CompanySettingsView?> Company(CancellationToken ct);
    /// <returns>null when no logo is stored.</returns>
    Task<byte[]?> Logo(CancellationToken ct);
    Task<CompanySettingsView> SaveCompany(CompanySettingsUpdate update, Actor actor, CancellationToken ct);
    Task<SmsSettingsView?> Sms(CancellationToken ct);
    Task<SmsSettingsView> SaveSms(SmsSettingsUpdate update, Actor actor, CancellationToken ct);
}

/// <summary>Desktop-compatible protection of the SMS API key (desktop AesEncryptionService). Keys come from server secrets only.</summary>
public interface IDesktopSecretProtector
{
    bool Configured { get; }
    string Protect(string plainText);
}
