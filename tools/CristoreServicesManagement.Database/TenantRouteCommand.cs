using System.Text.Json;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;
using Microsoft.Extensions.Configuration;

internal static class TenantRouteCommand
{
    public static async Task<int> Run(string[] args)
    {
        var configurationIndex = Array.IndexOf(args, "--configuration");
        if (args.Length < 4 || configurationIndex < 0 || configurationIndex + 1 >= args.Length)
        {
            Console.Error.WriteLine("Usage: tenant-route <code> --configuration <server-config.json> [--then-tenant <code>]. Read-only; no login or business query is performed.");
            return 2;
        }
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddJsonFile(Path.GetFullPath(args[configurationIndex + 1]), optional: false)
                .AddEnvironmentVariables().Build();
            var settings = new TenantConnectionSettings(configuration.GetConnectionString);
            var registry = new SqlTenantRegistry(settings);
            var accessor = new TenantContextAccessor();
            var resolver = new TenantContextResolver(registry, accessor);
            var factory = new SqlTenantConnectionFactory(registry, accessor, settings);
            var context = await resolver.ResolveByCodeAsync(args[1], default);
            await using var connection = await factory.OpenAsync(default);
            Console.WriteLine(JsonSerializer.Serialize(new { context.Id, context.Code, Database = connection.Database, Routing = "Verified" }));
            var secondIndex = Array.IndexOf(args, "--then-tenant");
            if (secondIndex >= 0)
            {
                if (secondIndex + 1 >= args.Length) return 2;
                await resolver.ResolveByCodeAsync(args[secondIndex + 1], default);
            }
            return 0;
        }
        catch (TenantRoutingException ex)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { error = ex.Failure.ToString(), message = ex.Message }));
            return 1;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or FormatException)
        {
            Console.Error.WriteLine("Unable to read routing configuration. Check the local file/environment configuration; no connection details are displayed.");
            return 2;
        }
    }
}
