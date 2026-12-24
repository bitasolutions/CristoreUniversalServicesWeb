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
}

public sealed record SmsApiConfiguration(string Version, string SenderId, string? Error);
public sealed record SmsApiResult(string State, string Description, string Host, int SettingsId);
public interface ISmsApiSender
{
    Task<SmsApiConfiguration> Configuration(CancellationToken ct);
    Task<SmsApiResult> Send(string mobile, string message, string? expectedVersion, CancellationToken ct);
}

/// <summary>M24: sends queued payment receipts and thank-yous (dbo.payment_receipt_queue) through the SMS API, each attempted once. Returns rows handled.</summary>
public interface IReceiptStore
{
    Task<int> SendPending(int max, CancellationToken ct);
}
