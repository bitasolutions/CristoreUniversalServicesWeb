using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

public sealed partial class SqlImportStore
{
    private static readonly string[] EstateHeaders = ["Code", "Name", "Start no", "Charges"];

    public Task<byte[]> EstatesTemplate(CancellationToken ct)
    {
        var (book, ws) = Template("Estates", EstateHeaders, "Code", "Name");
        Example(ws, "EX1", "EXAMPLE ESTATE " + ExampleMarker, 1, 300);
        return Task.FromResult(Bytes(book));
    }

    /// <summary>Each row runs New estate (code and name unique, charges above zero); a blank Start no means 1.</summary>
    public Task<ImportResult> Estates(ImportFile file, bool save, Actor actor, CancellationToken ct) =>
        Run(file, save, "Estates", EstateHeaders, ["Code", "Name", "Charges"], "Name", (c, tx) =>
        {
            var estates = new SqlApplicationStore(connections, clock);
            return Task.FromResult<Func<Row, Task>>(row => estates.CreateEstateIn(c, tx,
                new EstateInput(row.Text("Code") ?? "", row.Text("Name") ?? "", row.Whole("Start no") ?? 1, row.Number("Charges") ?? 0), actor, ct));
        }, ct);
}
