using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

public sealed partial class SqlImportStore
{
    public Task<byte[]> CustomersTemplate(CancellationToken ct) => throw new NotSupportedException();
    public Task<ImportResult> Customers(ImportFile file, bool save, Actor actor, CancellationToken ct) => throw new NotSupportedException();
}
