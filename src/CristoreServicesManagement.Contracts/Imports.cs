namespace CristoreServicesManagement.Contracts;

/// <summary>M34: an uploaded .xlsx; Content is base64.</summary>
public sealed record ImportFile(string FileName, string Content);
/// <summary>Row is the Excel row number (1 = header row); Column is the template header, or "" when the message names the field.</summary>
public sealed record ImportError(int Row, string Column, string Message);
/// <summary>Rows = data rows read; Saved = rows written (0 for a check, or when any row has an error).</summary>
public sealed record ImportResult(int Rows, IReadOnlyList<ImportError> Errors, int Saved);
