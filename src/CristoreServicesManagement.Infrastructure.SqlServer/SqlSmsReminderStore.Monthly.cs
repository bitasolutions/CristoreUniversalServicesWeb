using System.Data;
using System.Globalization;
using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

// M25 monthly balance reminders: settings, and the scheduler's run (queued as an automatic M19 list, sent by SmsReminderQueue).
public sealed partial class SqlSmsReminderStore
{
    private const string NoTemplate = "Choose the SMS template for monthly reminders.";
    private const string StaleMonthly = "The monthly reminder settings were changed by someone else. Reload and try again.";

    private sealed record MonthlySettings(bool Enabled, int? Day, string? Time, int? TemplateId, string? TemplateTitle, DateTime? SinceUtc)
    {
        public int DayOrDefault => Day ?? 1;
        public string TimeOrDefault => string.IsNullOrWhiteSpace(Time) ? MonthlyReminderRules.DefaultTime : Time.Trim();
        public DateTime? SinceEat => SinceUtc is { } s ? BusinessTime.Now(new DateTimeOffset(DateTime.SpecifyKind(s, DateTimeKind.Utc))) : null;
    }

    private DateTime NowEat => BusinessTime.Now(clock.GetUtcNow());

    private static async Task<MonthlySettings> ReadMonthly(SqlConnection c, DbTransaction? tx, bool update, CancellationToken ct) =>
        await c.QuerySingleOrDefaultAsync<MonthlySettings>(new CommandDefinition($"""
            SELECT TOP (1) d.ReminderEnabled AS Enabled, CONVERT(int, d.ReminderDay) AS Day, d.ReminderTime AS Time, d.ReminderTemplateId AS TemplateId,
                t.messagetitle AS TemplateTitle, d.ReminderSinceUtc AS SinceUtc
            FROM dbo.company_details d {(update ? "WITH (UPDLOCK, HOLDLOCK)" : "")}
            LEFT JOIN dbo.TblSms t ON t.id = d.ReminderTemplateId AND t.templatetype = 'Sms'
            ORDER BY d.idcompany
            """, transaction: tx, cancellationToken: ct)) ?? throw new ArgumentException("Save company settings first.");

    private static string MonthlyVersion(MonthlySettings s) => Version(new { s.Enabled, s.Day, s.Time, s.TemplateId });

    private async Task<MonthlyReminderSettingsView> MonthlyView(SqlConnection c, DbTransaction? tx, MonthlySettings s, CancellationToken ct)
    {
        var last = await c.QueryFirstOrDefaultAsync<MonthlyRunSummary>(new CommandDefinition("""
            SELECT TOP (1) [year] AS Year, CONVERT(int, [month]) AS Month, status AS Status, queued AS Queued, skipped AS Skipped,
                sent AS Sent, failed AS Failed, message AS Message
            FROM dbo.monthly_reminder_run ORDER BY [year] DESC, [month] DESC
            """, transaction: tx, cancellationToken: ct));
        DateTime? next = null;
        if (s.Enabled)
        {
            var now = NowEat;
            var ran = last is not null && last.Year == now.Year && last.Month == now.Month && last.Status != "blocked";
            next = MonthlyReminderRules.NextRunEat(now, s.DayOrDefault, s.TimeOrDefault, s.SinceEat, ran);
        }
        return new(s.Enabled, s.DayOrDefault, s.TimeOrDefault, s.TemplateId, s.TemplateTitle, last, next, MonthlyVersion(s));
    }

    public async Task<MonthlyReminderSettingsView> Settings(CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await MonthlyView(c, null, await ReadMonthly(c, null, false, ct), ct);
    }

    public async Task<MonthlyReminderSettingsView> SaveSettings(MonthlyReminderSettingsUpdate update, Actor actor, CancellationToken ct)
    {
        if (update is null) throw new ArgumentException("Enter the monthly reminder settings.");
        var (day, time) = MonthlyReminderRules.Validate(update.Day, update.Time);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var before = await ReadMonthly(c, tx, true, ct);
        if (update.Version != MonthlyVersion(before)) throw new ConcurrencyConflictException(StaleMonthly);
        // Only switching on needs a template that still exists; switching off always works (spec).
        if (update.Enabled && update.TemplateId is { } templateId)
        {
            var exists = await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.TblSms WHERE id=@templateId AND templatetype='Sms'",
                new { templateId }, tx, cancellationToken: ct));
            if (exists == 0) throw new ArgumentException(NoTemplate);
        }
        else if (update.Enabled) throw new ArgumentException(NoTemplate);

        // Switching on, or moving the day/time while on, starts from the next scheduled moment (no backlog is sent).
        var restart = update.Enabled && (!before.Enabled || before.DayOrDefault != day || before.TimeOrDefault != time);
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.company_details SET ReminderEnabled=@Enabled, ReminderDay=@day, ReminderTime=@time, ReminderTemplateId=@TemplateId,
                ReminderSinceUtc=CASE WHEN @restart=1 THEN @now ELSE ReminderSinceUtc END
            WHERE idcompany=(SELECT TOP (1) idcompany FROM dbo.company_details ORDER BY idcompany)
            """, new { update.Enabled, day, time = Ansi(time, 5), update.TemplateId, restart, now = Now }, tx, cancellationToken: ct));
        var after = await ReadMonthly(c, tx, false, ct);
        await Audit(c, tx, clock, actor, "MonthlyRemindersSaved", "MonthlyReminders", 0, new
        {
            before = new { before.Enabled, before.Day, before.Time, before.TemplateId },
            after = new { after.Enabled, after.Day, after.Time, after.TemplateId }
        }, ct);
        var view = await MonthlyView(c, tx, after, ct);
        await tx.CommitAsync(ct);
        return view;
    }

    private const string MonthlyOff = "Monthly reminders are switched off.";
    private const string NotSentInTime = "Not sent by the end of the reminder day.";
    private static string SentLine(decimal balance) => "Monthly reminder sent (KSh " + balance.ToString("N2", CultureInfo.InvariantCulture) + ")";
    private static string Summary(int year, int month, int sent, int skipped, int failed) =>
        $"{new DateTime(year, month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture)}: {sent} sent, {skipped} skipped, {failed} failed";

    private sealed record MonthRun(int Id, string Status, Guid? BatchId, DateTime AttemptDate);

    private static async Task<bool> MonthlyEnabled(SqlConnection c, DbTransaction tx, CancellationToken ct) =>
        await c.ExecuteScalarAsync<bool?>(new CommandDefinition("SELECT TOP (1) ReminderEnabled FROM dbo.company_details ORDER BY idcompany",
            transaction: tx, cancellationToken: ct)) == true;

    private Task LogReminder(SqlConnection c, DbTransaction? tx, Pending item, string status, string message, CancellationToken ct) =>
        AutomationLogSql.Write(c, tx, new(AutomationKinds.Reminder, status, item.CustomerId, item.Account, item.Mobile, null, message, null), clock, ct);

    private Task LogRun(SqlConnection c, DbTransaction tx, string status, string message, CancellationToken ct) =>
        AutomationLogSql.Write(c, tx, new(AutomationKinds.Reminder, status, null, null, null, null, message, null), clock, ct);

    /// <summary>Writes this month's run row (the unique year/month key is what keeps a month to one run).</summary>
    private async Task SaveRun(SqlConnection c, DbTransaction tx, MonthRun? run, DateTime today, string status, Guid? batchId,
        int queued, int skipped, int? sent, int? failed, string? message, CancellationToken ct)
    {
        var args = new { run?.Id, year = today.Year, month = today.Month, status, batchId, now = Now, today, queued, skipped, sent, failed,
            message = message is { Length: > 200 } ? message[..200] : message, finished = status == "done" ? Now : (DateTime?)null };
        await c.ExecuteAsync(new CommandDefinition(run is null
            ? """
              INSERT dbo.monthly_reminder_run([year],[month],status,batchid,startedutc,attemptdate,finishedutc,queued,skipped,sent,failed,message)
              VALUES(@year,@month,@status,@batchId,@now,@today,@finished,@queued,@skipped,@sent,@failed,@message)
              """
            : """
              UPDATE dbo.monthly_reminder_run SET status=@status,batchid=@batchId,startedutc=@now,attemptdate=@today,finishedutc=@finished,
                  queued=@queued,skipped=@skipped,sent=@sent,failed=@failed,message=@message WHERE id=@Id
              """, args, tx, cancellationToken: ct));
    }

    public Task<MonthlyRunOutcome> RunDue(CancellationToken ct) => Run(false, ct);

    /// <summary>M26 real test run: as RunDue but ignoring the set day and time; still off when switched off, and once a month.</summary>
    public Task<MonthlyRunOutcome> RunNow(CancellationToken ct) => Run(true, ct);

    private async Task<MonthlyRunOutcome> Run(bool ignoreSchedule, CancellationToken ct)
    {
        await using var c = await Open(ct);
        // Off (the default) means this tenant is not touched: nothing is written, nothing is queued.
        bool Due(MonthlySettings s, DateTime at) => s.Enabled && (ignoreSchedule || MonthlyReminderRules.IsDue(at, s.DayOrDefault, s.TimeOrDefault, s.SinceEat));
        var current = await ReadMonthly(c, null, false, ct);
        if (!Due(current, NowEat)) return ignoreSchedule ? MonthlyRunOutcome.Off : MonthlyRunOutcome.NotDue;
        var config = await sender.Configuration(ct);
        var now = NowEat;
        var today = now.Date;
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await BillingLock.Take(c, tx, ct);
        var settings = await ReadMonthly(c, tx, false, ct);
        var run = await c.QuerySingleOrDefaultAsync<MonthRun>(new CommandDefinition("""
            SELECT id AS Id, status AS Status, batchid AS BatchId, CONVERT(datetime2, attemptdate) AS AttemptDate
            FROM dbo.monthly_reminder_run WITH (UPDLOCK, HOLDLOCK) WHERE [year]=@Year AND [month]=@Month
            """, new { today.Year, today.Month }, tx, cancellationToken: ct));
        // A blocked month is tried again once a day until the month ends; a sending or finished month is never run again.
        if (!Due(settings, now) || (run is not null && (run.Status != "blocked" || (!ignoreSchedule && run.AttemptDate.Date == today))))
        {
            await tx.CommitAsync(ct);
            return !ignoreSchedule ? MonthlyRunOutcome.NotDue : !settings.Enabled ? MonthlyRunOutcome.Off : MonthlyRunOutcome.AlreadyRan;
        }

        string? blocked = settings.TemplateId is null || settings.TemplateTitle is null ? "The saved SMS template is no longer available." : null;
        var rows = blocked is null ? await SqlBillingStore.OwingRows(c, tx, today, ct) : [];
        var items = new List<SmsReminderRecipient>();
        string? previewVersion = null; var title = settings.TemplateTitle ?? ""; var senderId = "";
        if (blocked is null)
            try
            {
                foreach (var chunk in rows.Chunk(5000))
                {
                    var preview = await Preview(c, tx, new SmsReminderInput(settings.TemplateId!.Value, chunk), config, ct);
                    blocked ??= preview.BlockedReason;
                    previewVersion ??= preview.Version; title = preview.TemplateTitle; senderId = preview.SenderId ?? "";
                    items.AddRange(preview.Items);
                }
            }
            catch (ArgumentException e) { blocked = e.Message; }
        if (blocked is null && rows.Length > 0) blocked = config.Error;
        if (blocked is not null)
        {
            await SaveRun(c, tx, run, today, "blocked", null, 0, 0, null, null, blocked, ct);
            await LogRun(c, tx, "failed", "Monthly reminders not sent: " + blocked, ct);
            await tx.CommitAsync(ct);
            return MonthlyRunOutcome.Blocked;
        }
        if (rows.Length == 0)
        {
            await SaveRun(c, tx, run, today, "done", null, 0, 0, 0, 0, null, ct);
            await LogRun(c, tx, "done", Summary(today.Year, today.Month, 0, 0, 0), ct);
            await tx.CommitAsync(ct);
            return MonthlyRunOutcome.NothingOwed;
        }

        // Lists over 5,000 rows are previewed in parts; a number shared across parts is still sent only once (to nobody).
        var shared = items.Where(x => x.Mobile is not null).GroupBy(x => x.Mobile).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        items = items.Select(x => x.Eligible && shared.Contains(x.Mobile) ? x with { Eligible = false, Reason = "This number occurs more than once in the selection." } : x).ToList();
        var id = Guid.NewGuid();
        await c.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.sms_reminder_batch(id,actorid,[year],businessdate,templateid,templatetitle,previewversion,configversion,senderid,createdutc,expiresutc,custommessage,customerselection,automatic)
            VALUES(@id,0,@Year,@today,@templateId,@title,@previewVersion,@configVersion,@senderId,@now,@expires,NULL,0,1)
            """, new { id, today.Year, today, templateId = settings.TemplateId, title, previewVersion, configVersion = config.Version ?? "",
                senderId, now = Now, expires = EndOfBusinessDay() }, tx, cancellationToken: ct));
        foreach (var item in items)
        {
            await c.ExecuteAsync(new CommandDefinition("""
                INSERT dbo.sms_reminder_item(batchid,rowid,account,name,balance,mobile,message,sourceversion,state,description,customerid)
                VALUES(@id,@RowId,@Account,@Name,@Balance,@Mobile,@Message,@Version,@state,@Reason,@CustomerId)
                """, new { id, item.RowId, item.Account, item.Name, Balance = item.Balance ?? 0, item.Mobile, item.Message, item.Version, item.CustomerId,
                    state = item.Eligible ? "Pending" : "Skipped", item.Reason }, tx, cancellationToken: ct));
            if (!item.Eligible)
                await AutomationLogSql.Write(c, tx, new(AutomationKinds.Reminder, "skipped", item.CustomerId, item.Account, item.Mobile, null,
                    item.Reason ?? "Not eligible for a reminder.", null), clock, ct);
        }
        var queued = items.Count(x => x.Eligible);
        await SaveRun(c, tx, run, today, "sending", id, queued, items.Count - queued, null, null, null, ct);
        await tx.CommitAsync(ct);
        return MonthlyRunOutcome.Started;
    }

    /// <summary>
    /// M26 reminder preview: who this month's automatic run would queue, with the same list builder RunDue uses (OwingRows, then
    /// Preview in parts of 5,000). Read-only and rolled back; no billing lock. Rows: the first 200.
    /// </summary>
    public async Task<MonthlyReminderPreview> PreviewMonth(int? templateId, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var settings = await ReadMonthly(c, null, false, ct);
        var template = templateId ?? settings.TemplateId;
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            string? title = template == settings.TemplateId ? settings.TemplateTitle : await c.ExecuteScalarAsync<string?>(new CommandDefinition(
                "SELECT messagetitle FROM dbo.TblSms WHERE id=@template AND templatetype='Sms'", new { template }, tx, cancellationToken: ct));
            if (template is null || title is null)
                return new(settings.Enabled, template, null, template is null ? NoTemplate : "The saved SMS template is no longer available.", 0, 0, 0, [], []);
            var config = await sender.Configuration(ct);
            var rows = await SqlBillingStore.OwingRows(c, tx, NowEat.Date, ct);
            var items = new List<SmsReminderRecipient>();
            string? blocked = null;
            try
            {
                foreach (var chunk in rows.Chunk(5000))
                {
                    var preview = await Preview(c, tx, new SmsReminderInput(template.Value, chunk), config, ct);
                    blocked ??= preview.BlockedReason;
                    title = preview.TemplateTitle;
                    items.AddRange(preview.Items);
                }
            }
            catch (ArgumentException e) { blocked = e.Message; }
            if (blocked is null && rows.Length > 0) blocked = config.Error;
            var shared = items.Where(x => x.Mobile is not null).GroupBy(x => x.Mobile).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            items = items.Select(x => x.Eligible && shared.Contains(x.Mobile) ? x with { Eligible = false, Reason = "This number occurs more than once in the selection." } : x).ToList();
            var reasons = items.Where(x => !x.Eligible).GroupBy(x => x.Reason ?? "Not eligible for a reminder.")
                .Select(g => new ReasonCount(g.Key, g.Count())).OrderByDescending(r => r.Count).ToList();
            var eligible = items.Count(x => x.Eligible);
            return new(settings.Enabled, template, title, blocked, rows.Length, eligible, items.Count - eligible, reasons, items.Take(200).ToList());
        }
        finally { await tx.RollbackAsync(CancellationToken.None); }
    }

    public async Task<int> FinishRuns(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var ids = (await c.QueryAsync<int>(new CommandDefinition("SELECT id FROM dbo.monthly_reminder_run WHERE status='sending' ORDER BY id", cancellationToken: ct))).AsList();
        var closed = 0;
        foreach (var runId in ids)
        {
            await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await BillingLock.Take(c, tx, ct);
            var run = await c.QuerySingleOrDefaultAsync<(int Year, int Month, Guid? BatchId, DateTime? Expires)>(new CommandDefinition("""
                SELECT r.[year], CONVERT(int, r.[month]), r.batchid, b.expiresutc
                FROM dbo.monthly_reminder_run r LEFT JOIN dbo.sms_reminder_batch b ON b.id=r.batchid WHERE r.id=@runId AND r.status='sending'
                """, new { runId }, tx, cancellationToken: ct));
            if (run == default) { await tx.CommitAsync(ct); continue; }
            var expired = run.Expires is null || run.Expires <= Now;
            if (expired)
                foreach (var item in await c.QueryAsync<Pending>(new CommandDefinition("""
                    SELECT id AS Id,rowid AS RowId,mobile AS Mobile,message AS Message,sourceversion AS SourceVersion,customerid AS CustomerId,account AS Account,balance AS Balance
                    FROM dbo.sms_reminder_item WITH (UPDLOCK, HOLDLOCK) WHERE batchid=@BatchId AND state='Pending' ORDER BY id
                    """, new { run.BatchId }, tx, cancellationToken: ct)))
                {
                    await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.sms_reminder_item SET state='Blocked',description=@NotSentInTime,finishedutc=@now WHERE id=@Id AND state='Pending'",
                        new { NotSentInTime, now = Now, item.Id }, tx, cancellationToken: ct));
                    await LogReminder(c, tx, item, "failed", NotSentInTime, ct);
                }
            var states = (await c.QueryAsync<(string State, int Count)>(new CommandDefinition(
                "SELECT state, COUNT(*) FROM dbo.sms_reminder_item WHERE batchid=@BatchId GROUP BY state", new { run.BatchId }, tx, cancellationToken: ct))).ToDictionary(x => x.State, x => x.Count);
            int Of(string s) => states.GetValueOrDefault(s);
            if (!expired && Of("Pending") + Of("Dispatching") > 0) { await tx.CommitAsync(ct); continue; }
            var sent = Of("Accepted"); var skipped = Of("Skipped"); var failed = states.Values.Sum() - sent - skipped;
            await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.monthly_reminder_run SET status='done',finishedutc=@now,sent=@sent,skipped=@skipped,failed=@failed WHERE id=@runId",
                new { now = Now, sent, skipped, failed, runId }, tx, cancellationToken: ct));
            await LogRun(c, tx, "done", Summary(run.Year, run.Month, sent, skipped, failed), ct);
            await tx.CommitAsync(ct);
            closed++;
        }
        return closed;
    }
}
