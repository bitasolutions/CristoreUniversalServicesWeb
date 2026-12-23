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
}

public sealed record SmsApiConfiguration(string Version, string SenderId, string? Error);
public sealed record SmsApiResult(string State, string Description, string Host, int SettingsId);
public interface ISmsApiSender
{
    Task<SmsApiConfiguration> Configuration(CancellationToken ct);
    Task<SmsApiResult> Send(string mobile, string message, string? expectedVersion, CancellationToken ct);
}
