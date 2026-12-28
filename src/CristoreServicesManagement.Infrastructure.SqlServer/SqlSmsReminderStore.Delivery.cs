using Dapper;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// Background delivery checks (getdlr) for accepted reminder messages. First check 2 minutes after sending, then 10 min,
/// 30 min, 2 h, 6 h and every 12 h after the previous check; none after 26 hours or once the result is final.
/// </summary>
public sealed partial class SqlSmsReminderStore
{
    private static readonly TimeSpan DeliveryWindow = TimeSpan.FromHours(26);

    public async Task<int> CheckDeliveries(int max, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var due = (await c.QueryAsync<(int Id, string MessageId)>(new CommandDefinition("""
            SELECT TOP (@max) id, messageid FROM dbo.sms_reminder_item
            WHERE state='Accepted' AND messageid IS NOT NULL AND finishedutc > @cutoff
              AND (delivery IS NULL OR delivery NOT IN ('DeliveredToTerminal','AbsentSubscriber','DeliveryImpossible','SenderName Blacklisted'))
              AND CASE dlrchecks WHEN 0 THEN DATEADD(minute,2,finishedutc) WHEN 1 THEN DATEADD(minute,10,dlrcheckedutc)
                    WHEN 2 THEN DATEADD(minute,30,dlrcheckedutc) WHEN 3 THEN DATEADD(hour,2,dlrcheckedutc)
                    WHEN 4 THEN DATEADD(hour,6,dlrcheckedutc) ELSE DATEADD(hour,12,dlrcheckedutc) END <= @now
            ORDER BY finishedutc, id
            """, new { max = Math.Clamp(max, 1, 1000), cutoff = Now - DeliveryWindow, now = Now }, cancellationToken: ct))).AsList();
        var checks = 0;
        foreach (var (id, messageId) in due)
        {
            if (ct.IsCancellationRequested) break;
            var report = await sender.Delivery(messageId, ct);
            if (report is null) break; // not set up or the provider is not answering: try again next pass
            checks++;
            await c.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.sms_reminder_item SET delivery=ISNULL(@description,delivery),deliverytime=ISNULL(@time,deliverytime),dlrcheckedutc=@now,dlrchecks=dlrchecks+1
                WHERE id=@id AND state='Accepted'
                """, new { id, description = report.Description, time = report.Time, now = Now }, cancellationToken: CancellationToken.None));
        }
        return checks;
    }
}
