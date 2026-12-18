using CristoreServicesManagement.Infrastructure.SqlServer;

namespace CristoreServicesManagement.Tests;

public class ApplicationDatabaseTests
{
    [Theory]
    [InlineData("universal")]
    [InlineData("UNIVERSAL")]
    [InlineData("CristoreServicesManagement_Test")]
    public void ApprovedApplicationDatabasesAreAllowed(string name) => Assert.True(ApplicationDatabase.IsAllowed(name));

    [Theory]
    [InlineData("master")]
    [InlineData("msdb")]
    [InlineData("")]
    [InlineData("CristoreServicesManagement_LegacySnapshot_20261218")]
    public void SystemAndEvidenceDatabasesAreRejected(string name) => Assert.False(ApplicationDatabase.IsAllowed(name));
}
