using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>The desktop test SMS, using the same tenant API transport as debt reminders.</summary>
public sealed class SmsTestSender(ISmsApiSender sender, ITenantConnectionFactory connections, TimeProvider clock) : ISmsTestSender
{
    public const string TestMessage = "This is Test Message";
    public async Task<SmsTestResult> SendTest(SmsTestRequest request, Actor actor, CancellationToken ct)
    {
        var mobile = SettingsRules.KenyanMobile(request?.Tel);
        var result = await sender.Send(mobile, TestMessage, null, ct);
        var sent = result.State == "Accepted";
        await using var c = await connections.OpenAsync(CancellationToken.None);
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,@action,N'SmsSettings',@entityId,@details,@now,@CorrelationId)",
            new { actor.Id, action = sent ? "SmsTestSent" : "SmsTestFailed", entityId = result.SettingsId,
                details = JsonSerializer.Serialize(new { mobile, host = result.Host, description = result.Description }),
                now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId }));
        return new(sent, mobile, result.Description);
    }
}