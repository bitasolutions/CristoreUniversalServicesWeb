namespace CristoreServicesManagement.Infrastructure.SqlServer;

public static class ApplicationDatabase
{
    public static bool IsAllowed(string databaseName) =>
        databaseName.Equals("CristoreServicesManagement_Test", StringComparison.OrdinalIgnoreCase) ||
        databaseName.Equals("universal", StringComparison.OrdinalIgnoreCase);
}
