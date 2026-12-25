using System.Data;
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
        if (update.TemplateId is { } templateId)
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

    public Task<MonthlyRunOutcome> RunDue(CancellationToken ct) => throw new NotImplementedException();
    public Task<int> FinishRuns(CancellationToken ct) => throw new NotImplementedException();
}
