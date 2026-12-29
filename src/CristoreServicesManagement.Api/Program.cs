using Microsoft.AspNetCore.DataProtection;
using CristoreServicesManagement.Domain;
using System.Security.Claims;
using System.Threading.RateLimiting;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Api.Messaging;
using CristoreServicesManagement.Api.Payments;
using CristoreServicesManagement.Api.Platform;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Infrastructure.SqlServer;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;
using CristoreServicesManagement.Api.Documentation;
using CristoreServicesManagement.Api.Monitoring;
using CristoreServicesManagement.Api.Tenancy;
using CristoreServicesManagement.Infrastructure.SqlServer.Migrations;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddApiDocumentation();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddTenantRouting(builder.Configuration);
builder.Services.AddSingleton<SqlDatabaseMigrator>();
// Platform › Companies: creates company databases with the server's Provisioning identity (off when it is not configured).
builder.Services.AddScoped<CristoreServicesManagement.Application.Platform.ITenantProvisioner, CristoreServicesManagement.Infrastructure.SqlServer.Platform.SqlTenantProvisioner>();
builder.Services.AddScoped<CristoreServicesManagement.Application.Platform.ILicenceStore, CristoreServicesManagement.Infrastructure.SqlServer.Platform.SqlLicenceStore>();
builder.Services.AddScoped<IApplicationStore>(sp => new SqlApplicationStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<ICustomerStore>(sp => new SqlCustomerStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
// M34: Excel import (new-company onboarding).
builder.Services.AddScoped<IImportStore>(sp => new SqlImportStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IOpeningBalanceStore>(sp => new SqlOpeningBalanceStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IMoneyStore>(sp => new SqlMoneyStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IInvoiceStore>(sp => new SqlInvoiceStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IBillingStore>(sp => new SqlBillingStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IAutoMatchStore>(sp => new SqlBillingStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IDashboardStore>(sp => new SqlBillingStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IExpenseStore>(sp => new SqlExpenseStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IMessageTemplateStore>(sp => new SqlMessageTemplateStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IMpesaStore>(sp => new SqlMpesaStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IAccessStore>(sp => new SqlAccessStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<IDesktopSecretProtector>(new DesktopSecretProtector(
    builder.Configuration["DesktopCompatibility:SmsCipherKey"], builder.Configuration["DesktopCompatibility:SmsCipherIv"]));
// Desktop SmsSettings test send: a live call to the tenant's SMS API.
builder.Services.AddHttpClient<ISmsApiSender, SmsApiSender>(client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<ISmsTestSender, SmsTestSender>();
builder.Services.AddScoped<ISmsReminderStore, SqlSmsReminderStore>();
builder.Services.AddScoped<IMonthlyReminderStore, SqlSmsReminderStore>();
// M21 automation: settings, system account numbers and the automation log (one store serves all three).
builder.Services.AddScoped<SqlAutomationStore>();
builder.Services.AddScoped<IAutomationStore>(sp => sp.GetRequiredService<SqlAutomationStore>());
builder.Services.AddScoped<IAutomationLog>(sp => sp.GetRequiredService<SqlAutomationStore>());
// M22 payment intake: public per-company links store payments in the inbox; a background service processes them.
builder.Services.AddScoped<SqlPaymentIntakeStore>();
builder.Services.AddScoped<IPaymentIntakeStore>(sp => sp.GetRequiredService<SqlPaymentIntakeStore>());
builder.Services.AddScoped<IPaymentLinkSettingsStore>(sp => sp.GetRequiredService<SqlPaymentIntakeStore>());
// M26 automation simulator (Admin only): rehearses the real intake and matching code and rolls back.
builder.Services.AddScoped<SqlBillingStore>(sp => new SqlBillingStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IAutomationSimulator, SqlAutomationSimulator>();
// Owner, 26 December 2026: the simulator exists only in Development (Simulator:Enabled can switch it on elsewhere for tests, never in Production).
var simulatorOptions = new SimulatorOptions(
    !builder.Environment.IsProduction() && builder.Configuration.GetValue("Simulator:Enabled", builder.Environment.IsDevelopment()),
    builder.Configuration.GetSection("Simulator:RealRunDatabases").Get<string[]>() ?? []);
builder.Services.AddSingleton(simulatorOptions);
builder.Services.AddSingleton<IPasswordHasher<EquityCredential>, PasswordHasher<EquityCredential>>();
builder.Services.AddSingleton<PaymentInboxQueue>();
builder.Services.AddSingleton<IPaymentInboxSignal>(sp => sp.GetRequiredService<PaymentInboxQueue>());
// Tests drain the inbox explicitly instead of racing a background loop.
if (builder.Configuration.GetValue("PaymentIntake:BackgroundProcessing", !builder.Environment.IsEnvironment("Testing")))
    builder.Services.AddHostedService<PaymentInboxDispatcher>();
// M22 pull: every 5 minutes for companies with pull switched on.
builder.Services.AddHttpClient<ISafaricomPullClient, SafaricomPullClient>(client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<PaymentPullRunner>();
builder.Services.AddSingleton<PaymentPull>();
if (builder.Configuration.GetValue("PaymentIntake:BackgroundPull", !builder.Environment.IsEnvironment("Testing")))
    builder.Services.AddHostedService<PaymentPullDispatcher>();
// Confirmed reminder lists send on the server. Tests drain the queue explicitly instead of racing a background loop.
builder.Services.AddSingleton<SmsReminderQueue>();
if (builder.Configuration.GetValue("SmsReminders:BackgroundSending", !builder.Environment.IsEnvironment("Testing")))
    builder.Services.AddHostedService<SmsReminderDispatcher>();
// M25: the monthly balance reminder scheduler (every 5 minutes; acts only for tenants that switched it on).
builder.Services.AddSingleton<MonthlyReminderScheduler>();
if (builder.Configuration.GetValue("MonthlyReminders:BackgroundScheduling", !builder.Environment.IsEnvironment("Testing")))
    builder.Services.AddHostedService<MonthlyReminderDispatcher>();
// M24 payment receipts: queued with each M-Pesa match, sent in the background. Tests drain the queue explicitly.
builder.Services.AddScoped<IReceiptStore>(sp => new SqlReceiptStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ISmsApiSender>()));
builder.Services.AddSingleton<ReceiptQueue>();
if (builder.Configuration.GetValue("Receipts:BackgroundSending", !builder.Environment.IsEnvironment("Testing")))
    builder.Services.AddHostedService<ReceiptDispatcher>();
builder.Services.AddScoped<ISettingsStore>(sp => new SqlSettingsStore(
    sp.GetRequiredService<ITenantConnectionFactory>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IDesktopSecretProtector>()));
builder.Services.AddSingleton<IPasswordHasher<UserRecord>, PasswordHasher<UserRecord>>();
builder.Services.AddSingleton<IAntiforgeryAdditionalDataProvider, TenantAntiforgeryData>();
// IIS hosting (as the salon): when the browser app is served from another host, list it in Cors:AllowedOrigins. None listed = same-site only.
// Credentials are allowed for the listed origins because sign-in uses the session cookie (salon uses tokens and does not need this).
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddPolicy("BrowserApp", p =>
{
    if (corsOrigins.Length > 0) p.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));
// IIS: keep the cookie/CSRF encryption keys in a folder (relative paths are under the site), so a recycle does not sign everyone out.
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
    builder.Services.AddDataProtection().SetApplicationName("CristoreServicesManagement")
        .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, keysPath)));
builder.Services.AddAntiforgery(o => { o.HeaderName = "X-CSRF-TOKEN"; o.Cookie.SecurePolicy = CookieSecurePolicy.Always; o.Cookie.SameSite = SameSiteMode.Strict; });
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "__Host-cristore"; o.Cookie.HttpOnly = true; o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Strict; o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false;
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
    o.Events.OnValidatePrincipal = TenantSession.Validate;
});
builder.Services.AddAuthorization(o => { foreach (var p in Permissions.All) o.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireAssertion(context => TenantSession.HasPermission(context.User, p))); 
    // M07: roles and their default permissions are changed by Admin only (users.manage alone could escalate itself).
    o.AddPolicy("roles.write", policy => policy.RequireAuthenticatedUser().RequireRole("admin"));
    o.AddPolicy("admin", policy => policy.RequireAuthenticatedUser().RequireRole("admin"));
    // M27: the company header is printed on billing reports and on the Profit & Loss (accounts.read + expenses.read).
    o.AddPolicy("print-header", policy => policy.RequireAuthenticatedUser().RequireAssertion(context => TenantSession.HasPermission(context.User, "billing.read")
        || (TenantSession.HasPermission(context.User, "accounts.read") && TenantSession.HasPermission(context.User, "expenses.read"))));
    // M12: the account list (names and balances) is needed by anyone who moves money, not only by money-account readers.
    o.AddPolicy("money-accounts.list", policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
        new[] { "accounts.read", "expenses.write", "expenses.pay", "payments.receive", "billing.payments", "billing.edit" }.Any(p => TenantSession.HasPermission(context.User, p)))); });
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("sms-reminders", ctx => RateLimitPartition.GetFixedWindowLimiter($"{ctx.User.FindFirstValue(TenantSession.TenantCodeClaim)}:{ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)}", _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("sms-test", ctx => RateLimitPartition.GetFixedWindowLimiter($"{ctx.User.FindFirstValue(TenantSession.TenantCodeClaim)}:{ctx.User.Identity?.Name ?? ctx.Connection.RemoteIpAddress?.ToString()}", _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // M22: per company code and caller, so junk posts to one company's links cannot block another company's callbacks.
    o.AddPolicy("payment-intake", ctx => RateLimitPartition.GetFixedWindowLimiter($"{ctx.GetRouteValue("code")}|{ctx.Connection.RemoteIpAddress?.ToString() ?? "local"}",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue("PaymentIntake:RatePerMinute", 600), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
await app.ApplyDevelopmentMigrationsAsync();
app.UseExceptionHandler();
app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (TenantRoutingException ex)
    {
        var status = ex.Failure switch
        {
            TenantRoutingFailure.MissingTenant or TenantRoutingFailure.InvalidTenant => 400,
            TenantRoutingFailure.TenantUnavailable => 401,
            TenantRoutingFailure.ContextAlreadyBound => 409,
            _ => 503
        };
        await Results.Problem(statusCode: status, title: ex.Message).ExecuteAsync(ctx);
    }
    catch (ArgumentException ex) { await Results.Problem(statusCode: 400, title: "Validation failed", detail: ex.Message).ExecuteAsync(ctx); }
    catch (ConcurrencyConflictException ex) { await Results.Problem(statusCode: 409, title: ex.Message).ExecuteAsync(ctx); }
    catch (ForbiddenOperationException ex) { await Results.Problem(statusCode: 403, title: ex.Message).ExecuteAsync(ctx); }
    catch (SqlException ex) when (ex.Number is 2601 or 2627 or 547)
    { await Results.Problem(statusCode: 409, title: "The code already exists or a referenced record is unavailable.").ExecuteAsync(ctx); }
});
app.UseHttpsRedirection();
app.UseCors("BrowserApp");
app.UseApiDocumentation();
app.UseAuthentication();
app.Use(async (ctx, next) =>
{
    if (ctx.User.Identity?.IsAuthenticated == true && ctx.Request.Headers.TryGetValue("X-Tenant-Code", out var candidate) &&
        (candidate.Count != 1 || !string.Equals(candidate[0]?.Trim(), ctx.User.FindFirstValue(TenantSession.TenantCodeClaim), StringComparison.OrdinalIgnoreCase)))
    { await Results.Problem(statusCode: 403, title: "The requested tenant conflicts with the authenticated session.").ExecuteAsync(ctx); return; }
    await next();
});
app.Use(async (ctx, next) =>
{
    if (ctx.User.Identity?.IsAuthenticated == true && ctx.User.HasClaim("must_change_password", "true") &&
        ctx.Request.Path.StartsWithSegments("/api") &&
        ctx.Request.Path != "/api/auth/me" && ctx.Request.Path != "/api/auth/csrf" &&
        ctx.Request.Path != "/api/auth/change-password" && ctx.Request.Path != "/api/auth/logout" && ctx.Request.Path != "/api/version")
    { await Results.Problem(statusCode: 403, title: "Change your password before continuing.").ExecuteAsync(ctx); return; }
    await next();
});
app.UseRateLimiter();
app.UseAuthorization();
app.Use(async (ctx, next) =>
{
    // Payment links are called by Safaricom/banks without a session or cookie; the link secret is their check (M22).
    if (ctx.Request.Method is not ("GET" or "HEAD" or "OPTIONS") && !ctx.Request.Path.StartsWithSegments(PaymentEndpoints.Prefix))
    {
        try { await ctx.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(ctx); }
        catch (AntiforgeryValidationException) { await Results.Problem(statusCode: 400, title: "Invalid CSRF token. Refresh and try again.").ExecuteAsync(ctx); return; }
    }
    ctx.Response.Headers["Cache-Control"] = "no-store";
    await next();
});
// Owner 29 Dec 2026: an expired company is view only (changes refused; peter's platform area stays open).
app.UseLicenceGate();
app.MapApplicationHealth();
app.MapPaymentEndpoints();
app.MapLicence(app.MapPlatform());
// v3 version (version.json via Directory.Build.props), so the browser can tell when a newer build is deployed.
app.MapGet("/api/version", () => Results.Ok(new { version = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Program).Assembly)?.InformationalVersion ?? "" })).AllowAnonymous();
app.MapGet("/api/auth/csrf", (HttpContext ctx, IAntiforgery antiforgery) => Results.Ok(new { token = antiforgery.GetAndStoreTokens(ctx).RequestToken })).AllowAnonymous();
app.MapPost("/api/auth/login", async (LoginRequest request, HttpContext ctx, IApplicationStore store, IPasswordHasher<UserRecord> hasher, ITenantContextResolver resolver, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Length > 100 || string.IsNullOrEmpty(request.Password) || request.Password.Length > 1024) return Results.Unauthorized();
    var tenant = await resolver.ResolveByCodeAsync(request.TenantCode ?? "", ct);
    if (ctx.Request.Headers.TryGetValue("X-Tenant-Code", out var header) &&
        (header.Count != 1 || !string.Equals(header[0]?.Trim(), tenant.Code, StringComparison.OrdinalIgnoreCase)))
        return Results.Problem(statusCode: 400, title: "Conflicting tenant identifiers.");
    var user = await store.FindUser(request.Username.Trim(), ct);
    var candidate = user ?? DummyIdentity.User;
    var valid = hasher.VerifyHashedPassword(candidate, candidate.PasswordHash, request.Password) != PasswordVerificationResult.Failed;
    if (user is null || !await store.RecordLogin(user, valid, ctx.TraceIdentifier, ct)) return Results.Unauthorized();
    var session = await store.GetSession(user.Id, user.SecurityStamp, ct);
    if (session is null) return Results.Unauthorized();
    session = TenantSession.Bind(session, tenant);
    await ctx.SignInAsync(TenantSession.Principal(session, user.SecurityStamp, tenant));
    return Results.Ok(session);
}).AllowAnonymous().RequireRateLimiting("login");
app.MapGet("/api/auth/me", (HttpContext ctx) => Results.Ok(new SessionView(long.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!), ctx.User.Identity!.Name!, ctx.User.FindAll("permission").Select(c => c.Value).ToArray(), ctx.User.FindFirstValue(ClaimTypes.Role)!, new TenantSessionView(Guid.Parse(ctx.User.FindFirstValue(TenantSession.TenantIdClaim)!), ctx.User.FindFirstValue(TenantSession.TenantCodeClaim)!, ctx.User.FindFirstValue("tenant_name")!), ctx.User.HasClaim("must_change_password", "true"), TenantSession.IsSuperadmin(ctx.User)))).RequireAuthorization();
app.MapPost("/api/auth/logout", async (HttpContext ctx, IApplicationStore store, CancellationToken ct) => { await store.AuditLogout(GetActor(ctx), ct); await ctx.SignOutAsync(); return Results.NoContent(); }).RequireAuthorization();
app.MapPost("/api/auth/change-password", async (ChangePasswordRequest request, HttpContext ctx, IApplicationStore store, IPasswordHasher<UserRecord> hasher, CancellationToken ct) =>
{
    if (string.IsNullOrEmpty(request.CurrentPassword) || request.CurrentPassword.Length > 1024 ||
        string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < AccessRules.PasswordMin || request.NewPassword.Length > AccessRules.PasswordMax)
        return Results.Problem(statusCode: 400, title: "Use a new password of at least 4 characters.");
    var user = await store.FindUser(ctx.User.Identity!.Name!, ct);
    if (user is null || user.Id != GetActor(ctx).Id) return Results.Unauthorized();
    var valid = hasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword) != PasswordVerificationResult.Failed;
    if (!await store.RecordLogin(user, valid, ctx.TraceIdentifier, ct)) return Results.Problem(statusCode: 400, title: "Current password could not be verified.");
    if (hasher.VerifyHashedPassword(user, user.PasswordHash, request.NewPassword) != PasswordVerificationResult.Failed)
        return Results.Problem(statusCode: 400, title: "Choose a different password.");
    if (!await store.ChangeOwnPassword(user, hasher.HashPassword(user, request.NewPassword), Guid.NewGuid().ToString(), GetActor(ctx), ct))
        return Results.Conflict();
    await ctx.SignOutAsync();
    return Results.NoContent();
}).RequireAuthorization().RequireRateLimiting("login");
// M07 roles (default permissions; Admin-only changes) and users (users.manage, within the manager's own permissions).
app.MapGet("/api/roles", async (IAccessStore store, CancellationToken ct) => Results.Ok(await store.Roles(ct))).RequireAuthorization("users.manage");
app.MapGet("/api/roles/{id:int}", async (int id, IAccessStore store, CancellationToken ct) => await store.Role(id, ct) is { } r ? Results.Ok(r) : Results.NotFound()).RequireAuthorization("users.manage");
app.MapPost("/api/roles", async (RoleInput input, IAccessStore store, HttpContext ctx, CancellationToken ct) => { var r = await store.CreateRole(input, GetActor(ctx), ct); return Results.Created($"/api/roles/{r.Id}", r); }).RequireAuthorization("roles.write");
app.MapPut("/api/roles/{id:int}", async (int id, RoleUpdate update, IAccessStore store, HttpContext ctx, CancellationToken ct) => await store.UpdateRole(id, update, GetActor(ctx), ct) is { } r ? Results.Ok(r) : Results.NotFound()).RequireAuthorization("roles.write");
app.MapPost("/api/roles/{id:int}/delete", async (int id, RoleDelete request, IAccessStore store, HttpContext ctx, CancellationToken ct) => await store.DeleteRole(id, request, GetActor(ctx), ct) ? Results.NoContent() : Results.NotFound()).RequireAuthorization("roles.write");
app.MapGet("/api/users", async (IAccessStore store, HttpContext ctx, CancellationToken ct) => Results.Ok(await store.Users(GetManager(ctx), ct))).RequireAuthorization("users.manage");
app.MapGet("/api/users/{id:long}", async (long id, IAccessStore store, HttpContext ctx, CancellationToken ct) => await store.User(id, GetManager(ctx), ct) is { } u ? Results.Ok(u) : Results.NotFound()).RequireAuthorization("users.manage");
app.MapPost("/api/users", async (UserCreate input, IAccessStore store, IPasswordHasher<UserRecord> hasher, HttpContext ctx, CancellationToken ct) =>
{
    var password = CristoreServicesManagement.Domain.AccessRules.Password(input?.Password);
    var u = await store.CreateUser(input!, hasher.HashPassword(DummyIdentity.User, password), GetManager(ctx), ct);
    return Results.Created($"/api/users/{u.Id}", u);
}).RequireAuthorization("users.manage");
app.MapPut("/api/users/{id:long}", async (long id, UserUpdate update, IAccessStore store, HttpContext ctx, CancellationToken ct) => await store.UpdateUser(id, update, GetManager(ctx), ct) is { } u ? Results.Ok(u) : Results.NotFound()).RequireAuthorization("users.manage");
app.MapPost("/api/users/{id:long}/reset-password", async (long id, UserPasswordReset request, IAccessStore store, IPasswordHasher<UserRecord> hasher, HttpContext ctx, CancellationToken ct) =>
{
    var password = CristoreServicesManagement.Domain.AccessRules.Password(request?.Password);
    return await store.ResetPassword(id, request?.Version, hasher.HashPassword(DummyIdentity.User, password), GetManager(ctx), ct) is { } u ? Results.Ok(u) : Results.NotFound();
}).RequireAuthorization("users.manage");
app.MapGet("/api/estates", async (IApplicationStore store, CancellationToken ct) => Results.Ok(await store.Estates(ct))).RequireAuthorization("estates.read");
app.MapGet("/api/estates/{id:int}", async (int id, IApplicationStore store, CancellationToken ct) => await store.Estate(id, ct) is { } estate ? Results.Ok(estate) : Results.NotFound()).RequireAuthorization("estates.read");
app.MapPost("/api/estates", async (EstateInput input, IApplicationStore store, HttpContext ctx, CancellationToken ct) => { var estate = await store.CreateEstate(input, GetActor(ctx), ct); return Results.Created($"/api/estates/{estate.Id}", estate); }).RequireAuthorization("estates.write");
// M34: Excel import. Check never writes; save writes the whole file only when no row has an error.
app.MapGet("/api/imports/estates/template", async (IImportStore store, CancellationToken ct) => Results.File(await store.EstatesTemplate(ct), XlsxWriter.ContentType, "estates-template.xlsx")).RequireAuthorization("estates.write");
app.MapPost("/api/imports/estates/check", async (ImportFile file, IImportStore store, HttpContext ctx, CancellationToken ct) => Results.Ok(await store.Estates(file, false, GetActor(ctx), ct))).RequireAuthorization("estates.write");
app.MapPost("/api/imports/estates/save", async (ImportFile file, IImportStore store, HttpContext ctx, CancellationToken ct) => Results.Ok(await store.Estates(file, true, GetActor(ctx), ct))).RequireAuthorization("estates.write");
app.MapGet("/api/imports/customers/template", async (IImportStore store, CancellationToken ct) => Results.File(await store.CustomersTemplate(ct), XlsxWriter.ContentType, "customers-template.xlsx")).RequireAuthorization("customers.write");
app.MapPost("/api/imports/customers/check", async (ImportFile file, IImportStore store, HttpContext ctx, CancellationToken ct) => Results.Ok(await store.Customers(file, false, GetActor(ctx), ct))).RequireAuthorization("customers.write");
app.MapPost("/api/imports/customers/save", async (ImportFile file, IImportStore store, HttpContext ctx, CancellationToken ct) => Results.Ok(await store.Customers(file, true, GetActor(ctx), ct))).RequireAuthorization("customers.write");
app.MapPut("/api/estates/{id:int}", async (int id, EstateUpdate update, IApplicationStore store, HttpContext ctx, CancellationToken ct) => await store.UpdateEstate(id, update, GetActor(ctx), ct) is { } estate ? Results.Ok(estate) : Results.NotFound()).RequireAuthorization("estates.write");
app.MapGet("/api/customers", async (string? search, string? status, int? estateId, string? houseNo, int? skip, int? take, string? sort, bool? descending, bool? groupByEstate, string? pickupDay, ICustomerStore store, CancellationToken ct) => Results.Ok(await store.Customers(search, status, estateId, houseNo, skip ?? 0, take ?? 15, ct, sort, descending ?? false, groupByEstate ?? false, pickupDay))).RequireAuthorization("customers.read");
app.MapGet("/api/customers/defaults", async (ICustomerStore store, CancellationToken ct) => Results.Ok(await store.Defaults(ct))).RequireAuthorization("customers.write");
// Estate choices for the customer form, so customer editors need no separate estates.read grant (estate list is non-sensitive reference data).
// Read access too: the list filters by estate.
app.MapGet("/api/customers/estate-options", async (IApplicationStore store, CancellationToken ct) => Results.Ok(await store.Estates(ct))).RequireAuthorization("customers.read");
app.MapGet("/api/customers/phone-check", async (string? number, int? exceptId, ICustomerStore store, CancellationToken ct) => Results.Ok(await store.PhoneInUse(number, exceptId, ct))).RequireAuthorization("customers.write");
// M28 phone numbers to fix (list: customer editors; convert to 07 form: admin).
app.MapGet("/api/customers/phone-issues", async (ICustomerStore store, CancellationToken ct) => Results.Ok(await store.PhoneIssues(ct))).RequireAuthorization("customers.write");
app.MapPost("/api/customers/phone-issues/convert", async (ICustomerStore store, HttpContext ctx, CancellationToken ct) => Results.Ok(await store.ConvertPhones(GetActor(ctx), ct))).RequireAuthorization("admin");
app.MapGet("/api/customers/{id:int}", async (int id, ICustomerStore store, CancellationToken ct) => await store.Customer(id, ct) is { } customer ? Results.Ok(customer) : Results.NotFound()).RequireAuthorization("customers.read");
app.MapPost("/api/customers", async (CustomerInput input, ICustomerStore store, HttpContext ctx, CancellationToken ct) => { var customer = await store.Create(input, GetActor(ctx), ct); return Results.Created($"/api/customers/{customer.Id}", customer); }).RequireAuthorization("customers.write");
app.MapPut("/api/customers/{id:int}", async (int id, CustomerUpdate update, ICustomerStore store, HttpContext ctx, CancellationToken ct) => await store.Update(id, update, GetActor(ctx), ct) is { } customer ? Results.Ok(customer) : Results.NotFound()).RequireAuthorization("customers.write");
app.MapPost("/api/customers/{id:int}/reactivate", async (int id, IBillingStore store, HttpContext ctx, CancellationToken ct) => await store.Reactivate(id, GetActor(ctx), ct) is { } r ? Results.Ok(r) : Results.NotFound()).RequireAuthorization("customers.write");
// Owner 29 Dec 2026: admins delete a customer added by mistake, only with no payment history at all.
app.MapPost("/api/customers/{id:int}/delete", async (int id, CustomerDeleteInput input, ICustomerStore store, HttpContext ctx, CancellationToken ct) =>
    await store.Delete(id, input, GetActor(ctx), ct) ? Results.NoContent() : Results.NotFound()).RequireAuthorization("admin");
app.MapPut("/api/customers/{id:int}/contact", async (int id, CustomerContactUpdate update, ICustomerStore store, HttpContext ctx, CancellationToken ct) => await store.UpdateContact(id, update, GetActor(ctx), ct) is { } customer ? Results.Ok(customer) : Results.NotFound()).RequireAuthorization("customers.write");
app.MapGet("/api/opening-balances/years", async (IOpeningBalanceStore store, CancellationToken ct) => Results.Ok(await store.Years(ct))).RequireAuthorization("opening-balances.read");
// Estate filter choices, so opening-balance readers need no separate estates.read grant.
app.MapGet("/api/opening-balances/estate-options", async (IApplicationStore store, CancellationToken ct) => Results.Ok(await store.Estates(ct))).RequireAuthorization("opening-balances.read");
app.MapGet("/api/opening-balances", async (int year, string? search, int? estateId, int? skip, int? take, IOpeningBalanceStore store, CancellationToken ct) => Results.Ok(await store.Rows(year, search, estateId, skip ?? 0, take ?? 15, ct))).RequireAuthorization("opening-balances.read");
app.MapGet("/api/opening-balances/{id:int}", async (int id, IOpeningBalanceStore store, CancellationToken ct) => await store.Row(id, ct) is { } row ? Results.Ok(row) : Results.NotFound()).RequireAuthorization("opening-balances.read");
app.MapPut("/api/opening-balances/{id:int}/opening", async (int id, OpeningBalanceChange change, IOpeningBalanceStore store, HttpContext ctx, CancellationToken ct) => await store.ChangeOpening(id, change, GetActor(ctx), ct) is { } row ? Results.Ok(row) : Results.NotFound()).RequireAuthorization("opening-balances.write");
app.MapPut("/api/opening-balances/{id:int}/charges", async (int id, BalanceChargesChange change, IOpeningBalanceStore store, HttpContext ctx, CancellationToken ct) => await store.ChangeCharges(id, change, GetActor(ctx), ct) is { } row ? Results.Ok(row) : Results.NotFound()).RequireAuthorization("opening-balances.write");
// M06 tenant settings. A missing settings row returns 204 (the form then creates it).
app.MapGet("/api/settings/company", async (ISettingsStore store, CancellationToken ct) => await store.Company(ct) is { } s ? Results.Ok(s) : Results.NoContent()).RequireAuthorization("settings.read");
// The company logo is the tenant header image: any signed-in user of the tenant may see it.
app.MapGet("/api/settings/company/logo", async (ISettingsStore store, CancellationToken ct) => await store.Logo(ct) is { } logo ? Results.File(logo, CristoreServicesManagement.Domain.SettingsRules.ImageType(logo) ?? "application/octet-stream") : Results.NotFound()).RequireAuthorization();
app.MapPut("/api/settings/company", async (CompanySettingsUpdate update, ISettingsStore store, HttpContext ctx, CancellationToken ct) => Results.Ok(await store.SaveCompany(update, GetActor(ctx), ct))).RequireAuthorization("settings.write");
app.MapGet("/api/settings/sms", async (ISettingsStore store, CancellationToken ct) => await store.Sms(ct) is { } s ? Results.Ok(s) : Results.NoContent()).RequireAuthorization("settings.read");
app.MapPut("/api/settings/sms", async (SmsSettingsUpdate update, ISettingsStore store, HttpContext ctx, CancellationToken ct) => Results.Ok(await store.SaveSms(update, GetActor(ctx), ct))).RequireAuthorization("settings.write");
// M19 current-year reminders: every operation reads billing and saved message templates.
var reminders = app.MapGroup("/api/sms-reminders").RequireAuthorization("billing.read", "messages.read");
reminders.MapGet("/customers", async (int? estateId, string? road, string? search, int? period, string? status, ISmsReminderStore store, CancellationToken ct) => Results.Ok(await store.Customers(estateId, road, search, period, status, ct)));
reminders.MapPost("/preview", async (SmsReminderInput input, ISmsReminderStore store, CancellationToken ct) => Results.Ok(await store.Preview(input, ct)));
reminders.MapPost("/batches", async (SmsReminderCreate input, ISmsReminderStore store, SmsReminderQueue queue, HttpContext ctx, CancellationToken ct) =>
{
    var batch = await store.Create(input, GetActor(ctx), ct);
    queue.Wake();
    return Results.Ok(batch);
}).RequireAuthorization("messages.send");
reminders.MapGet("/batches/latest", async (ISmsReminderStore store, HttpContext ctx, CancellationToken ct) =>
    await store.Latest(GetActor(ctx), ct) is { } batch ? Results.Ok(batch) : Results.NoContent());
reminders.MapPost("/batches/{id:guid}/stop", async (Guid id, ISmsReminderStore store, HttpContext ctx, CancellationToken ct) =>
    await store.Stop(id, GetActor(ctx), ct) is { } batch ? Results.Ok(batch) : Results.NotFound()).RequireAuthorization("messages.send");
reminders.MapGet("/batches", async (int? skip, int? take, ISmsReminderStore store, HttpContext ctx, CancellationToken ct) => Results.Ok(await store.History(skip ?? 0, take ?? 15, GetActor(ctx), ct)));
reminders.MapGet("/batches/{id:guid}", async (Guid id, ISmsReminderStore store, HttpContext ctx, CancellationToken ct) =>
    await store.Batch(id, GetActor(ctx), ct) is { } batch ? Results.Ok(batch) : Results.NotFound());
reminders.MapPost("/batches/{id:guid}/send-next", async (Guid id, bool? compact, ISmsReminderStore store, HttpContext ctx, CancellationToken ct) =>
    await store.SendNext(id, GetActor(ctx), ct, compact ?? false) is { } batch ? Results.Ok(batch) : Results.NotFound()).RequireAuthorization("messages.send").RequireRateLimiting("sms-reminders");
app.MapGet("/api/sms/balance", async (ISmsApiSender sms, CancellationToken ct) => Results.Ok(new SmsBalanceView(await sms.Balance(ct)))).RequireAuthorization("messages.read");
app.MapPost("/api/settings/sms/test", async (SmsTestRequest request, ISmsTestSender sender, HttpContext ctx, CancellationToken ct) => Results.Ok(await sender.SendTest(request, GetActor(ctx), ct))).RequireAuthorization("messages.send").RequireRateLimiting("sms-test");
if (simulatorOptions.Enabled)
{
    // M26 automation simulator (Admin only). Not mapped at all outside Development.
    app.MapGet("/api/automation/simulate/available", () => Results.Ok(new { available = true })).RequireAuthorization("admin");
    app.MapPost("/api/automation/simulate/payment", async (SimulatedPaymentInput input, IAutomationSimulator simulator, CancellationToken ct) =>
        Results.Ok(await simulator.PreviewPayment(input, ct))).RequireAuthorization("admin");
    app.MapPost("/api/automation/simulate/scenarios", async (ScenarioInput input, IAutomationSimulator simulator, CancellationToken ct) =>
        Results.Ok(await simulator.PreviewScenarios(input, ct))).RequireAuthorization("admin");
    app.MapGet("/api/automation/simulate/reminders", async (int? templateId, IMonthlyReminderStore store, CancellationToken ct) =>
        Results.Ok(await store.PreviewMonth(templateId, ct))).RequireAuthorization("admin");
    app.MapPost("/api/automation/pull-now", async (PaymentPull pull, IPaymentInboxSignal inbox, ITenantContextAccessor tenant, CancellationToken ct) =>
    {
        var fetched = await pull.RunTenant(tenant.Current!.Id, ct);
        inbox.Signal();
        return Results.Ok(new PullNowResult(fetched));
    }).RequireAuthorization("admin");
    app.MapGet("/api/automation/simulate/real-run", async (IAutomationSimulator simulator, CancellationToken ct) =>
        Results.Ok(await simulator.RealRunStatus(ct))).RequireAuthorization("admin");
    // Real simulated payments: any company (owner decision); every SMS for them goes to the number entered (SmsTo).
    app.MapPost("/api/automation/simulate/real-run/payment", async (SimulatedPaymentInput input, IAutomationSimulator simulator, IPaymentInboxSignal inbox,
        HttpContext ctx, CancellationToken ct) =>
    {
        var queued = await simulator.QueueTestPayment(input, GetActor(ctx), ct);
        inbox.Signal();
        return Results.Ok(queued);
    }).RequireAuthorization("admin");
    app.MapPost("/api/automation/simulate/real-run/scenarios", async (ScenarioInput input, IAutomationSimulator simulator, IPaymentInboxSignal inbox,
        HttpContext ctx, CancellationToken ct) =>
    {
        var queued = await simulator.QueueScenarios(input, GetActor(ctx), ct);
        inbox.Signal();
        return Results.Ok(queued);
    }).RequireAuthorization("admin");
    app.MapGet("/api/automation/simulate/real-run/status", async (string? ids, IAutomationSimulator simulator, CancellationToken ct) =>
        Results.Ok(await simulator.Status((ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), ct))).RequireAuthorization("admin");
    app.MapPost("/api/automation/simulate/real-run/undo", async (IAutomationSimulator simulator, IBillingStore billing, IMpesaStore mpesa, HttpContext ctx, CancellationToken ct) =>
        Results.Ok(await SimulatorUndo.Run(simulator, billing, mpesa, GetActor(ctx), ct))).RequireAuthorization("admin");
    // Run reminders now texts every debtor, so it stays limited to allow-listed test databases.
    app.MapPost("/api/automation/simulate/real-run/reminders", async (IAutomationSimulator simulator, IMonthlyReminderStore store, SmsReminderQueue queue,
        HttpContext ctx, CancellationToken ct) =>
    {
        if (!(await simulator.RealRunStatus(ct)).RemindersAllowed) return Results.Json(new { error = SqlAutomationSimulator.NotTestDatabase }, statusCode: 403);
        var result = await store.RunNow(ct) switch
        {
            MonthlyRunOutcome.Started => new ReminderRunNowResult("started", "Monthly reminders queued."),
            MonthlyRunOutcome.AlreadyRan => new ReminderRunNowResult("already-ran", "This month's reminders already ran."),
            MonthlyRunOutcome.Off => new ReminderRunNowResult("off", "Monthly reminders are off."),
            MonthlyRunOutcome.Blocked => new ReminderRunNowResult("blocked", "Monthly reminders not sent: see the Automation log."),
            _ => new ReminderRunNowResult("nothing-owed", "Nobody owes this month.")
        };
        if (result.Outcome == "started") queue.Wake();
        await simulator.AuditReminderRun(result.Outcome, GetActor(ctx), ct);
        return Results.Ok(result);
    }).RequireAuthorization("admin");
}
// M21 automation log: every automatic action, newest first. From/to are EAT business dates.
app.MapGet("/api/automation-log", async (DateTime? from, DateTime? to, string? kind, string? search, int? skip, int? take, IAutomationStore store, CancellationToken ct) =>
    Results.Ok(await store.Log(from, to, kind, search, skip ?? 0, take ?? 15, ct))).RequireAuthorization("settings.read");
// M21 company letter (K1, K2...), Require ID number, and numbering existing customers.
app.MapGet("/api/settings/automation", async (IAutomationStore store, CancellationToken ct) => Results.Ok(await store.Settings(ct))).RequireAuthorization("settings.read");
app.MapPut("/api/settings/automation", async (AutomationSettingsUpdate update, IAutomationStore store, HttpContext ctx, CancellationToken ct) =>
    Results.Ok(await store.SaveSettings(update, GetActor(ctx), ct))).RequireAuthorization("settings.write");
app.MapPost("/api/settings/automation/assign-numbers", async (IAutomationStore store, HttpContext ctx, CancellationToken ct) =>
    Results.Ok(await store.AssignNumbers(GetActor(ctx), ct))).RequireAuthorization("settings.write");
// M25 monthly balance reminders: on/off, day 1-28, time (EAT) and the SMS template; sent by the background scheduler.
app.MapGet("/api/settings/monthly-reminders", async (IMonthlyReminderStore store, CancellationToken ct) => Results.Ok(await store.Settings(ct))).RequireAuthorization("settings.read");
app.MapPut("/api/settings/monthly-reminders", async (MonthlyReminderSettingsUpdate update, IMonthlyReminderStore store, HttpContext ctx, CancellationToken ct) =>
    Results.Ok(await store.SaveSettings(update, GetActor(ctx), ct))).RequireAuthorization("settings.write");
// M22 payment links: Paybill / Buy Goods, till, pull, Equity login; new links are shown once (only a hash is stored).
app.MapGet("/api/settings/payment-links", async (IPaymentLinkSettingsStore store, CancellationToken ct) => Results.Ok(await store.PaymentLinkSettings(ct))).RequireAuthorization("settings.read");
app.MapPut("/api/settings/payment-links", async (PaymentLinkSettingsUpdate update, IPaymentLinkSettingsStore store, IPasswordHasher<EquityCredential> hasher, HttpContext ctx, CancellationToken ct) =>
{
    string? hash = null;
    if (!string.IsNullOrEmpty(update?.NewEquityPassword))
    {
        if (update.NewEquityPassword.Length is < 8 or > 200) throw new ArgumentException("Equity password: 8 to 200 characters.");
        hash = hasher.HashPassword(new(update.EquityUsername?.Trim() ?? ""), update.NewEquityPassword);
    }
    return Results.Ok(await store.SavePaymentLinkSettings(update!, hash, GetActor(ctx), ct));
}).RequireAuthorization("settings.write");
// Spec: only an Admin generates links (it stops the registered ones and reveals the secret). Behind a proxy or tunnel set
// PaymentIntake:PublicBaseUrl to the public https address; otherwise the address of this request is used.
app.MapPost("/api/settings/payment-links/new", async (IPaymentLinkSettingsStore store, IConfiguration config, HttpContext ctx, CancellationToken ct) =>
{
    var secret = await store.NewPaymentLink(GetActor(ctx), ct);
    var publicBase = config["PaymentIntake:PublicBaseUrl"]?.Trim().TrimEnd('/');
    var site = string.IsNullOrEmpty(publicBase) ? $"{ctx.Request.Scheme}://{ctx.Request.Host}{ctx.Request.PathBase}" : publicBase;
    var root = $"{site}{PaymentEndpoints.Prefix}/{ctx.User.FindFirstValue(TenantSession.TenantCodeClaim)}/{secret}";
    return Results.Ok(new PaymentLinksCreated(root + "/c2b/validate", root + "/c2b/confirm", root + "/family/notify", root + "/equity"));
}).RequireAuthorization("admin");
// M21 "Send account number": SMS one customer their system account number (ACCOUNT NUMBER template). Bulk sends use SMS reminders.
app.MapPost("/api/customers/{id:int}/send-account-number", async (int id, IAutomationStore store, HttpContext ctx, CancellationToken ct) =>
    await store.SendAccountNumber(id, GetActor(ctx), ct) is { } result ? Results.Ok(result) : Results.NotFound())
    .RequireAuthorization("messages.send").RequireRateLimiting("sms-test");
// M10 M-Pesa API settings (desktop MpesaApiSettings); secrets are write-only.
app.MapGet("/api/settings/mpesa-api", async (ISettingsStore store, CancellationToken ct) => await store.MpesaApi(ct) is { } s ? Results.Ok(s) : Results.NoContent()).RequireAuthorization("settings.read");
app.MapPut("/api/settings/mpesa-api", async (MpesaApiSettingsUpdate update, ISettingsStore store, HttpContext ctx, CancellationToken ct) => Results.Ok(await store.SaveMpesaApi(update, GetActor(ctx), ct))).RequireAuthorization("settings.write");
// M09 M-Pesa payments (desktop ProcessedMpesa) and raw messages (MpesaFullMessages). Delete: unmatched only, with a reason.
app.MapGet("/api/mpesa/payments/{id:int}/candidates", async (int id, IBillingStore store, CancellationToken ct) =>
    await store.MpesaCandidates(id, ct) is { } items ? Results.Ok(items) : Results.NotFound())
    .RequireAuthorization("mpesa.read", "billing.read", "billing.payments");
app.MapPost("/api/mpesa/payments/{id:int}/match", async (int id, MpesaMatchInput input, IBillingStore store, ReceiptQueue receipts, HttpContext ctx, CancellationToken ct) =>
{
    if (await store.MatchMpesa(id, input, GetActor(ctx), ct) is not { } payment) return Results.NotFound();
    receipts.Wake();
    return Results.Created($"/api/billing/payments/{payment.Id}", payment);
})
    .RequireAuthorization("mpesa.read", "billing.read", "billing.payments");
// M28 Match several: preview (read only), then post the ticked payments; same permissions as matching one payment.
app.MapPost("/api/mpesa/payments/bulk-match/preview", async (BulkMatchQuery query, IBillingStore store, CancellationToken ct) => Results.Ok(await store.BulkMatchPreview(query, ct)))
    .RequireAuthorization("mpesa.read", "billing.read", "billing.payments");
app.MapPost("/api/mpesa/payments/bulk-match", async (BulkMatchRequest request, IBillingStore store, ReceiptQueue receipts, HttpContext ctx, CancellationToken ct) =>
{
    var result = await store.BulkMatch(request, GetActor(ctx), ct);
    if (result.Matched > 0) receipts.Wake();
    return Results.Ok(result);
})
    .RequireAuthorization("mpesa.read", "billing.read", "billing.payments");
app.MapGet("/api/mpesa/payments", async (DateTime? from, DateTime? to, string? search, bool? unmatched, int? skip, int? take, IMpesaStore store, CancellationToken ct) =>
    Results.Ok(await store.Payments(new MpesaPaymentQuery(from, to, search, unmatched ?? false), skip ?? 0, take ?? 15, ct))).RequireAuthorization("mpesa.read");
app.MapGet("/api/mpesa/payments/export", async (DateTime? from, DateTime? to, string? search, bool? unmatched, IMpesaStore store, CancellationToken ct) =>
{
    var rows = await store.PaymentsForExport(new MpesaPaymentQuery(from, to, search, unmatched ?? false), ct);
    var bytes = XlsxWriter.Write("M-Pesa payments", ["Id", "Trx number", "Customer", "Entry date", "Trx date", "Trx time", "Tel", "Account typed", "Source", "Amount", "Status"],
        rows.Select(r => (IReadOnlyList<object?>)[r.Id, r.TransactionNumber.Trim(), r.CustomerName, r.EntryDate, r.TransactionDate?.Trim(), r.TransactionTime, r.Tel, r.BillRef, r.FromApi ? "API" : "SMS", r.Amount, r.Matched ? "Matched" : "Unmatched"]));
    return Results.File(bytes, XlsxWriter.ContentType, $"MpesaPayments-{from:yyyyMMdd}-{to:yyyyMMdd}.xlsx");
}).RequireAuthorization("mpesa.read");
app.MapPost("/api/mpesa/payments/{id:int}/delete", async (int id, MpesaDeleteRequest request, IMpesaStore store, HttpContext ctx, CancellationToken ct) =>
    await store.DeletePayment(id, request, GetActor(ctx), ct) ? Results.NoContent() : Results.NotFound()).RequireAuthorization("mpesa.delete");
app.MapGet("/api/mpesa/messages", async (DateTime? day, string? search, int? skip, int? take, IMpesaStore store, CancellationToken ct) =>
    Results.Ok(await store.Messages(day, search, skip ?? 0, take ?? 15, ct))).RequireAuthorization("mpesa.read");
// M11 expenses (desktop dbo.monthly_expense) with simple payables, expense types, suppliers, services and receivables. No deletes.
// Type, supplier and service lists are readable by expense writers too, so the expense form needs no extra grant.
app.MapGet("/api/expense-types", async (IExpenseStore store, CancellationToken ct) => Results.Ok(await store.ExpenseTypes(ct))).RequireAuthorization("expenses.read");
app.MapPost("/api/expense-types", async (NamedItemInput input, IExpenseStore store, HttpContext ctx, CancellationToken ct) => { var t = await store.CreateExpenseType(input, GetActor(ctx), ct); return Results.Created($"/api/expense-types/{t.Id}", t); }).RequireAuthorization("expenses.write");
app.MapPut("/api/expense-types/{id:int}", async (int id, NamedItemUpdate update, IExpenseStore store, HttpContext ctx, CancellationToken ct) => await store.UpdateExpenseType(id, update, GetActor(ctx), ct) is { } t ? Results.Ok(t) : Results.NotFound()).RequireAuthorization("expenses.write");
app.MapGet("/api/suppliers", async (IExpenseStore store, CancellationToken ct) => Results.Ok(await store.Suppliers(ct))).RequireAuthorization("expenses.read");
app.MapPost("/api/suppliers", async (SupplierInput input, IExpenseStore store, HttpContext ctx, CancellationToken ct) => { var s = await store.CreateSupplier(input, GetActor(ctx), ct); return Results.Created($"/api/suppliers/{s.Id}", s); }).RequireAuthorization("expenses.write");
app.MapPut("/api/suppliers/{id:int}", async (int id, SupplierUpdate update, IExpenseStore store, HttpContext ctx, CancellationToken ct) => await store.UpdateSupplier(id, update, GetActor(ctx), ct) is { } s ? Results.Ok(s) : Results.NotFound()).RequireAuthorization("expenses.write");
app.MapGet("/api/services", async (IExpenseStore store, CancellationToken ct) => Results.Ok(await store.Services(ct))).RequireAuthorization("services.read");
app.MapPost("/api/services", async (ServiceInput input, IExpenseStore store, HttpContext ctx, CancellationToken ct) => { var s = await store.CreateService(input, GetActor(ctx), ct); return Results.Created($"/api/services/{s.Id}", s); }).RequireAuthorization("services.write");
app.MapPut("/api/services/{id:int}", async (int id, ServiceUpdate update, IExpenseStore store, HttpContext ctx, CancellationToken ct) => await store.UpdateService(id, update, GetActor(ctx), ct) is { } s ? Results.Ok(s) : Results.NotFound()).RequireAuthorization("services.write");
app.MapGet("/api/expenses", async (DateTime? from, DateTime? to, int? typeId, int? supplierId, string? status, string? search, int? skip, int? take, IExpenseStore store, CancellationToken ct) =>
    Results.Ok(await store.Expenses(from, to, typeId, supplierId, status, search, skip ?? 0, take ?? 15, ct))).RequireAuthorization("expenses.read");
app.MapGet("/api/expenses/{id:int}", async (int id, IExpenseStore store, CancellationToken ct) => await store.Expense(id, ct) is { } e ? Results.Ok(e) : Results.NotFound()).RequireAuthorization("expenses.read");
app.MapPost("/api/expenses", async (ExpenseInput input, IExpenseStore store, HttpContext ctx, CancellationToken ct) => { var e = await store.CreateExpense(input, GetActor(ctx), ct); return Results.Created($"/api/expenses/{e.Id}", e); }).RequireAuthorization("expenses.write");
app.MapPut("/api/expenses/{id:int}", async (int id, ExpenseUpdate update, IExpenseStore store, HttpContext ctx, CancellationToken ct) => await store.UpdateExpense(id, update, GetActor(ctx), ct) is { } e ? Results.Ok(e) : Results.NotFound()).RequireAuthorization("expenses.write");
app.MapPost("/api/expenses/{id:int}/payments", async (int id, ExpensePaymentInput input, IExpenseStore store, HttpContext ctx, CancellationToken ct) => await store.PayExpense(id, input, GetActor(ctx), ct) is { } e ? Results.Ok(e) : Results.NotFound()).RequireAuthorization("expenses.pay");
app.MapGet("/api/payables", async (IExpenseStore store, CancellationToken ct) => Results.Ok(await store.Payables(ct))).RequireAuthorization("expenses.read");

// M12 money accounts (dbo.money_account, migration 013). Petty cash and Mobile money are built in; users add bank accounts. No deletes.
app.MapGet("/api/money-accounts", async (IMoneyStore store, CancellationToken ct) => Results.Ok(await store.Accounts(ct))).RequireAuthorization("money-accounts.list");
app.MapGet("/api/money-accounts/{id:int}", async (int id, IMoneyStore store, CancellationToken ct) => await store.Account(id, ct) is { } a ? Results.Ok(a) : Results.NotFound()).RequireAuthorization("accounts.read");
app.MapGet("/api/money-accounts/{id:int}/movements", async (int id, int? skip, int? take, IMoneyStore store, CancellationToken ct) => await store.Movements(id, skip ?? 0, take ?? 15, ct) is { } m ? Results.Ok(m) : Results.NotFound()).RequireAuthorization("accounts.read");
app.MapPost("/api/money-accounts", async (MoneyAccountInput input, IMoneyStore store, HttpContext ctx, CancellationToken ct) => { var a = await store.CreateBankAccount(input, GetActor(ctx), ct); return Results.Created($"/api/money-accounts/{a.Id}", a); }).RequireAuthorization("accounts.write");
app.MapPut("/api/money-accounts/{id:int}", async (int id, MoneyAccountUpdate update, IMoneyStore store, HttpContext ctx, CancellationToken ct) => await store.UpdateAccount(id, update, GetActor(ctx), ct) is { } a ? Results.Ok(a) : Results.NotFound()).RequireAuthorization("accounts.write");

// M12 invoices for credit customers (dbo.sales_invoice, migration 013). Never edited: an unpaid invoice is cancelled with a reason.
app.MapGet("/api/credit-customers", async (string? search, IInvoiceStore store, CancellationToken ct) => Results.Ok(await store.CreditCustomers(search, ct))).RequireAuthorization("invoices.read");
app.MapGet("/api/invoices", async (string? search, string? status, int? customerId, DateTime? from, DateTime? to, int? skip, int? take, IInvoiceStore store, CancellationToken ct) =>
    Results.Ok(await store.Invoices(search, status, customerId, from, to, skip ?? 0, take ?? 15, ct))).RequireAuthorization("invoices.read");
app.MapGet("/api/invoices/{id:int}", async (int id, IInvoiceStore store, CancellationToken ct) => await store.Invoice(id, ct) is { } i ? Results.Ok(i) : Results.NotFound()).RequireAuthorization("invoices.read");
app.MapGet("/api/invoices/{id:int}/print", async (int id, IInvoiceStore store, CancellationToken ct) => await store.InvoicePrint(id, ct) is { } p ? Results.Ok(p) : Results.NotFound()).RequireAuthorization("invoices.read");
app.MapPost("/api/invoices", async (InvoiceInput input, IInvoiceStore store, HttpContext ctx, CancellationToken ct) => { var i = await store.CreateInvoice(input, GetActor(ctx), ct); return Results.Created($"/api/invoices/{i.Id}", i); }).RequireAuthorization("invoices.write");
app.MapPost("/api/invoices/{id:int}/cancel", async (int id, InvoiceCancelInput input, IInvoiceStore store, HttpContext ctx, CancellationToken ct) => await store.CancelInvoice(id, input, GetActor(ctx), ct) is { } i ? Results.Ok(i) : Results.NotFound()).RequireAuthorization("invoices.write");

// M12 payments received against invoices (dbo.customer_receipt). Never edited: a wrong payment is reversed with a reason.
app.MapGet("/api/receipts", async (string? search, int? customerId, DateTime? from, DateTime? to, int? skip, int? take, IInvoiceStore store, CancellationToken ct) =>
    Results.Ok(await store.Receipts(search, customerId, from, to, skip ?? 0, take ?? 15, ct))).RequireAuthorization("invoices.read");
app.MapGet("/api/receipts/{id:int}", async (int id, IInvoiceStore store, CancellationToken ct) => await store.Receipt(id, ct) is { } r ? Results.Ok(r) : Results.NotFound()).RequireAuthorization("invoices.read");
app.MapGet("/api/receipts/{id:int}/print", async (int id, IInvoiceStore store, CancellationToken ct) => await store.ReceiptPrint(id, ct) is { } p ? Results.Ok(p) : Results.NotFound()).RequireAuthorization("invoices.read");
app.MapPost("/api/receipts", async (ReceiptInput input, IInvoiceStore store, HttpContext ctx, CancellationToken ct) => { var r = await store.ReceivePayment(input, GetActor(ctx), ct); return Results.Created($"/api/receipts/{r.Id}", r); }).RequireAuthorization("payments.receive");
app.MapPost("/api/receipts/{id:int}/reverse", async (int id, ReceiptReverseInput input, IInvoiceStore store, HttpContext ctx, CancellationToken ct) => await store.ReverseReceipt(id, input, GetActor(ctx), ct) is { } r ? Results.Ok(r) : Results.NotFound()).RequireAuthorization("payments.receive");
app.MapGet("/api/receivables", async (string? search, int? skip, int? take, IInvoiceStore store, CancellationToken ct) => Results.Ok(await store.Receivables(search, skip ?? 0, take ?? 15, ct))).RequireAuthorization("invoices.read");

// M08 message templates (desktop SmsTemplate, dbo.TblSms). No delete, like the desktop.
app.MapGet("/api/message-templates", async (string? search, int? skip, int? take, IMessageTemplateStore store, CancellationToken ct) => Results.Ok(await store.Templates(search, skip ?? 0, take ?? 15, ct))).RequireAuthorization("messages.read");
app.MapGet("/api/message-templates/{id:int}", async (int id, IMessageTemplateStore store, CancellationToken ct) => await store.Template(id, ct) is { } t ? Results.Ok(t) : Results.NotFound()).RequireAuthorization("messages.read");
app.MapPost("/api/message-templates", async (MessageTemplateInput input, IMessageTemplateStore store, HttpContext ctx, CancellationToken ct) => { var t = await store.Create(input, GetActor(ctx), ct); return Results.Created($"/api/message-templates/{t.Id}", t); }).RequireAuthorization("messages.write");
app.MapPut("/api/message-templates/{id:int}", async (int id, MessageTemplateUpdate update, IMessageTemplateStore store, HttpContext ctx, CancellationToken ct) => await store.Update(id, update, GetActor(ctx), ct) is { } t ? Results.Ok(t) : Results.NotFound()).RequireAuthorization("messages.write");
// M13 regular-customer billing.
app.MapGet("/api/billing/preview", async (int? year, int? estateId, string? flag, bool? excludeUnpaid, int? skip, int? take, IBillingStore store, CancellationToken ct) =>
    Results.Ok(await store.Preview(year ?? BillingRules.DefaultYear(BusinessTime.Today(TimeProvider.System.GetUtcNow())), estateId, flag, excludeUnpaid ?? false, skip ?? 0, take ?? 15, ct))).RequireAuthorization("billing.read");
app.MapPost("/api/billing/runs", async (BillingRunInput input, IBillingStore store, HttpContext ctx, CancellationToken ct) => { var r = await store.Generate(input, GetActor(ctx), ct); return Results.Created($"/api/billing/runs/{r.Id}", r); }).RequireAuthorization("billing.generate");
app.MapGet("/api/billing/runs", async (int? skip, int? take, IBillingStore store, CancellationToken ct) => Results.Ok(await store.Runs(skip ?? 0, take ?? 15, ct))).RequireAuthorization("billing.read");
app.MapGet("/api/billing/runs/{id:int}/inactive", async (int id, int? skip, int? take, IBillingStore store, CancellationToken ct) =>
    await store.RunInactive(id, skip ?? 0, take ?? 50, ct) is { } page ? Results.Ok(page) : Results.NotFound()).RequireAuthorization("billing.read");
app.MapGet("/api/billing/runs/{id:int}", async (int id, string? search, int? skip, int? take, IBillingStore store, CancellationToken ct) =>
    await store.Run(id, search, skip ?? 0, take ?? 15, ct) is { } r ? Results.Ok(r) : Results.NotFound()).RequireAuthorization("billing.read");
app.MapGet("/api/billing/estate-options", async (IApplicationStore store, CancellationToken ct) => Results.Ok(await store.Estates(ct))).RequireAuthorization("billing.read");
app.MapGet("/api/billing/monthly", async (int? year, int? estateId, string? search, bool? gapsOnly, string? balance, int? period, int? skip, int? take, bool? all, IBillingStore store, CancellationToken ct) =>
    Results.Ok(await store.Monthly(new BillingMonthlyQuery(year ?? BusinessTime.Today(TimeProvider.System.GetUtcNow()).Year, estateId, search, gapsOnly ?? false, balance, period,
        skip ?? 0, take ?? 15, all ?? false), ct))).RequireAuthorization("billing.read");
app.MapPost("/api/billing/monthly/{rowId:int}/months/{month:int}", async (int rowId, int month, RegularMonthEditInput input, IBillingStore store, HttpContext ctx, CancellationToken ct) =>
    await store.EditMonth(rowId, month, input, GetActor(ctx), ct) is { } e ? Results.Created($"/api/billing/edits/{e.Id}", e) : Results.NotFound()).RequireAuthorization("billing.edit");
app.MapGet("/api/billing/edits/{id:int}", async (int id, IBillingStore store, CancellationToken ct) => await store.MonthEdit(id, ct) is { } e ? Results.Ok(e) : Results.NotFound()).RequireAuthorization("billing.read");
app.MapGet("/api/billing/entries", async (string? search, string? account, DateTime? from, DateTime? to, string? mode, string? kind, int? skip, int? take, IBillingStore store, CancellationToken ct) =>
    Results.Ok(await store.Entries(search, from, to, mode, kind, skip ?? 0, take ?? 15, ct, account))).RequireAuthorization("billing.read");
app.MapGet("/api/billing/print-header", async (IBillingStore store, CancellationToken ct) => Results.Ok(await store.PrintHeader(ct))).RequireAuthorization("print-header");
app.MapGet("/api/billing/customers/{account}/months", async (string account, IBillingStore store, CancellationToken ct) => Results.Ok(await store.OpenMonths(account, ct))).RequireAuthorization("billing.read");
// M23 admin dashboard (owner: admins only). Read-only; figures match Who owes and Collections by date.
app.MapGet("/api/dashboard", async (int? year, int? month, int? estateId, IDashboardStore store, CancellationToken ct) =>
    Results.Ok(await store.Dashboard(year, month, estateId, ct))).RequireAuthorization("admin");
app.MapGet("/api/dashboard/estates/export", async (int? year, int? month, int? estateId, IDashboardStore store, CancellationToken ct) =>
{
    var view = await store.Dashboard(year, month, estateId, ct);
    static object? Rate(DashboardEstateRow r) => r.Billed > 0 ? Math.Round(r.Collected * 100 / r.Billed, 0) : null;
    var bytes = XlsxWriter.Write($"Collections by estate {view.Year}-{view.Month:00}", ["Estate", "Customers", "Billed", "Collected", "Collection rate %", "Outstanding"],
        view.Estates.Append(view.Total).Select(r => (IReadOnlyList<object?>)[r.Name, r.Customers, r.Billed, r.Collected, Rate(r), r.Outstanding]));
    return Results.File(bytes, XlsxWriter.ContentType, $"Dashboard-{view.Year}{view.Month:00}.xlsx");
}).RequireAuthorization("admin");
app.MapGet("/api/billing/who-owes", async (int year, int? estateId, string? search, string? balance, int? period, int? skip, int? take,
    bool? all, string? sort, bool? descending, bool? groupByEstate, IBillingStore store, CancellationToken ct) =>
    Results.Ok(await store.WhoOwes(new(year, estateId, search, balance, period, skip ?? 0, take ?? 15, all ?? false, sort, descending ?? false, groupByEstate ?? false), ct))).RequireAuthorization("billing.read");
app.MapGet("/api/billing/collections", async (DateTime? from, DateTime? to, int? estateId, string? search, string? mode, int? skip, int? take, bool? all,
    IBillingStore store, CancellationToken ct) => from is null || to is null
        ? Results.Problem(statusCode: 400, title: "Validation failed", detail: "Choose the From and To dates.")
        : Results.Ok(await store.Collections(new(from.Value, to.Value, estateId, search, mode, skip ?? 0, take ?? 15, all ?? false), ct))).RequireAuthorization("billing.read");
app.MapGet("/api/billing/estate-statements", async (int estateId, int year, int? skip, int? take, bool? all, IBillingStore store, CancellationToken ct) =>
    await store.EstateStatements(estateId, year, skip ?? 0, take ?? 15, all ?? false, ct) is { } statements ? Results.Ok(statements) : Results.NotFound()).RequireAuthorization("billing.read");
app.MapGet("/api/billing/statements/{account}/years", async (string account, IBillingStore store, CancellationToken ct) =>
    await store.StatementYears(account, ct) is { } years ? Results.Ok(years) : Results.NotFound()).RequireAuthorization("billing.read");
app.MapGet("/api/billing/statements/{account}", async (string account, int year, int? skip, int? take, bool? all, IBillingStore store, CancellationToken ct) =>
    await store.Statement(account, year, skip ?? 0, take ?? 15, all ?? false, ct) is { } statement ? Results.Ok(statement) : Results.NotFound()).RequireAuthorization("billing.read");
app.MapGet("/api/billing/customers", async (string? search, IBillingStore store, CancellationToken ct) => Results.Ok(await store.Customers(search, ct))).RequireAuthorization("billing.read");
app.MapGet("/api/billing/payments", async (string? search, DateTime? from, DateTime? to, int? skip, int? take, IBillingStore store, CancellationToken ct) =>
    Results.Ok(await store.Payments(search, from, to, skip ?? 0, take ?? 15, ct))).RequireAuthorization("billing.read");
app.MapGet("/api/billing/payments/{id:int}", async (int id, IBillingStore store, CancellationToken ct) => await store.Payment(id, ct) is { } p ? Results.Ok(p) : Results.NotFound()).RequireAuthorization("billing.read");
app.MapPost("/api/billing/payments", async (RegularPaymentInput input, IBillingStore store, HttpContext ctx, CancellationToken ct) => { var p = await store.ReceivePayment(input, GetActor(ctx), ct); return Results.Created($"/api/billing/payments/{p.Id}", p); }).RequireAuthorization("billing.payments");
app.MapPost("/api/billing/payments/{id:int}/reverse", async (int id, RegularPaymentReverseInput input, IBillingStore store, HttpContext ctx, CancellationToken ct) =>
    await store.ReversePayment(id, input, GetActor(ctx), ct) is { } p ? Results.Ok(p) : Results.NotFound()).RequireAuthorization("billing.payments").RequireAuthorization("billing.reverse");
app.MapGet("/api/money/income", async (DateTime? from, DateTime? to, int? accountId, string? source, int? skip, int? take, IMoneyStore store, CancellationToken ct) =>
    Results.Ok(await store.Income(from ?? BusinessTime.Today(TimeProvider.System.GetUtcNow()).AddMonths(-1), to ?? BusinessTime.Today(TimeProvider.System.GetUtcNow()), accountId, source, skip ?? 0, take ?? 15, ct))).RequireAuthorization("accounts.read");
// M27 Profit & Loss: needs both income (accounts.read) and expenses (expenses.read); Admin holds every permission. Defaults: this month to today (EAT).
app.MapGet("/api/reports/profit-loss", async (DateTime? from, DateTime? to, IMoneyStore store, CancellationToken ct) =>
{
    var today = BusinessTime.Today(TimeProvider.System.GetUtcNow());
    return Results.Ok(await store.ProfitLoss(from ?? new DateTime(today.Year, today.Month, 1), to ?? today, ct));
}).RequireAuthorization("accounts.read").RequireAuthorization("expenses.read");

app.Run();

static Actor GetActor(HttpContext ctx) => new(long.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!), ctx.TraceIdentifier);
// Permissions come from the principal that TenantSession.Validate rebuilt from the database for this request.
static UserManager GetManager(HttpContext ctx) => new(GetActor(ctx), ctx.User.IsInRole("admin"),
    ctx.User.IsInRole("admin") ? Permissions.All.ToHashSet() : ctx.User.FindAll("permission").Select(c => c.Value).ToHashSet());
public partial class Program { }
internal static class DummyIdentity
{
    internal static readonly UserRecord User = Create();
    private static UserRecord Create()
    {
        var user = new UserRecord(0, "unknown", "", false, 0, null, "");
        return user with { PasswordHash = new PasswordHasher<UserRecord>().HashPassword(user, Guid.NewGuid().ToString()) };
    }
}
