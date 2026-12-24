namespace CristoreServicesManagement.Contracts;

/// <summary>
/// M23 admin dashboard for one month (EAT). Billed and outstanding come from the Who owes balance rows; collected from paidtoday
/// (Collections by date). M-Pesa figures are for today and are not filtered by estate.
/// </summary>
public sealed record DashboardView(int Year, int Month, DateTime UpdatedEat, int? EstateId, string? EstateName, DashboardTiles Tiles,
    IReadOnlyList<DashboardMonth> Months, IReadOnlyList<DashboardAttention> Attention, IReadOnlyList<DashboardEstateRow> Estates, DashboardEstateRow Total);

public sealed record DashboardTiles(int ActiveCustomers, int NewThisMonth, int InactiveCustomers, decimal Billed, decimal Collected,
    decimal Outstanding, int OwingCustomers, decimal MpesaToday, int MpesaTodayCount, int MpesaUnmatchedToday);

/// <summary>One month of the selected year; months after today are 0.</summary>
public sealed record DashboardMonth(int Month, decimal Billed, decimal Collected);

/// <summary>Keys: mpesa-unmatched, zero-charges, estate-no-charges, must-change-password, sms-key. Rows with no count are left out.</summary>
public sealed record DashboardAttention(string Key, int Count, string Text);

public sealed record DashboardEstateRow(int? EstateId, string Name, int Customers, decimal Billed, decimal Collected, decimal Outstanding);
