using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using LogicPOS.Application.Features.Reports.Export;
using LogicPOS.Core.BackOffice;

namespace LogicPOS.Core.Tests.BackOffice;

public sealed class ExportableReportExcelTests
{
    private static readonly XNamespace Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void Workbook_writes_typed_cells_and_bold_totals_for_a_known_table()
    {
        var report = new ExportableReport
        {
            Title = "Vendas por dia",
            CompanyLines = ["Padaria Central", "NIF: 500123456"],
            Filters = ["De 2026-03-01 a 2026-03-15"],
            Columns =
            [
                new ReportColumn("Data", ReportValueKind.Date),
                new ReportColumn("Documentos", ReportValueKind.Number),
                new ReportColumn("Total", ReportValueKind.Currency)
            ],
            Rows =
            [
                [
                    ReportCell.Date(new DateTime(2026, 3, 15)),
                    ReportCell.Number(2),
                    ReportCell.Currency(12.50m)
                ]
            ],
            Totals =
            [
                [
                    ReportCell.Text("Total"),
                    ReportCell.Number(2),
                    ReportCell.Currency(12.50m)
                ]
            ]
        };

        var bytes = ListingTableExport.ToExcel(report);
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Assert.Single(zip.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal)));

        var sheet = Load(zip, "xl/worksheets/sheet1.xml");
        var styles = Load(zip, "xl/styles.xml");
        var cells = sheet.Descendants(Spreadsheet + "c").Select(cell => ReadCell(cell, styles)).ToList();

        Assert.Contains(cells, cell => cell.Text == "Padaria Central");
        Assert.Contains(cells, cell => cell.Text == "Vendas por dia");
        Assert.Contains(cells, cell => cell.Text == "De 2026-03-01 a 2026-03-15");
        Assert.Contains(cells, cell => cell.Text == "Data" && cell.Bold);
        Assert.Contains(cells, cell => cell.Text == "Total" && cell.Bold);

        var date = Assert.Single(cells, cell => cell.Kind == CellKind.Date);
        Assert.Equal(46096d, date.Number);
        Assert.False(date.Bold);

        var documents = cells.Where(cell => cell.Kind == CellKind.Number && cell.Number == 2d).ToList();
        Assert.Contains(documents, cell => cell.Bold == false);
        Assert.Contains(documents, cell => cell.Bold);

        var money = cells.Where(cell => cell.Kind == CellKind.Currency && cell.Number == 12.5d).ToList();
        Assert.Contains(money, cell => cell.Bold == false);
        Assert.Contains(money, cell => cell.Bold);

        Assert.NotNull(sheet.Root?.Element(Spreadsheet + "cols"));
    }

    private static XDocument Load(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);
        Assert.NotNull(entry);
        using var reader = new StreamReader(entry.Open());
        return XDocument.Parse(reader.ReadToEnd());
    }

    private static Cell ReadCell(XElement cell, XDocument styles)
    {
        var style = StyleOf(styles, (int?)cell.Attribute("s") ?? 0);
        var inline = cell.Element(Spreadsheet + "is")?.Element(Spreadsheet + "t")?.Value;
        var raw = cell.Element(Spreadsheet + "v")?.Value;
        double? number = raw is null ? null : double.Parse(raw, CultureInfo.InvariantCulture);
        var kind = Classify(style.Format, inline is not null);
        return new Cell(inline, number, kind, style.Bold);
    }

    private static CellKind Classify(string? format, bool inlineText)
    {
        if (inlineText || string.IsNullOrWhiteSpace(format) || format == "General")
        {
            return CellKind.Text;
        }

        if (format.Contains("yy", StringComparison.OrdinalIgnoreCase))
        {
            return CellKind.Date;
        }

        if (format.Contains('€') || format.Contains("[$", StringComparison.Ordinal))
        {
            return CellKind.Currency;
        }

        return CellKind.Number;
    }

    private static Style StyleOf(XDocument styles, int index)
    {
        var root = styles.Root!;
        var xfs = root.Element(Spreadsheet + "cellXfs")!.Elements(Spreadsheet + "xf").ToList();
        var xf = xfs[index];
        var fontId = (int?)xf.Attribute("fontId") ?? 0;
        var applyFont = (int?)xf.Attribute("applyFont") == 1;
        var font = root.Element(Spreadsheet + "fonts")!.Elements(Spreadsheet + "font").ElementAt(fontId);
        var bold = applyFont && font.Element(Spreadsheet + "b") is not null;
        var formatId = (int?)xf.Attribute("numFmtId") ?? 0;
        var format = formatId switch
        {
            0 => "General",
            _ => root.Element(Spreadsheet + "numFmts")?
                .Elements(Spreadsheet + "numFmt")
                .FirstOrDefault(item => (int?)item.Attribute("numFmtId") == formatId)?
                .Attribute("formatCode")?.Value ?? "General"
        };
        return new Style(format, bold);
    }

    private enum CellKind
    {
        Text,
        Number,
        Currency,
        Date
    }

    private sealed record Cell(string? Text, double? Number, CellKind Kind, bool Bold);

    private sealed record Style(string Format, bool Bold);
}
