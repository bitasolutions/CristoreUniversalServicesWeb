using System.Data.Common;
using System.Security.Cryptography;
using System.Text.Json;
using CristoreServicesManagement.Application;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>Helpers shared by the M12 stores (the same conventions every earlier store repeats privately).</summary>
internal static class StoreSql
{
    public const string Stale = "This record was changed since you opened it. Reload it and try again.";
    public static DbString Ansi(string? value, int length) => new() { Value = value, IsAnsi = true, Length = length };
    public static string Like(string value) => value.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
    public static string Version(object row) => Convert.ToBase64String(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(row)))[..22];

    /// <summary>A LIKE pattern, or a DbString whose value is null (Dapper cannot bind a null DbString instance).</summary>
    public static DbString Search(string? search)
    {
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (term is { Length: > 100 }) throw new ArgumentException("Search must be at most 100 characters.");
        return Ansi(term is null ? null : "%" + Like(term) + "%", 255);
    }

    /// <summary>The signed-in user's name, cut to the varchar(45) the business tables use.</summary>
    public static async Task<string> Username(SqlConnection c, DbTransaction tx, Actor actor, CancellationToken ct)
    {
        var name = await c.ExecuteScalarAsync<string?>(new CommandDefinition("SELECT Username FROM app.Users WHERE Id=@Id", new { actor.Id }, tx, cancellationToken: ct)) ?? "web";
        return name.Length > 45 ? name[..45] : name;
    }

    /// <summary>The next gap-free document number of a kind (Invoice, Receipt), taken inside the saving transaction.</summary>
    public static async Task<int> NextNumber(SqlConnection c, DbTransaction tx, string kind, CancellationToken ct) =>
        await c.QuerySingleAsync<int>(new CommandDefinition(
            "UPDATE dbo.document_counter WITH (UPDLOCK, HOLDLOCK) SET nextnumber = nextnumber + 1 OUTPUT deleted.nextnumber WHERE kind=@kind",
            new { kind = Ansi(kind, 12) }, tx, cancellationToken: ct));

    /// <summary>M21 &lt;Paybill&gt; value: the M-Pesa settings Shortcode, else HoCode; null when neither is set.</summary>
    public static Task<string?> Paybill(SqlConnection c, DbTransaction? tx, CancellationToken ct) =>
        c.ExecuteScalarAsync<string?>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.tblMpesaApiAuth', N'U') IS NOT NULL
                SELECT TOP (1) COALESCE(NULLIF(LTRIM(RTRIM(Shortcode)),''),NULLIF(LTRIM(RTRIM(HoCode)),'')) FROM dbo.tblMpesaApiAuth ORDER BY Id
            """, transaction: tx, cancellationToken: ct));

    public static Task Audit(SqlConnection c, DbTransaction tx, TimeProvider clock, Actor actor, string action, string entity, int id, object details, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,@action,@entity,@entityId,@details,@now,@CorrelationId)",
            new { actor.Id, action, entity, entityId = id, details = JsonSerializer.Serialize(details), now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId }, tx, cancellationToken: ct));
}
