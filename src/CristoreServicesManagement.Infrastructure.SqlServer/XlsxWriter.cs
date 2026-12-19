using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// Minimal single-sheet .xlsx (Office Open XML) writer with no third-party dependency: a bold header row, inline strings,
/// numbers with two decimals and dates as real Excel dates. Text that looks like a formula is written as text (never as a formula).
/// </summary>
public static class XlsxWriter
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <param name="rows">Each cell: string, decimal/double/int/long (number), DateTime (date) or null (empty).</param>
    public static byte[] Write(string sheetName, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<object?>> rows)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Entry(zip, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>
                """);
            Entry(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
                """);
            Entry(zip, "xl/workbook.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{Escape(sheetName.Length > 31 ? sheetName[..31] : sheetName)}" sheetId="1" r:id="rId1"/></sheets></workbook>
                """);
            Entry(zip, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>
                """);
            // Styles: 0 default, 1 bold header, 2 number 0.00, 3 date dd-mmm-yyyy.
            Entry(zip, "xl/styles.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><numFmts count="1"><numFmt numFmtId="164" formatCode="dd\-mmm\-yyyy"/></numFmts><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="4"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="4" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/></cellXfs></styleSheet>
                """);

            var sheet = zip.CreateEntry("xl/worksheets/sheet1.xml", CompressionLevel.Optimal);
            using var w = new StreamWriter(sheet.Open(), new UTF8Encoding(false));
            w.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><sheetData>""");
            w.Write("<row r=\"1\">");
            foreach (var h in headers) w.Write($"<c t=\"inlineStr\" s=\"1\"><is><t>{Escape(h)}</t></is></c>");
            w.Write("</row>");
            var r = 1;
            foreach (var row in rows)
            {
                r++;
                w.Write($"<row r=\"{r}\">");
                foreach (var cell in row) w.Write(Cell(cell));
                w.Write("</row>");
            }
            w.Write("</sheetData></worksheet>");
        }
        return output.ToArray();
    }

    private static string Cell(object? value) => value switch
    {
        null => "<c/>",
        decimal d => $"<c s=\"2\"><v>{d.ToString(CultureInfo.InvariantCulture)}</v></c>",
        double d => $"<c s=\"2\"><v>{d.ToString(CultureInfo.InvariantCulture)}</v></c>",
        int i => $"<c><v>{i}</v></c>",
        long l => $"<c><v>{l}</v></c>",
        DateTime t => $"<c s=\"3\"><v>{t.Date.ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>",
        _ => $"<c t=\"inlineStr\"><is><t xml:space=\"preserve\">{Escape(value.ToString() ?? "")}</t></is></c>"
    };

    // XML-escape and drop characters that are not allowed in XML 1.0.
    private static string Escape(string s) => SecurityElement.Escape(new string(s.Where(ch => ch is '\t' or '\n' or '\r' or >= ' ' and not ('\uFFFE' or '\uFFFF')).ToArray()))!;

    private static void Entry(ZipArchive zip, string name, string content)
    {
        using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        w.Write(content.Trim());
    }
}
