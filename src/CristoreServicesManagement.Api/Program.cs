using System.Security.Claims;
using System.Threading.RateLimiting;
using CristoreServicesManagement.Application;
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

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddApiDocumentation();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddTenantRouting(builder.Configuration);
builder.Services.AddScoped<IApplicationStore>(sp => new SqlApplicationStore(
    builder.Configuration.GetConnectionString("Application") ?? throw new InvalidOperationException("Configure ConnectionStrings:Application for the web application database."), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<IPasswordHasher<UserRecord>, PasswordHasher<UserRecord>>();
builder.Services.AddAntiforgery(o => { o.HeaderName = "X-CSRF-TOKEN"; o.Cookie.SecurePolicy = CookieSecurePolicy.Always; o.Cookie.SameSite = SameSiteMode.Strict; });
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "__Host-cristore"; o.Cookie.HttpOnly = true; o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Strict; o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false;
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
    o.Events.OnValidatePrincipal = async ctx =>
    {
        if (!long.TryParse(ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) { ctx.RejectPrincipal(); return; }
        var session = await ctx.HttpContext.RequestServices.GetRequiredService<IApplicationStore>().GetSession(id, ctx.Principal?.FindFirstValue("stamp") ?? "", ctx.HttpContext.RequestAborted);
        if (session is null) { ctx.RejectPrincipal(); await ctx.HttpContext.SignOutAsync(); return; }
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, id.ToString()), new(ClaimTypes.Name, session.Username), new("stamp", ctx.Principal!.FindFirstValue("stamp")!) };
        claims.AddRange(session.Permissions.Select(p => new Claim("permission", p)));
        ctx.ReplacePrincipal(new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
    };
});
builder.Services.AddAuthorization(o => { foreach (var p in Permissions.All) o.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("permission", p)); });
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
app.UseExceptionHandler();
app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (ArgumentException ex) { await Results.Problem(statusCode: 400, title: "Validation failed", detail: ex.Message).ExecuteAsync(ctx); }
    catch (SqlException ex) when (ex.Number is 2601 or 2627 or 547)
    { await Results.Problem(statusCode: 409, title: "The code already exists or a referenced record is unavailable.").ExecuteAsync(ctx); }
});
app.UseHttpsRedirection();
app.UseApiDocumentation();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Method is not ("GET" or "HEAD" or "OPTIONS"))
    {
        try { await ctx.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(ctx); }
        catch (AntiforgeryValidationException) { await Results.Problem(statusCode: 400, title: "Invalid CSRF token. Refresh and try again.").ExecuteAsync(ctx); return; }
    }
    ctx.Response.Headers["Cache-Control"] = "no-store";
    await next();
});
app.MapApplicationHealth();
app.MapGet("/api/auth/csrf", (HttpContext ctx, IAntiforgery antiforgery) => Results.Ok(new { token = antiforgery.GetAndStoreTokens(ctx).RequestToken })).AllowAnonymous();
app.MapPost("/api/auth/login", async (LoginRequest request, HttpContext ctx, IApplicationStore store, IPasswordHasher<UserRecord> hasher, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Length > 100 || string.IsNullOrEmpty(request.Password) || request.Password.Length > 1024) return Results.Unauthorized();
    var user = await store.FindUser(request.Username.Trim(), ct);
    var candidate = user ?? DummyIdentity.User;
    var valid = hasher.VerifyHashedPassword(candidate, candidate.PasswordHash, request.Password) != PasswordVerificationResult.Failed;
    if (user is null || !await store.RecordLogin(user, valid, ctx.TraceIdentifier, ct)) return Results.Unauthorized();
    var session = await store.GetSession(user.Id, user.SecurityStamp, ct);
    if (session is null) return Results.Unauthorized();
    var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Name, user.Username), new("stamp", user.SecurityStamp) };
    claims.AddRange(session.Permissions.Select(p => new Claim("permission", p)));
    await ctx.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
    return Results.Ok(session);
}).AllowAnonymous().RequireRateLimiting("login");
app.MapGet("/api/auth/me", (HttpContext ctx) => Results.Ok(new SessionView(long.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!), ctx.User.Identity!.Name!, ctx.User.FindAll("permission").Select(c => c.Value).ToArray()))).RequireAuthorization();
app.MapPost("/api/auth/logout", async (HttpContext ctx, IApplicationStore store, CancellationToken ct) => { await store.AuditLogout(GetActor(ctx), ct); await ctx.SignOutAsync(); return Results.NoContent(); }).RequireAuthorization();
app.MapGet("/api/estates", async (IApplicationStore store, CancellationToken ct) => Results.Ok(await store.Estates(ct))).RequireAuthorization("estates.read");
app.MapPost("/api/estates", async (EstateInput input, IApplicationStore store, HttpContext ctx, CancellationToken ct) => { var estate = await store.CreateEstate(input, GetActor(ctx), ct); return Results.Created($"/api/estates/{estate.Id}", estate); }).RequireAuthorization("estates.write");
app.MapGet("/api/customers", async (IApplicationStore store, CancellationToken ct) => Results.Ok(await store.Customers(ct))).RequireAuthorization("customers.read");
app.MapPost("/api/customers", async (CustomerInput input, IApplicationStore store, HttpContext ctx, CancellationToken ct) => { var customer = await store.CreateCustomer(input, GetActor(ctx), ct); return Results.Created($"/api/customers/{customer.Id}", customer); }).RequireAuthorization("customers.write");
app.MapGet("/api/customers/{id:long}", async (long id, IApplicationStore store, CancellationToken ct) => { var detail = await store.Customer(id, ct); return detail is null ? Results.NotFound() : Results.Ok(detail); }).RequireAuthorization("customers.read", "opening-balances.read");
app.Run();

static Actor GetActor(HttpContext ctx) => new(long.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!), ctx.TraceIdentifier);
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
