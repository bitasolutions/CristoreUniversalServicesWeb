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
/// M06 tenant settings on the canonical single-row tables dbo.company_details and dbo.tblsmssettings. Port of desktop
/// Frm/Estate/CompanyDetail and Frm/Communication/Settings/SmsSettings (identical in -lic). The desktop saved the whole row
/// with no concurrency check and displayed stored secrets; here saves are stale-checked with a content version token and
/// secrets are write-only (never returned, never audited). See docs/modules/M06-M10-settings-roles-messaging-mpesa-plan.md.
/// </summary>
public sealed class SqlSettingsStore(ITenantConnectionFactory connections, TimeProvider clock, IDesktopSecretProtector protector) : ISettingsStore
{
    private const string CompanyColumns = """
        idcompany AS Id, name AS Name, address AS Address, contact AS Contact, email AS Email, footer1 AS Footer1, footer2 AS Footer2, lnm AS Lnm,
        image AS Image, SendPaymentReceipt, AutoClear, EnableWhatsApp, MpesaApi, ServerUrl, UseWhatApi, WhatApibaseUrl AS WhatApiBaseUrl,
        WhatApiKey, InstanceName, SenderNo, CurrentMonthAsStartMonth, UseSmsGatewayApp, ManualMatchReceipt
        """;
    private const string SmsColumns = """
        id AS Id, comno AS ComNo, baud AS Baud, gsmtimeout AS GsmTimeOut, apiaddress AS ApiAddress, apikey AS ApiKey, senderid AS SenderId,
        partnerid AS PartnerId, mode AS Mode, pin AS Pin, whatsapp AS WhatsApp
        """;
    private const string StaleMessage = "These settings were changed since you opened them. Reload them and try again.";

    private static DbString Ansi(string? value, int length) => new() { Value = value, IsAnsi = true, Length = length };
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);

    public async Task<CompanySettingsView?> Company(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var row = await LoadCompany(c, null, ct);
        return row is null ? null : View(row);
    }

    public async Task<byte[]?> Logo(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var image = await c.QuerySingleOrDefaultAsync<byte[]?>(new CommandDefinition("SELECT TOP (1) image FROM dbo.company_details ORDER BY idcompany", cancellationToken: ct));
        return image is { Length: > 0 } ? image : null;
    }

    public async Task<CompanySettingsView> SaveCompany(CompanySettingsUpdate update, Actor actor, CancellationToken ct)
    {
        var x = update?.Changes ?? throw new ArgumentException("Company details are required.");
        var v = SettingsRules.NormalizeCompany(x.Name, x.Address, x.Contact, x.Email, x.Footer1, x.Footer2, x.Lnm, x.SendPaymentReceipt, x.AutoClear,
            x.EnableWhatsApp, x.MpesaApi, x.ServerUrl, x.UseWhatApi, x.WhatApiBaseUrl, x.NewWhatApiKey, x.InstanceName, x.SenderNo,
            x.CurrentMonthAsStartMonth, x.UseSmsGatewayApp);
        var logo = string.IsNullOrEmpty(x.LogoBase64) ? ((byte[] Bytes, string ContentType)?)null : SettingsRules.Logo(x.LogoBase64);

        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadCompany(c, tx, ct, locked: true);
        if (before is not null && update.Version != Version(before)) throw new ConcurrencyConflictException(StaleMessage);
        if (before is null && !string.IsNullOrEmpty(update.Version)) throw new ConcurrencyConflictException(StaleMessage);
        // dbo.company_details.image is NOT NULL and the desktop cannot load the form without a valid image.
        if (before is null && logo is null) throw new ArgumentException("Choose a logo to create the company details.");
        // Owner, 27 Dec 2026: an older browser copy without the field keeps the stored value. Either receipt switch needs the template.
        var manualReceipt = x.ManualMatchReceipt ?? before?.ManualMatchReceipt ?? false;
        if ((v.SendPaymentReceipt || manualReceipt) && !await ReceiptSql.HasReceiptTemplate(c, tx, ct))
            throw new ArgumentException(ReceiptSql.MissingTemplate);

        var args = new
        {
            id = before?.Id ?? 1, Name = Ansi(v.Name, 255), Address = Ansi(v.Address, 110), Contact = Ansi(v.Contact, 50), Email = Ansi(v.Email, 100),
            Footer1 = Ansi(v.Footer1, -1), Footer2 = Ansi(v.Footer2, -1), Lnm = Ansi(v.Lnm, 30), image = logo?.Bytes ?? before!.Image,
            v.SendPaymentReceipt, v.AutoClear, v.EnableWhatsApp, v.MpesaApi, ServerUrl = Ansi(v.ServerUrl, 150), v.UseWhatApi,
            WhatApiBaseUrl = Ansi(v.WhatApiBaseUrl, 150), WhatApiKey = Ansi(v.NewWhatApiKey ?? before?.WhatApiKey ?? "", 150),
            InstanceName = Ansi(v.InstanceName, 50), SenderNo = Ansi(v.SenderNo, 50), v.CurrentMonthAsStartMonth, v.UseSmsGatewayApp, manualReceipt
        };
        await c.ExecuteAsync(new CommandDefinition(before is not null ? """
            UPDATE dbo.company_details SET name=@Name,address=@Address,contact=@Contact,email=@Email,footer1=@Footer1,footer2=@Footer2,lnm=@Lnm,image=@image,
              SendPaymentReceipt=@SendPaymentReceipt,AutoClear=@AutoClear,EnableWhatsApp=@EnableWhatsApp,MpesaApi=@MpesaApi,ServerUrl=@ServerUrl,
              UseWhatApi=@UseWhatApi,WhatApibaseUrl=@WhatApiBaseUrl,WhatApiKey=@WhatApiKey,InstanceName=@InstanceName,SenderNo=@SenderNo,
              CurrentMonthAsStartMonth=@CurrentMonthAsStartMonth,UseSmsGatewayApp=@UseSmsGatewayApp,ManualMatchReceipt=@manualReceipt
            WHERE idcompany=@id
            """ : """
            INSERT dbo.company_details(idcompany,name,address,contact,email,footer1,footer2,lnm,image,SendPaymentReceipt,AutoClear,EnableWhatsApp,MpesaApi,
              ServerUrl,UseWhatApi,WhatApibaseUrl,WhatApiKey,InstanceName,SenderNo,CurrentMonthAsStartMonth,UseSmsGatewayApp,ManualMatchReceipt)
            VALUES(@id,@Name,@Address,@Contact,@Email,@Footer1,@Footer2,@Lnm,@image,@SendPaymentReceipt,@AutoClear,@EnableWhatsApp,@MpesaApi,
              @ServerUrl,@UseWhatApi,@WhatApiBaseUrl,@WhatApiKey,@InstanceName,@SenderNo,@CurrentMonthAsStartMonth,@UseSmsGatewayApp,@manualReceipt)
            """, args, tx, cancellationToken: ct));

        var after = (await LoadCompany(c, tx, ct))!;
        await Audit(c, tx, actor, before is null ? "CompanySettingsCreated" : "CompanySettingsUpdated", "CompanySettings", after.Id, new
        {
            before = before is null ? null : Safe(before), after = Safe(after),
            logoChanged = logo is not null, whatsAppKeyChanged = v.NewWhatApiKey is not null && v.NewWhatApiKey != before?.WhatApiKey
        }, ct);
        await tx.CommitAsync(ct);
        return View(after);
    }

    public async Task<SmsSettingsView?> Sms(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var row = await LoadSms(c, null, ct);
        return row is null ? null : View(row);
    }

    public async Task<SmsSettingsView> SaveSms(SmsSettingsUpdate update, Actor actor, CancellationToken ct)
    {
        var x = update?.Changes ?? throw new ArgumentException("SMS settings are required.");
        var v = SettingsRules.NormalizeSms(x.ComNo, x.Baud, x.GsmTimeOut, x.ApiAddress, x.NewApiKey, x.SenderId, x.PartnerId, x.Mode, x.Pin, x.WhatsApp);
        string? protectedKey = null;
        if (v.NewApiKey is not null)
        {
            if (!protector.Configured) throw new ArgumentException("The SMS API key cannot be replaced from the web until the server's desktop-compatible key cipher is configured.");
            protectedKey = protector.Protect(v.NewApiKey);
            if (protectedKey.Length > 100) throw new ArgumentException("SMS API key is too long.");
        }

        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadSms(c, tx, ct, locked: true);
        if (before is not null && update.Version != Version(before)) throw new ConcurrencyConflictException(StaleMessage);
        if (before is null && !string.IsNullOrEmpty(update.Version)) throw new ConcurrencyConflictException(StaleMessage);
        var args = new
        {
            id = before?.Id ?? 0, ComNo = Ansi(v.ComNo, 55), v.Baud, v.GsmTimeOut, ApiAddress = Ansi(v.ApiAddress, 100),
            ApiKey = Ansi(protectedKey ?? before?.ApiKey, 100), SenderId = Ansi(v.SenderId, 100), PartnerId = Ansi(v.PartnerId, 100), v.Mode, v.Pin,
            WhatsApp = Ansi(v.WhatsApp, 13)
        };
        int id;
        if (before is not null)
        {
            id = before.Id;
            await c.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.tblsmssettings SET comno=@ComNo,baud=@Baud,gsmtimeout=@GsmTimeOut,apiaddress=@ApiAddress,apikey=@ApiKey,senderid=@SenderId,
                  partnerid=@PartnerId,mode=@Mode,pin=@Pin,whatsapp=@WhatsApp WHERE id=@id
                """, args, tx, cancellationToken: ct));
        }
        else id = await c.QuerySingleAsync<int>(new CommandDefinition("""
                INSERT dbo.tblsmssettings(comno,baud,gsmtimeout,apiaddress,apikey,senderid,partnerid,mode,pin,whatsapp)
                VALUES(@ComNo,@Baud,@GsmTimeOut,@ApiAddress,@ApiKey,@SenderId,@PartnerId,@Mode,@Pin,@WhatsApp);
                SELECT CONVERT(int,SCOPE_IDENTITY());
                """, args, tx, cancellationToken: ct));
        var after = (await LoadSms(c, tx, ct))!;
        await Audit(c, tx, actor, before is null ? "SmsSettingsCreated" : "SmsSettingsUpdated", "SmsSettings", id, new
        {
            before = before is null ? null : Safe(before), after = Safe(after), apiKeyChanged = protectedKey is not null
        }, ct);
        await tx.CommitAsync(ct);
        return View(after);
    }

    public async Task<MpesaApiSettingsView?> MpesaApi(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var row = await LoadMpesaApi(c, null, ct);
        return row is null ? null : View(row);
    }

    /// <summary>
    /// Desktop Frm/Config/MpesaApiSettings save: one row; Uploaded = 0 on create and 1 on update, as the desktop sets it. The desktop's
    /// follow-up password push to the external portal is not ported (it builds its URL from the row object, so it never reached a valid
    /// address); no external call is made here.
    /// </summary>
    public async Task<MpesaApiSettingsView> SaveMpesaApi(MpesaApiSettingsUpdate update, Actor actor, CancellationToken ct)
    {
        var x = update?.Changes ?? throw new ArgumentException("M-Pesa API settings are required.");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadMpesaApi(c, tx, ct, locked: true);
        if (before is not null && update.Version != Version(before)) throw new ConcurrencyConflictException(StaleMessage);
        if (before is null && !string.IsNullOrEmpty(update.Version)) throw new ConcurrencyConflictException(StaleMessage);
        var v = SettingsRules.NormalizeMpesaApi(x.Shortcode, x.HoCode, x.Initiator, x.BaseUrl, x.NewKey, x.NewSecret, x.NewSecurity,
            !string.IsNullOrEmpty(before?.Key), !string.IsNullOrEmpty(before?.Secret), !string.IsNullOrEmpty(before?.Security));
        var args = new
        {
            id = before?.Id ?? 0, Key = Ansi(v.NewKey ?? before!.Key, 150), Secret = Ansi(v.NewSecret ?? before!.Secret, 150),
            Shortcode = Ansi(v.Shortcode, 50), HoCode = Ansi(v.HoCode, 50), Initiator = Ansi(v.Initiator, 50),
            Security = Ansi(v.NewSecurity ?? before!.Security, -1), BaseUrl = Ansi(v.BaseUrl.Length > 0 ? v.BaseUrl : before?.BaseUrl ?? "", 100)
        };
        int id;
        if (before is not null)
        {
            id = before.Id;
            await c.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.tblMpesaApiAuth SET [Key]=@Key,Secret=@Secret,Shortcode=@Shortcode,HoCode=@HoCode,Initiator=@Initiator,[Security]=@Security,
                  BaseUrl=@BaseUrl,Uploaded=1 WHERE Id=@id
                """, args, tx, cancellationToken: ct));
        }
        // An empty base URL on create leaves the column to its database default, as an unset desktop install would have it.
        else id = await c.QuerySingleAsync<int>(new CommandDefinition(v.BaseUrl.Length > 0 ? """
                INSERT dbo.tblMpesaApiAuth([Key],Secret,Shortcode,HoCode,Initiator,[Security],Uploaded,BaseUrl)
                VALUES(@Key,@Secret,@Shortcode,@HoCode,@Initiator,@Security,0,@BaseUrl);
                SELECT CONVERT(int,SCOPE_IDENTITY());
                """ : """
                INSERT dbo.tblMpesaApiAuth([Key],Secret,Shortcode,HoCode,Initiator,[Security],Uploaded)
                VALUES(@Key,@Secret,@Shortcode,@HoCode,@Initiator,@Security,0);
                SELECT CONVERT(int,SCOPE_IDENTITY());
                """, args, tx, cancellationToken: ct));
        var after = (await LoadMpesaApi(c, tx, ct))!;
        await Audit(c, tx, actor, before is null ? "MpesaApiSettingsCreated" : "MpesaApiSettingsUpdated", "MpesaApiSettings", id, new
        {
            before = before is null ? null : Safe(before), after = Safe(after),
            keyChanged = v.NewKey is not null && v.NewKey != before?.Key, secretChanged = v.NewSecret is not null && v.NewSecret != before?.Secret,
            securityChanged = v.NewSecurity is not null && v.NewSecurity != before?.Security
        }, ct);
        await tx.CommitAsync(ct);
        return View(after);
    }

    private static Task<MpesaApiRow?> LoadMpesaApi(SqlConnection c, DbTransaction? tx, CancellationToken ct, bool locked = false) =>
        c.QuerySingleOrDefaultAsync<MpesaApiRow>(new CommandDefinition(
            $"SELECT TOP (1) Id,[Key],Secret,Shortcode,HoCode,Initiator,[Security],Uploaded,BaseUrl FROM dbo.tblMpesaApiAuth {(locked ? "WITH (UPDLOCK, HOLDLOCK)" : "")} ORDER BY Id",
            transaction: tx, cancellationToken: ct));

    private static MpesaApiSettingsView View(MpesaApiRow r) => new(r.Id, r.Shortcode ?? "", r.HoCode ?? "", r.Initiator ?? "", r.BaseUrl ?? "",
        !string.IsNullOrEmpty(r.Key), !string.IsNullOrEmpty(r.Secret), !string.IsNullOrEmpty(r.Security), Version(r));

    private static Task<CompanyRow?> LoadCompany(SqlConnection c, DbTransaction? tx, CancellationToken ct, bool locked = false) =>
        c.QuerySingleOrDefaultAsync<CompanyRow>(new CommandDefinition(
            $"SELECT TOP (1) {CompanyColumns} FROM dbo.company_details {(locked ? "WITH (UPDLOCK, HOLDLOCK)" : "")} ORDER BY idcompany", transaction: tx, cancellationToken: ct));

    private static Task<SmsRow?> LoadSms(SqlConnection c, DbTransaction? tx, CancellationToken ct, bool locked = false) =>
        c.QuerySingleOrDefaultAsync<SmsRow>(new CommandDefinition(
            $"SELECT TOP (1) {SmsColumns} FROM dbo.tblsmssettings {(locked ? "WITH (UPDLOCK, HOLDLOCK)" : "")} ORDER BY id", transaction: tx, cancellationToken: ct));

    private CompanySettingsView View(CompanyRow r) => new(r.Id, r.Name ?? "", r.Address ?? "", r.Contact ?? "", r.Email ?? "", r.Footer1 ?? "", r.Footer2 ?? "",
        r.Lnm ?? "", r.SendPaymentReceipt, r.AutoClear, r.EnableWhatsApp, r.MpesaApi, r.ServerUrl ?? "", r.UseWhatApi ?? false, r.WhatApiBaseUrl ?? "",
        !string.IsNullOrEmpty(r.WhatApiKey), r.InstanceName ?? "", r.SenderNo ?? "", r.CurrentMonthAsStartMonth, r.UseSmsGatewayApp,
        r.Image is { Length: > 0 }, Version(r), r.ManualMatchReceipt);

    private SmsSettingsView View(SmsRow r) => new(r.Id, r.ComNo ?? "", r.Baud, r.GsmTimeOut, r.ApiAddress ?? "", !string.IsNullOrEmpty(r.ApiKey),
        protector.Configured, r.SenderId ?? "", r.PartnerId ?? "", r.Mode, r.Pin, r.WhatsApp ?? "", Version(r));

    /// <summary>Opaque stale-check token over every stored value (including secrets and the logo); reveals nothing about them.</summary>
    private static string Version(object row)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(row);
        return Convert.ToBase64String(SHA256.HashData(json))[..22];
    }

    // Audit copies without secrets or image bytes.
    private static object Safe(CompanyRow r) => r with { WhatApiKey = null, Image = null };
    private static object Safe(SmsRow r) => r with { ApiKey = null };
    private static object Safe(MpesaApiRow r) => r with { Key = null, Secret = null, Security = null };

    private async Task Audit(SqlConnection c, DbTransaction tx, Actor actor, string action, string entity, int id, object details, CancellationToken ct) =>
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,@action,@entity,@entityId,@details,@now,@CorrelationId)",
            new { actor.Id, action, entity, entityId = id, details = JsonSerializer.Serialize(details), now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId }, tx, cancellationToken: ct));

    private sealed record CompanyRow(int Id, string? Name, string? Address, string? Contact, string? Email, string? Footer1, string? Footer2, string? Lnm,
        byte[]? Image, bool SendPaymentReceipt, bool AutoClear, bool EnableWhatsApp, bool MpesaApi, string? ServerUrl, bool? UseWhatApi,
        string? WhatApiBaseUrl, string? WhatApiKey, string? InstanceName, string? SenderNo, bool CurrentMonthAsStartMonth, bool UseSmsGatewayApp,
        bool ManualMatchReceipt);

    private sealed record SmsRow(int Id, string? ComNo, int? Baud, int? GsmTimeOut, string? ApiAddress, string? ApiKey, string? SenderId,
        string? PartnerId, int? Mode, int? Pin, string? WhatsApp);

    private sealed record MpesaApiRow(int Id, string? Key, string? Secret, string? Shortcode, string? HoCode, string? Initiator, string? Security,
        int Uploaded, string? BaseUrl);
}
