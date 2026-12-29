using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Application;

/// <summary>M34: Excel import for new-company onboarding. save=false checks only; save=true writes the whole file only when no row has an error.</summary>
public interface IImportStore
{
    Task<byte[]> EstatesTemplate(CancellationToken ct);
    Task<ImportResult> Estates(ImportFile file, bool save, Actor actor, CancellationToken ct);
    Task<byte[]> CustomersTemplate(CancellationToken ct);
    Task<ImportResult> Customers(ImportFile file, bool save, Actor actor, CancellationToken ct);
}
