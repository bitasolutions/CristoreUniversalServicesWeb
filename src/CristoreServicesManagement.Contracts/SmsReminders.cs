namespace CristoreServicesManagement.Contracts;

public sealed record SmsReminderInput(int TemplateId, int[] RowIds, string? CustomMessage = null, int[]? CustomerIds = null);
public sealed record SmsReminderCustomer(int CustomerId, string Account, string Name, string? Contact, string Status,
    int? EstateId, string? EstateName, string? HouseNo, string? Road, int PaymentPeriod, bool SmsAllowed, bool WhatsAppAllowed,
    int? RowId, int BalanceRows, decimal? Balance);
public sealed record SmsReminderCustomers(int Year, DateTime BusinessDate, IReadOnlyList<SmsReminderCustomer> Items, IReadOnlyList<string> Roads);
public sealed record SmsReminderCreate(Guid Id, string Version, SmsReminderInput Selection);
public sealed record SmsReminderRecipient(int? RowId, string Account, string Name, decimal? Balance, string? Mobile,
    string Message, string Encoding, int Units, int Limit, bool Eligible, string? Reason, string Version, int? CustomerId = null, bool SmsAllowed = false, bool WhatsAppAllowed = false);
public sealed record SmsReminderPreview(int Year, DateTime BusinessDate, int TemplateId, string TemplateTitle,
    string SenderId, string? BlockedReason, string Version, IReadOnlyList<SmsReminderRecipient> Items);
public sealed record SmsReminderItem(int Id, int? RowId, string Account, string Name, decimal? Balance, string? Mobile,
    string Message, string State, string? Description, int? CustomerId = null, string? Delivery = null, string? DeliveryTime = null);
public sealed record SmsReminderBatch(Guid Id, int Year, string TemplateTitle, string SenderId, DateTime CreatedUtc,
    DateTime ExpiresUtc, IReadOnlyList<SmsReminderItem> Items);
public sealed record SmsReminderSummary(Guid Id, int Year, string TemplateTitle, DateTime CreatedUtc, int Total, int Pending, int Accepted, int Unconfirmed);
public sealed record SmsReminderHistory(IReadOnlyList<SmsReminderSummary> Items, int Total);
