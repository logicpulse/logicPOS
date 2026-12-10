using System.Text;
using LogicPOS.Application.Features.Reports.Export;
using LogicPOS.Core.BackOffice;

namespace LogicPOS.Core.Tests.BackOffice;

public sealed class ExportableReportCsvTests
{
    [Fact]
    public void Csv_writes_headers_semicolon_decimal_comma_and_bom_without_company_or_totals()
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
                new ReportColumn("Total", ReportValueKind.Currency),
                new ReportColumn("Estado", ReportValueKind.Text)
            ],
            Rows =
            [
                [
                    ReportCell.Date(new DateTime(2026, 3, 15)),
                    ReportCell.Number(2),
                    ReportCell.Currency(12.50m),
                    ReportCell.Text("Anulado")
                ]
            ],
            Totals =
            [
                [
                    ReportCell.Text("Total"),
                    ReportCell.Number(2),
                    ReportCell.Currency(12.50m),
                    ReportCell.Text(string.Empty)
                ]
            ]
        };

        var bytes = ListingTableExport.ToCsv(report);

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Equal("Data;Documentos;Total;Estado\r\n15/03/2026;2;12,50;Anulado\r\n", text);
    }
}
