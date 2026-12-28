using System.Data;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using Dapper;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// Lists of more than 10 go out through the provider's sendbulk. Same rules as one-at-a-time sending: every recipient is
/// re-checked (one preview over the claimed set), claimed as Dispatching and committed before the HTTP call, and never resent.
/// </summary>
public sealed partial class SqlSmsReminderStore
{
    private static string OutcomeText(string state) => state switch
    {
        "Accepted" => "Accepted by the SMS API; delivery is not confirmed.",
        "Rejected" => "The SMS API rejected the message. It will not be retried.",
        _ => "The gateway outcome is unknown. Check with the provider before any new send."
    };

    public async Task<int> PendingCount(Guid id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.sms_reminder_item WHERE batchid=@id AND state='Pending'", new { id }, cancellationToken: ct));
    }

    public async Task<int> DispatchBulk(Guid id, int max, CancellationToken ct)
    {
        max = Math.Clamp(max, 1, 1000);
        var config = await sender.Configuration(ct);
        await using var c = await Open(ct);
        List<Pending> items; Saved? saved; var blocked = new Dictionary<int, string?>();
        await using (var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            await BillingLock.Take(c, tx, ct);
            saved = await c.QuerySingleOrDefaultAsync<Saved>(new CommandDefinition("SELECT * FROM dbo.sms_reminder_batch WHERE id=@id", new { id }, tx, cancellationToken: ct));
            if (saved is null) { await tx.CommitAsync(ct); return 0; }
            items = (await c.QueryAsync<Pending>(new CommandDefinition("""
                SELECT TOP (@max) id AS Id,rowid AS RowId,mobile AS Mobile,message AS Message,sourceversion AS SourceVersion,customerid AS CustomerId,account AS Account,balance AS Balance
                FROM dbo.sms_reminder_item WITH(UPDLOCK,HOLDLOCK) WHERE batchid=@id AND state='Pending' ORDER BY id
                """, new { id, max }, tx, cancellationToken: ct))).AsList();
            if (items.Count == 0) { await tx.CommitAsync(ct); return 0; }
            if (saved.Automatic && !await MonthlyEnabled(c, tx, ct))
            {
                foreach (var item in items)
                {
                    await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.sms_reminder_item SET state='Skipped',description=@description,claimedutc=@now,finishedutc=@now WHERE id=@itemId AND state='Pending'",
                        new { description = MonthlyOff, now = Now, itemId = item.Id }, tx, cancellationToken: ct));
                    await LogReminder(c, tx, item, "skipped", MonthlyOff, ct);
                }
                await tx.CommitAsync(ct);
                return items.Count;
            }
            var expired = saved.ExpiresUtc <= Now || saved.BusinessDate != Today || saved.Year != Today.Year ? "This batch expired. Make a new preview for the current business date." : null;
            if (expired is not null) foreach (var item in items) blocked[item.Id] = expired;
            else
            {
                try
                {
                    var preview = await Preview(c, tx, new(saved.TemplateId, saved.CustomerSelection ? [] : items.Select(i => i.RowId!.Value).ToArray(), saved.CustomMessage,
                        saved.CustomerSelection ? items.Select(i => i.CustomerId!.Value).ToArray() : null), config, ct);
                    foreach (var item in items)
                    {
                        var row = preview.Items.FirstOrDefault(r => saved.CustomerSelection ? r.CustomerId == item.CustomerId : r.RowId == item.RowId);
                        blocked[item.Id] = preview.BlockedReason ?? (row is null ? "The recipient is no longer available. Make a new preview."
                            : !row.Eligible ? row.Reason : row.Version != item.SourceVersion ? "Recipient, template, balance or settings changed. Make a new preview." : null);
                    }
                }
                catch (ArgumentException) { foreach (var item in items) blocked[item.Id] = "The saved template or settings are no longer available. Make a new preview."; }
            }
            foreach (var item in items)
            {
                var reason = blocked[item.Id];
                await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.sms_reminder_item SET state=@state,description=@description,claimedutc=@now,finishedutc=@finished WHERE id=@itemId AND state='Pending'",
                    new { state = reason is null ? "Dispatching" : "Blocked", description = reason, now = Now, finished = reason is null ? (DateTime?)null : Now, itemId = item.Id }, tx, cancellationToken: ct));
                if (reason is not null && saved.Automatic) await LogReminder(c, tx, item, "failed", reason, ct);
            }
            await tx.CommitAsync(ct); // durable claim BEFORE HTTP; never hold a database transaction over the gateway call
        }
        var send = items.Where(i => blocked[i.Id] is null).ToList();
        if (send.Count == 0) return items.Count;
        IReadOnlyDictionary<int, SmsApiResult>? results = null; string? failure = null; var failedState = "Unknown";
        try { results = await sender.SendBulk(send.Select(i => new SmsBulkMessage(i.Id, i.Mobile!, i.Message)).ToList(), saved.ConfigVersion, ct); }
        catch (ArgumentException) { failedState = "Blocked"; failure = "The SMS configuration changed or is unavailable. No HTTP send was attempted."; }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException) { failure = OutcomeText("Unknown"); }
        // Complete after cancellation too. A process/write failure leaves Dispatching, which is never resent.
        foreach (var item in send)
        {
            var result = results?.GetValueOrDefault(item.Id);
            var state = result?.State ?? failedState;
            var description = failure ?? OutcomeText(state);
            await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.sms_reminder_item SET state=@state,description=@description,finishedutc=@now,messageid=@messageId WHERE id=@itemId AND state='Dispatching'",
                new { state, description, now = Now, itemId = item.Id, messageId = state == "Accepted" ? result?.MessageId : null }, cancellationToken: CancellationToken.None));
            if (saved.Automatic)
                await LogReminder(c, null, item, state == "Accepted" ? "done" : "failed", state == "Accepted" ? SentLine(item.Balance) : description, CancellationToken.None);
        }
        return items.Count;
    }
}
