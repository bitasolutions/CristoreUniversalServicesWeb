using System.Data.Common;
using System.Security.Cryptography;
using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M08 message templates on the canonical desktop dbo.TblSms (Frm/Communication/Templates/SmsTemplate port; identical in -lic).
/// The desktop saved new rows or updated by id with no concurrency check and allowed empty and duplicate titles. Here the
/// title and message are required, new or renamed titles must be unique (the payment-receipt flow finds its template by
/// title), saves are stale-checked with a content version token and every change is audited. No delete, like the desktop.
/// </summary>
public sealed class SqlMessageTemplateStore(ITenantConnectionFactory connections, TimeProvider clock) : IMessageTemplateStore
{
    private const string Columns = """
        id AS Id, messagetitle AS Title, template AS Template, memberidentifiers AS Member, balanceidentifiers AS Balance,
        nameidentifiers AS Name, telidentifiers AS Tel, paididentifiers AS Paid, monthidentifiers AS Month
        """;
    private const string StaleMessage = "This template was changed since you opened it. Reload it and try again.";

    private static DbString Ansi(string? value, int length) => new() { Value = value, IsAnsi = true, Length = length };
    private static string Like(string value) => value.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);

    public async Task<MessageTemplatePage> Templates(string? search, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (term is { Length: > 100 }) throw new ArgumentException("Search must be at most 100 characters.");
        var args = new { type = Ansi(MessageTemplateRules.Type, 100), pattern = Ansi(term is null ? null : "%" + Like(term) + "%", 255), skip, take };
        const string where = "WHERE templatetype=@type AND (@pattern IS NULL OR messagetitle LIKE @pattern OR template LIKE @pattern)";
        await using var c = await Open(ct);
        var total = await c.QuerySingleAsync<int>(new CommandDefinition($"SELECT COUNT(*) FROM dbo.TblSms {where}", args, cancellationToken: ct));
        var rows = await c.QueryAsync<Row>(new CommandDefinition(
            $"SELECT {Columns} FROM dbo.TblSms {where} ORDER BY id OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, cancellationToken: ct));
        return new(rows.Select(View).ToList(), total);
    }

    public async Task<MessageTemplateView?> Template(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var row = await Load(c, null, id, ct);
        return row is null ? null : View(row);
    }

    public async Task<MessageTemplateView> Create(MessageTemplateInput input, Actor actor, CancellationToken ct)
    {
        var v = MessageTemplateRules.Normalize(input?.Title, input?.Template);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await EnsureTitleFree(c, tx, 0, v.Title, ct);
        var id = await c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.TblSms(templatetype,messagetitle,template,memberidentifiers,balanceidentifiers,nameidentifiers,telidentifiers,paididentifiers,monthidentifiers)
            VALUES(@type,@Title,@Template,@Member,@Balance,@Name,@Tel,@Paid,@Month);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """, Args(0, v), tx, cancellationToken: ct));
        var after = (await Load(c, tx, id, ct))!;
        await Audit(c, tx, actor, "MessageTemplateCreated", id, new { after }, ct);
        await tx.CommitAsync(ct);
        return View(after);
    }

    public async Task<MessageTemplateView?> Update(int id, MessageTemplateUpdate update, Actor actor, CancellationToken ct)
    {
        var x = update?.Changes ?? throw new ArgumentException("Template details are required.");
        var v = MessageTemplateRules.Normalize(x.Title, x.Template);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await Load(c, tx, id, ct, locked: true);
        if (before is null) return null;
        if (update.Version != Version(before)) throw new ConcurrencyConflictException(StaleMessage);
        // Legacy duplicate or empty titles stay editable as long as the title is not changed.
        if (!string.Equals(before.Title ?? "", v.Title, StringComparison.OrdinalIgnoreCase)) await EnsureTitleFree(c, tx, id, v.Title, ct);
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.TblSms SET messagetitle=@Title,template=@Template,memberidentifiers=@Member,balanceidentifiers=@Balance,nameidentifiers=@Name,
              telidentifiers=@Tel,paididentifiers=@Paid,monthidentifiers=@Month WHERE id=@id
            """, Args(id, v), tx, cancellationToken: ct));
        var after = (await Load(c, tx, id, ct))!;
        await Audit(c, tx, actor, "MessageTemplateUpdated", id, new { before, after }, ct);
        await tx.CommitAsync(ct);
        return View(after);
    }

    private static object Args(int id, MessageTemplateRules.Values v) => new
    {
        id, type = Ansi(MessageTemplateRules.Type, 100), Title = Ansi(v.Title, MessageTemplateRules.TitleMax), Template = Ansi(v.Template, MessageTemplateRules.TemplateMax),
        Member = Ansi(v.Member, 55), Balance = Ansi(v.Balance, 55), Name = Ansi(v.Name, 55), Tel = Ansi(v.Tel, 55), Paid = Ansi(v.Paid, 55), Month = Ansi(v.Month, 55)
    };

    private static async Task EnsureTitleFree(SqlConnection c, DbTransaction tx, int id, string title, CancellationToken ct)
    {
        var taken = await c.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT TOP (1) id FROM dbo.TblSms WITH (UPDLOCK, HOLDLOCK) WHERE UPPER(LTRIM(RTRIM(messagetitle)))=@title AND id<>@id",
            new { title = Ansi(title, MessageTemplateRules.TitleMax), id }, tx, cancellationToken: ct));
        if (taken is not null) throw new ArgumentException($"A template titled {title} already exists. Choose another title.");
    }

    private static Task<Row?> Load(SqlConnection c, DbTransaction? tx, int id, CancellationToken ct, bool locked = false) =>
        c.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(
            $"SELECT {Columns} FROM dbo.TblSms {(locked ? "WITH (UPDLOCK, HOLDLOCK)" : "")} WHERE id=@id AND templatetype=@type",
            new { id, type = Ansi(MessageTemplateRules.Type, 100) }, tx, cancellationToken: ct));

    private static MessageTemplateView View(Row r)
    {
        // Same rule as desktop RecreateMessage: a token is replaced only when its identifier column is set.
        var used = new[] { r.Member, r.Balance, r.Name, r.Tel, r.Paid, r.Month }.Where(f => !string.IsNullOrEmpty(f)).Select(f => f!.Trim()).ToList();
        return new(r.Id, r.Title ?? "", r.Template ?? "", used, Version(r));
    }

    private static string Version(Row r) => Convert.ToBase64String(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(r)))[..22];

    private async Task Audit(SqlConnection c, DbTransaction tx, Actor actor, string action, int id, object details, CancellationToken ct) =>
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,@action,N'MessageTemplate',@entityId,@details,@now,@CorrelationId)",
            new { actor.Id, action, entityId = id, details = JsonSerializer.Serialize(details), now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId }, tx, cancellationToken: ct));

    private sealed record Row(int Id, string? Title, string? Template, string? Member, string? Balance, string? Name, string? Tel, string? Paid, string? Month);
}
