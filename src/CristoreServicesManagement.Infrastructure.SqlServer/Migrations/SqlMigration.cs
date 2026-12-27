using System.Security.Cryptography;
using System.Text;

namespace CristoreServicesManagement.Infrastructure.SqlServer.Migrations;

public sealed record SqlMigration(string Name, byte[] Bytes)
{
    public string Checksum => Convert.ToHexString(SHA256.HashData(Bytes));
    public string Sql => Encoding.UTF8.GetString(Bytes).TrimStart('\uFEFF');

    public static IReadOnlyList<SqlMigration> Embedded(string scope)
    {
        if (scope is not ("Master" or "Tenant" or "Legacy" or "Baseline")) throw new ArgumentException("Unknown migration scope.");
        var assembly = typeof(SqlMigration).Assembly;
        var prefix = $"Migrations.{scope}.";
        return assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).Select(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var bytes = new MemoryStream(); stream.CopyTo(bytes);
                return new SqlMigration(name[prefix.Length..], bytes.ToArray());
            }).ToArray();
    }
}
