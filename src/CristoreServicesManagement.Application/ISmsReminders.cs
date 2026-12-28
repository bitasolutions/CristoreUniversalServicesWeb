using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Application;

public interface ISmsReminderStore
{
    Task<SmsReminderCustomers> Customers(int? estateId, string? road, string? search, int? period, string? status, CancellationToken ct);
    Task<SmsReminderPreview> Preview(SmsReminderInput input, CancellationToken ct);
    Task<SmsReminderBatch> Create(SmsReminderCreate input, Actor actor, CancellationToken ct);
    Task<SmsReminderHistory> History(int skip, int take, Actor actor, CancellationToken ct);
    Task<SmsReminderBatch?> Batch(Guid id, Actor actor, CancellationToken ct);
    Task<SmsReminderBatch?> SendNext(Guid id, Actor actor, CancellationToken ct, bool compact = false);
    /// <summary>The calling user's most recent list (each new send replaces the previous one).</summary>
    Task<SmsReminderBatch?> Latest(Actor actor, CancellationToken ct);
    /// <summary>Marks the list's unsent recipients Skipped so the background sender leaves them.</summary>
    Task<SmsReminderBatch?> Stop(Guid id, Actor actor, CancellationToken ct);
    /// <summary>Background sender: lists in this tenant that still have Pending recipients, oldest first.</summary>
    Task<IReadOnlyList<Guid>> QueuedBatches(CancellationToken ct);
    /// <summary>Background sender: claims and sends one Pending recipient; false when none is left.</summary>
    Task<bool> DispatchNext(Guid id, CancellationToken ct);
    /// <summary>Background sender: Pending recipients left in the list.</summary>
    Task<int> PendingCount(Guid id, CancellationToken ct);
    /// <summary>Background sender: claims up to <paramref name="max"/> Pending recipients and sends them in one bulk request. Returns recipients handled.</summary>
    Task<int> DispatchBulk(Guid id, int max, CancellationToken ct);
    /// <summary>Background: asks the provider for the delivery of accepted messages that are due a check. Returns checks made.</summary>
    Task<int> CheckDeliveries(int max, CancellationToken ct);
}

public sealed record SmsApiConfiguration(string Version, string SenderId, string? Error);
public sealed record SmsApiResult(string State, string Description, string Host, int SettingsId, string? MessageId = null);
/// <summary>One message of a sendbulk request; ClientId is sent as clientsmsid and keys the answer.</summary>
public sealed record SmsBulkMessage(int ClientId, string Mobile, string Message);
/// <summary>A getdlr answer: Description null means the provider has no report yet. Time is the provider's local time text.</summary>
public sealed record SmsDelivery(string? Description, string? Time);
public interface ISmsApiSender
{
    Task<SmsApiConfiguration> Configuration(CancellationToken ct);
    Task<SmsApiResult> Send(string mobile, string message, string? expectedVersion, CancellationToken ct);
    /// <summary>One sendbulk request (up to 1000). One result per ClientId; never retried. Throws ArgumentException when SMS is not set up.</summary>
    Task<IReadOnlyDictionary<int, SmsApiResult>> SendBulk(IReadOnlyList<SmsBulkMessage> messages, string? expectedVersion, CancellationToken ct);
    /// <summary>Desktop GetSmsBalanceAsync: the provider's credit, or null when SMS is not set up or the provider did not answer 200.</summary>
    Task<decimal?> Balance(CancellationToken ct);
    /// <summary>getdlr for one message id; null when SMS is not set up or the provider could not be read (never throws for those).</summary>
    Task<SmsDelivery?> Delivery(string messageId, CancellationToken ct);
}

/// <summary>M24: sends queued payment receipts and thank-yous (dbo.payment_receipt_queue) through the SMS API, each attempted once. Returns rows handled.</summary>
public interface IReceiptStore
{
    Task<int> SendPending(int max, CancellationToken ct);
}

/// <summary>What one scheduler pass did for a tenant's monthly balance reminders.</summary>
public enum MonthlyRunOutcome { NotDue, Started, Blocked, NothingOwed, AlreadyRan, Off }

/// <summary>
/// M25 monthly balance reminders for the current tenant: the settings, and the scheduler's two steps. A tenant with the
/// setting off is never touched: RunDue returns NotDue without writing anything.
/// </summary>
public interface IMonthlyReminderStore
{
    Task<MonthlyReminderSettingsView> Settings(CancellationToken ct);
    Task<MonthlyReminderSettingsView> SaveSettings(MonthlyReminderSettingsUpdate update, Actor actor, CancellationToken ct);
    /// <summary>Queues this month's automatic reminder list when it is due; Started when recipients are waiting to be sent.</summary>
    Task<MonthlyRunOutcome> RunDue(CancellationToken ct);
    /// <summary>M26 real test run: queues this month's list now, ignoring the set day and time (Off when switched off, AlreadyRan once done).</summary>
    Task<MonthlyRunOutcome> RunNow(CancellationToken ct);
    /// <summary>M26: who this month's run would queue, read-only. <paramref name="templateId"/> overrides the saved template for the preview.</summary>
    Task<MonthlyReminderPreview> PreviewMonth(int? templateId, CancellationToken ct);
    /// <summary>Closes sending runs whose lists are finished (or expired) and writes their summary line. Returns runs closed.</summary>
    Task<int> FinishRuns(CancellationToken ct);
}
