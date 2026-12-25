using System.Data;
using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

public sealed partial class SqlSmsReminderStore(ITenantConnectionFactory connections, ISmsApiSender sender, TimeProvider clock) : ISmsReminderStore, IMonthlyReminderStore
{
    private sealed record Template(int Id, string Title, string Text);
    private sealed record Company(string Name, string Tel, bool AppMode);
    /// <summary>Mapped by property name (not constructor), so SELECT * works with or without migration 025's automatic column.</summary>
    private sealed class Saved
    {
        public Guid Id { get; set; } public long ActorId { get; set; } public int Year { get; set; } public DateTime BusinessDate { get; set; }
        public int TemplateId { get; set; } public string TemplateTitle { get; set; } = ""; public string PreviewVersion { get; set; } = "";
        public string ConfigVersion { get; set; } = ""; public string SenderId { get; set; } = ""; public DateTime CreatedUtc { get; set; }
        public DateTime ExpiresUtc { get; set; } public string? CustomMessage { get; set; } public bool CustomerSelection { get; set; } public bool Automatic { get; set; }
    }
    private sealed record Pending(int Id, int? RowId, string? Mobile, string Message, string SourceVersion, int? CustomerId, string Account, decimal Balance);
    private sealed record Source(int? CustomerId, int? RowId, string Account, string Name, string? Contact, string Status, bool SmsAllowed, bool WhatsAppAllowed, int Year, int Copies, decimal? Balance, decimal? Paid, string? SystemAccountNo = null);
    private DateTime Today => BusinessTime.Today(clock.GetUtcNow());
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);
    private static int[] Validate(SmsReminderInput? input)
    {
        if (input is null) throw new ArgumentException("Choose a template or enter a custom message.");
        if (input.CustomMessage is not null)
        {
            if (input.TemplateId != 0 || string.IsNullOrWhiteSpace(input.CustomMessage) || input.CustomMessage.Length > 1000 ||
                input.CustomMessage.Any(c => char.IsControl(c) && c is not ('\r' or '\n')))
                throw new ArgumentException("Enter a custom message of 1 to 1,000 characters, without a template or unsupported control characters.");
        }
        else if (input.TemplateId <= 0) throw new ArgumentException("Choose a saved SMS template.");
        var ids = input.CustomerIds ?? input.RowIds;
        if (ids is null || ids.Length is < 1 or > 5000 || ids.Any(x => x <= 0) || ids.Distinct().Count() != ids.Length ||
            (input.CustomerIds is not null && input.RowIds is { Length: > 0 }))
            throw new ArgumentException("Select between 1 and 5,000 distinct customers (or billing rows), using one selection type.");
        return ids.Order().ToArray();
    }
    public async Task<SmsReminderCustomers> Customers(int? estateId, string? road, string? search, int? period, string? status, CancellationToken ct)
    {
        if (estateId is <= 0 || period is not (null or 1 or 3 or 6 or 12)) throw new ArgumentException("Choose a valid estate and payment period.");
        road = string.IsNullOrWhiteSpace(road) ? null : road.Trim();
        if (road is { Length: > 150 }) throw new ArgumentException("Road must be at most 150 characters.");
        status = string.IsNullOrWhiteSpace(status) ? null : status;
        if (status is not null && !CustomerRules.Statuses.Contains(status)) throw new ArgumentException("Choose a valid status.");
        var today = Today;
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var rows = await SqlBillingStore.ReminderCustomers(c, tx, today, null, estateId, road, search, period, status, ct);
        var roads = (await c.QueryAsync<string>(new CommandDefinition("SELECT DISTINCT LTRIM(RTRIM(CustomerRd)) FROM dbo.customer WHERE NULLIF(LTRIM(RTRIM(CustomerRd)),'') IS NOT NULL ORDER BY 1", transaction: tx, cancellationToken: ct))).AsList();
        await tx.CommitAsync(ct);
        return new(today.Year, today, rows.Select(x => new SmsReminderCustomer(x.CustomerId,x.Account,x.Name,x.Contact,x.Status,x.EstateId,
            x.EstateName,x.HouseNo,x.Road,x.PaymentPeriod,x.SmsAllowed,x.WhatsAppAllowed,x.RowId,x.Copies,x.Balance)).ToList(), roads);
    }
    public async Task<SmsReminderPreview> Preview(SmsReminderInput input, CancellationToken ct)
    {
        Validate(input);
        var config = await sender.Configuration(ct);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var result = await Preview(c, tx, input, config, ct);
        await tx.CommitAsync(ct);
        return result;
    }
    private async Task<SmsReminderPreview> Preview(SqlConnection c, DbTransaction tx, SmsReminderInput input, SmsApiConfiguration config, CancellationToken ct)
    {
        var ids = Validate(input);
        var today = Today;
        var template = input.CustomMessage is not null ? new Template(0, "Custom message", input.CustomMessage)
            : await c.QuerySingleOrDefaultAsync<Template>(new CommandDefinition(
                "SELECT id AS Id,ISNULL(messagetitle,'') AS Title,ISNULL(template,'') AS Text FROM dbo.TblSms WHERE id=@id AND templatetype='Sms'",
                new { id = input.TemplateId }, tx, cancellationToken: ct)) ?? throw new ArgumentException("The saved SMS template is no longer available.");
        var company = await c.QuerySingleOrDefaultAsync<Company>(new CommandDefinition(
            "SELECT TOP (1) ISNULL(name,'') AS Name,ISNULL(contact,'') AS Tel,UseSmsGatewayApp AS AppMode FROM dbo.company_details ORDER BY idcompany",
            transaction: tx, cancellationToken: ct)) ?? throw new ArgumentException("Save company settings first.");
        IReadOnlyList<Source> sources;
        if (input.CustomerIds is not null)
            sources = (await SqlBillingStore.ReminderCustomers(c, tx, today, ids, null, null, null, null, null, ct))
                .Select(x => new Source(x.CustomerId,x.RowId,x.Account,x.Name,x.Contact,x.Status,x.SmsAllowed,x.WhatsAppAllowed,today.Year,x.Copies,x.Balance,x.Paid,x.SystemAccountNo)).ToList();
        else
            sources = (await SqlBillingStore.ReminderSources(c, tx, ids, today, ct))
                .Select(x => new Source(null,x.RowId,x.Account,x.Name,x.Contact,x.Status ?? "",x.SmsAllowed == true,x.WhatsAppAllowed == true,x.Year,x.Copies,x.Balance,x.Paid,x.SystemAccountNo)).ToList();
        var custom = input.CustomMessage is not null;
        var needsBalance = !custom && template.Text.Contains("<Bal>", StringComparison.Ordinal);
        var needsFinancial = needsBalance || (!custom && template.Text.Contains("<Paid>", StringComparison.Ordinal));
        var paybill = await Paybill(c, tx, ct);
        var context = Version(new { today, template, company, config, custom, paybill });
        var entries = new List<SmsReminderRecipient>();
        foreach (var id in ids)
        {
            var matches = sources.Where(x => (input.CustomerIds is not null ? x.CustomerId : x.RowId) == id).ToArray();
            var source = matches.FirstOrDefault();
            string? mobile = null; string? reason = null;
            if (source is null) reason = input.CustomerIds is not null ? "The customer no longer exists." : "The billing row no longer exists.";
            else if (matches.Length != 1 || source.Copies > 1) reason = "Duplicate customer/year billing records require review.";
            else if (source.Year != today.Year) reason = "Only the current billing year can receive reminders.";
            else if (source.Status != "Active") reason = "The customer is inactive or unavailable.";
            else if (!source.SmsAllowed) reason = "The customer has not allowed SMS messages.";
            else if (needsFinancial && source.Copies != 1) reason = "This message needs one current-year billing row.";
            else if (needsBalance && source.Balance <= 0) reason = "The customer no longer owes.";
            if (source is not null)
                try { mobile = SettingsRules.KenyanMobile(source.Contact); }
                catch (ArgumentException) { reason ??= "The primary contact is not a valid Kenyan mobile."; }
            var message = custom ? template.Text : source is null ? "" : SmsReminderRules.Render(template.Text, source.Name, source.Balance, company.Name, company.Tel, source.Paid, today, source.SystemAccountNo, paybill);
            var length = SmsReminderRules.Measure(message, !custom);
            reason ??= length.Error;
            entries.Add(new(source?.RowId ?? (input.CustomerIds is null ? id : null), source?.Account ?? "", source?.Name ?? "", source?.Balance, mobile, message,
                length.Encoding, length.Units, length.Limit, reason is null, reason, Version(new { context, source, message, mobile, reason }),
                input.CustomerIds is not null ? id : null, source?.SmsAllowed ?? false, source?.WhatsAppAllowed ?? false));
        }
        var duplicates = entries.Where(x => x.Mobile is not null).GroupBy(x => x.Mobile).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        entries = entries.Select(x => duplicates.Contains(x.Mobile) ? x with { Eligible = false, Reason = "This number occurs more than once in the selection.", Version = Version(new { x.Version, duplicate = true }) } : x).ToList();
        var blocked = company.AppMode ? "Company settings select the mobile-app gateway. Bulk reminders currently support the configured SMS API only." : config.Error;
        return new(today.Year, today, template.Id, template.Title, config.SenderId, blocked, Version(new { context, entries }), entries);
    }
    public async Task<SmsReminderBatch> Create(SmsReminderCreate input, Actor actor, CancellationToken ct)
    {
        if (input is null || input.Id == Guid.Empty || string.IsNullOrWhiteSpace(input.Version)) throw new ArgumentException("A confirmed preview and request identifier are required.");
        var selectedIds = Validate(input.Selection);
        var config = await sender.Configuration(ct);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await BillingLock.Take(c, tx, ct);
        var existing = await c.QuerySingleOrDefaultAsync<Saved>(new CommandDefinition("SELECT * FROM dbo.sms_reminder_batch WHERE id=@Id", new { input.Id }, tx, cancellationToken: ct));
        if (existing is null && await c.ExecuteScalarAsync<int>(new CommandDefinition("""
                SELECT COUNT(*) FROM dbo.sms_reminder_batch b WHERE b.actorid=@actorId AND b.expiresutc>@now
                AND EXISTS(SELECT 1 FROM dbo.sms_reminder_item i WHERE i.batchid=b.id AND i.state='Pending')
                """, new { actorId = actor.Id, now = Now }, tx, cancellationToken: ct)) > 0)
            throw new ConcurrencyConflictException("Your previous list is still sending. Wait for it to finish or stop it first.");
        if (existing is not null)
        {
            var column = existing.CustomerSelection ? "customerid" : "rowid";
            var rows = (await c.QueryAsync<int>(new CommandDefinition($"SELECT {column} FROM dbo.sms_reminder_item WHERE batchid=@Id ORDER BY {column}", new { input.Id }, tx, cancellationToken: ct))).ToArray();
            if (existing.ActorId != actor.Id || existing.PreviewVersion != input.Version || existing.TemplateId != input.Selection.TemplateId || existing.CustomerSelection != (input.Selection.CustomerIds is not null) || existing.CustomMessage != input.Selection.CustomMessage || !rows.SequenceEqual(selectedIds))
                throw new ConcurrencyConflictException("This request identifier has already been used. Make a new preview.");
        }
        else
        {
            var preview = await Preview(c, tx, input.Selection, config, ct);
            if (preview.Version != input.Version) throw new ConcurrencyConflictException("Recipients, settings or balances changed. Make a new preview.");
            if (preview.BlockedReason is not null) throw new ArgumentException(preview.BlockedReason);
            if (!preview.Items.Any(x => x.Eligible)) throw new ArgumentException("No eligible recipients remain in the preview.");
            var now = Now;
            await c.ExecuteAsync(new CommandDefinition("""
                INSERT dbo.sms_reminder_batch(id,actorid,[year],businessdate,templateid,templatetitle,previewversion,configversion,senderid,createdutc,expiresutc,custommessage,customerselection)
                VALUES(@Id,@actorid,@Year,@BusinessDate,@TemplateId,@TemplateTitle,@Version,@configversion,@SenderId,@now,@expires,@CustomMessage,@customerselection)
                """, new { input.Id, actorid = actor.Id, preview.Year, preview.BusinessDate, preview.TemplateId, preview.TemplateTitle, preview.Version,
                    configversion = config.Version, preview.SenderId, now, expires = EndOfBusinessDay(), input.Selection.CustomMessage, customerselection = input.Selection.CustomerIds is not null }, tx, cancellationToken: ct));
            foreach (var item in preview.Items)
                await c.ExecuteAsync(new CommandDefinition("""
                    INSERT dbo.sms_reminder_item(batchid,rowid,account,name,balance,mobile,message,sourceversion,state,description,customerid)
                    VALUES(@batchid,@RowId,@Account,@Name,@Balance,@Mobile,@Message,@Version,@state,@Reason,@CustomerId)
                    """, new { batchid = input.Id, item.RowId, item.Account, item.Name, item.Balance, item.Mobile, item.Message, item.Version, item.CustomerId,
                        state = item.Eligible ? "Pending" : "Skipped", item.Reason }, tx, cancellationToken: ct));
            // Owner decision (24 Dec 2026): a new send replaces the user's previous list; the audit event below keeps the summary.
            var replaced = await c.QuerySingleAsync<int>(new CommandDefinition("EXEC dbo.sms_reminder_replace @ActorId,@Keep,@NowUtc",
                new { ActorId = actor.Id, Keep = input.Id, NowUtc = now }, tx, cancellationToken: ct));
            await Audit(c, tx, clock, actor, "SmsReminderCreated", "SmsReminder", 0,
                new { batchId = input.Id, count = preview.Items.Count, eligible = preview.Items.Count(x => x.Eligible), preview.Year, replacedLists = replaced }, ct);
        }
        var result = (await ReadBatch(c, tx, input.Id, actor, ct))!;
        await tx.CommitAsync(ct);
        return result;
    }
    /// <summary>Queued lists may send until the end of the EAT business day they were confirmed on.</summary>
    private DateTime EndOfBusinessDay() => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(Today.AddDays(1), DateTimeKind.Unspecified), BusinessTime.Zone);
    public async Task<SmsReminderBatch?> Latest(Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var id = await c.QueryFirstOrDefaultAsync<Guid?>(new CommandDefinition(
            "SELECT TOP (1) id FROM dbo.sms_reminder_batch WHERE actorid=@actorId ORDER BY createdutc DESC,id", new { actorId = actor.Id }, cancellationToken: ct));
        return id is { } value ? await ReadBatch(c, null, value, actor, ct) : null;
    }
    public async Task<SmsReminderBatch?> Stop(Guid id, Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await BillingLock.Take(c, tx, ct);
        if (await SavedBatch(c, tx, id, actor, ct) is null) return null;
        var stopped = await c.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.sms_reminder_item SET state='Skipped',description=N'Stopped before sending.',finishedutc=@now WHERE batchid=@id AND state='Pending'",
            new { id, now = Now }, tx, cancellationToken: ct));
        if (stopped > 0) await Audit(c, tx, clock, actor, "SmsReminderStopped", "SmsReminder", 0, new { batchId = id, stopped }, ct);
        var result = await ReadBatch(c, tx, id, actor, ct);
        await tx.CommitAsync(ct);
        return result;
    }
    public async Task<IReadOnlyList<Guid>> QueuedBatches(CancellationToken ct)
    {
        await using var c = await Open(ct);
        return (await c.QueryAsync<Guid>(new CommandDefinition(
            "SELECT batchid FROM dbo.sms_reminder_item WHERE state='Pending' GROUP BY batchid ORDER BY MIN(id)", cancellationToken: ct))).AsList();
    }
    public async Task<bool> DispatchNext(Guid id, CancellationToken ct) => (await Dispatch(id, null, ct)).ItemId is not null;
    private const string Visible = "(b.actorid=@actorId OR EXISTS(SELECT 1 FROM app.Users u WHERE u.Id=@actorId AND u.RoleName='admin'))";
    private static Task<Saved?> SavedBatch(SqlConnection c, DbTransaction? tx, Guid id, Actor actor, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<Saved>(new CommandDefinition($"SELECT b.* FROM dbo.sms_reminder_batch b WHERE b.id=@id AND {Visible}", new { id, actorId = actor.Id }, tx, cancellationToken: ct));
    private static async Task<SmsReminderBatch?> ReadBatch(SqlConnection c, DbTransaction? tx, Guid id, Actor actor, CancellationToken ct, int? itemId = null)
    {
        var saved = await SavedBatch(c, tx, id, actor, ct);
        if (saved is null) return null;
        var items = (await c.QueryAsync<SmsReminderItem>(new CommandDefinition("""
            SELECT id AS Id,rowid AS RowId,account AS Account,name AS Name,balance AS Balance,mobile AS Mobile,message AS Message,state AS State,description AS Description,customerid AS CustomerId
            FROM dbo.sms_reminder_item WHERE batchid=@id AND (@itemId IS NULL OR id=@itemId) ORDER BY id
            """, new { id, itemId }, tx, cancellationToken: ct))).AsList();
        return new(saved.Id, saved.Year, saved.TemplateTitle, saved.SenderId, saved.CreatedUtc, saved.ExpiresUtc, items);
    }
    public async Task<SmsReminderBatch?> Batch(Guid id, Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await ReadBatch(c, null, id, actor, ct);
    }
    public async Task<SmsReminderHistory> History(int skip, int take, Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var args = new { actorId = actor.Id, skip = Math.Max(0, skip), take = Math.Clamp(take, 1, 100) };
        var total = await c.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT COUNT(*) FROM dbo.sms_reminder_batch b WHERE {Visible}", args, tx, cancellationToken: ct));
        var items = (await c.QueryAsync<SmsReminderSummary>(new CommandDefinition($"""
            SELECT b.id AS Id,b.[year] AS Year,b.templatetitle AS TemplateTitle,b.createdutc AS CreatedUtc,
                COUNT(i.id) AS Total,SUM(CASE WHEN i.state='Pending' THEN 1 ELSE 0 END) AS Pending,
                SUM(CASE WHEN i.state='Accepted' THEN 1 ELSE 0 END) AS Accepted,
                SUM(CASE WHEN i.state IN ('Unknown','Dispatching') THEN 1 ELSE 0 END) AS Unconfirmed
            FROM dbo.sms_reminder_batch b JOIN dbo.sms_reminder_item i ON i.batchid=b.id WHERE {Visible}
            GROUP BY b.id,b.[year],b.templatetitle,b.createdutc ORDER BY b.createdutc DESC,b.id
            OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
            """, args, tx, cancellationToken: ct))).AsList();
        await tx.CommitAsync(ct);
        return new(items, total);
    }
    public async Task<SmsReminderBatch?> SendNext(Guid id, Actor actor, CancellationToken ct, bool compact = false)
    {
        var (found, itemId) = await Dispatch(id, actor, ct);
        if (!found) return null;
        await using var c = await Open(CancellationToken.None);
        return await ReadBatch(c, null, id, actor, CancellationToken.None, compact ? itemId ?? 0 : null);
    }
    /// <summary>Claims and sends one Pending recipient. A null actor is the background sender, already bound to this tenant.</summary>
    private async Task<(bool Found, int? ItemId)> Dispatch(Guid id, Actor? actor, CancellationToken ct)
    {
        var config = await sender.Configuration(ct);
        await using var c = await Open(ct);
        Pending? next;
        Saved? saved;
        await using (var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            await BillingLock.Take(c, tx, ct);
            saved = actor is null
                ? await c.QuerySingleOrDefaultAsync<Saved>(new CommandDefinition("SELECT * FROM dbo.sms_reminder_batch WHERE id=@id", new { id }, tx, cancellationToken: ct))
                : await SavedBatch(c, tx, id, actor, ct);
            if (saved is null) return (false, null);
            next = await c.QueryFirstOrDefaultAsync<Pending>(new CommandDefinition("""
                SELECT TOP (1) id AS Id,rowid AS RowId,mobile AS Mobile,message AS Message,sourceversion AS SourceVersion,customerid AS CustomerId,account AS Account,balance AS Balance
                FROM dbo.sms_reminder_item WITH(UPDLOCK,HOLDLOCK) WHERE batchid=@id AND state='Pending' ORDER BY id
                """, new { id }, tx, cancellationToken: ct));
            if (next is null) { await tx.CommitAsync(ct); return (true, null); }
            if (saved.Automatic && !await MonthlyEnabled(c, tx, ct))
            {
                // M25: switching monthly reminders off stops the automatic recipients still waiting (lists sent by hand are unaffected).
                await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.sms_reminder_item SET state='Skipped',description=@description,claimedutc=@now,finishedutc=@now WHERE id=@itemId AND state='Pending'",
                    new { description = MonthlyOff, now = Now, itemId = next.Id }, tx, cancellationToken: ct));
                await LogReminder(c, tx, next, "skipped", MonthlyOff, ct);
                await tx.CommitAsync(ct);
                return (true, next.Id);
            }
            string? blocked = saved.ExpiresUtc <= Now || saved.BusinessDate != Today || saved.Year != Today.Year ? "This batch expired. Make a new preview for the current business date." : null;
            if (blocked is null)
            {
                try
                {
                    var preview = await Preview(c, tx, new(saved.TemplateId, saved.CustomerSelection ? [] : [next.RowId!.Value], saved.CustomMessage, saved.CustomerSelection ? [next.CustomerId!.Value] : null), config, ct);
                    var row = preview.Items.Single();
                    blocked = preview.BlockedReason ?? (!row.Eligible ? row.Reason : row.Version != next.SourceVersion ? "Recipient, template, balance or settings changed. Make a new preview." : null);
                }
                catch (ArgumentException) { blocked = "The saved template or settings are no longer available. Make a new preview."; }
            }
            await c.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.sms_reminder_item SET state=@state,description=@description,claimedutc=@now,finishedutc=@finished
                WHERE id=@itemId AND state='Pending'
                """, new { state = blocked is null ? "Dispatching" : "Blocked", description = blocked, now = Now,
                    finished = blocked is null ? (DateTime?)null : Now, itemId = next.Id }, tx, cancellationToken: ct));
            if (blocked is not null && saved.Automatic) await LogReminder(c, tx, next, "failed", blocked, ct);
            await tx.CommitAsync(ct); // durable claim BEFORE HTTP; never hold a database transaction over the gateway call
            if (blocked is not null) return (true, next.Id);
        }
        string state; string description;
        try
        {
            var result = await sender.Send(next.Mobile!, next.Message, saved.ConfigVersion, ct);
            state = result.State;
            description = state switch { "Accepted" => "Accepted by the SMS API; delivery is not confirmed.",
                "Rejected" => "The SMS API rejected the message. It will not be retried.", _ => "The gateway outcome is unknown. Check with the provider before any new send." };
        }
        catch (ArgumentException) { state = "Blocked"; description = "The SMS configuration changed or is unavailable. No HTTP send was attempted."; }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException)
        { state = "Unknown"; description = "The gateway outcome is unknown. Check with the provider before any new send."; }
        // Complete after cancellation too. A process/write failure leaves Dispatching, which is never resent.
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.sms_reminder_item SET state=@state,description=@description,finishedutc=@now WHERE id=@itemId AND state='Dispatching'",
            new { state, description, now = Now, itemId = next.Id }, cancellationToken: CancellationToken.None));
        if (saved.Automatic)
            await LogReminder(c, null, next, state == "Accepted" ? "done" : "failed",
                state == "Accepted" ? SentLine(next.Balance) : description, CancellationToken.None);
        return (true, next.Id);
    }
}
