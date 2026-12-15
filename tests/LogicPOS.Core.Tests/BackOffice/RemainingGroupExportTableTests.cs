using System.Globalization;
using System.Text;
using LogicPOS.Application.Features.Reports.Customers;
using LogicPOS.Application.Features.Reports.Export;
using LogicPOS.Application.Features.Reports.Stocks.Movements;
using LogicPOS.Application.Features.Reports.SystemAudits;
using LogicPOS.Core.BackOffice;
using LogicPOS.Shared.Features.Company;

namespace LogicPOS.Core.Tests.BackOffice;

/// <summary>
/// One report from each remaining group: the export table uses the PDF columns and the same row values.
/// </summary>
public sealed class RemainingGroupExportTableTests
{
    [Fact]
    public void Customers_table_matches_the_pdf_columns_and_rows()
    {
        var previousUi = CultureInfo.CurrentUICulture;
        var previous = CultureInfo.CurrentCulture;
        var portuguese = CultureInfo.GetCultureInfo("pt-PT");
        CultureInfo.CurrentUICulture = portuguese;
        CultureInfo.CurrentCulture = portuguese;
        var when = new DateTime(2026, 3, 2, 9, 15, 0);
        var data = new CustomersReportData
        {
            Company = new CompanyInformation { Name = "Padaria Central", FiscalNumber = "500123456" },
            Customers =
            [
                new Customer
                {
                    CreatedAt = when,
                    Code = "C1",
                    Name = "Ana",
                    FiscalNumber = "123456789",
                    Discount = 10m,
                    Telephone = null,
                    Type = "Singular",
                    TypeCode = "S"
                }
            ]
        };

        var report = CustomersExportTable.Create(data);

        Assert.Equal(CustomersExportTable.ReportName, report.Title);
        Assert.Equal(["Código", "Nome", "Desconto", "Telefone", "Número Fiscal"], Headers(report));
        Assert.Equal(ReportValueKind.Number, report.Columns[2].Kind);
        var row = Assert.Single(report.Rows);
        Assert.Equal("C1", row[0].TextValue);
        Assert.Equal("Ana", row[1].TextValue);
        Assert.Equal(10m, row[2].NumberValue);
        Assert.Equal("N/A", row[3].TextValue);
        Assert.Equal("123456789", row[4].TextValue);
        Assert.Contains("Código;Nome;Desconto;Telefone;Número Fiscal", Csv(report));
        Assert.Contains("C1;Ana;10;N/A;123456789", Csv(report));
        CultureInfo.CurrentUICulture = previousUi;
        CultureInfo.CurrentCulture = previous;
    }

    [Fact]
    public void System_audits_table_matches_the_pdf_columns_and_rows()
    {
        var previousUi = CultureInfo.CurrentUICulture;
        var previous = CultureInfo.CurrentCulture;
        var portuguese = CultureInfo.GetCultureInfo("pt-PT");
        CultureInfo.CurrentUICulture = portuguese;
        CultureInfo.CurrentCulture = portuguese;
        var when = new DateTime(2026, 4, 7, 14, 30, 0);
        var data = new SystemAuditsReportData
        {
            Company = new CompanyInformation { Name = "Padaria Central" },
            Audits =
            [
                new Audit
                {
                    Date = when,
                    Description = "Abriu o caixa",
                    UserName = "maria",
                    TerminalDesignation = "Caixa 1"
                }
            ]
        };

        var report = SystemAuditsExportTable.Create(data);

        Assert.Equal(SystemAuditsExportTable.ReportName, report.Title);
        Assert.Equal(["Data", "Descrição", "Utilizador", "Terminal"], Headers(report));
        Assert.Equal(ReportValueKind.Date, report.Columns[0].Kind);
        var row = Assert.Single(report.Rows);
        Assert.Equal(when, row[0].When);
        Assert.Equal("Abriu o caixa", row[1].TextValue);
        Assert.Equal("maria", row[2].TextValue);
        Assert.Equal("Caixa 1", row[3].TextValue);
        Assert.Contains("Data;Descrição;Utilizador;Terminal", Csv(report));
        Assert.Contains("07/04/2026 14:30;Abriu o caixa;maria;Caixa 1", Csv(report));
        CultureInfo.CurrentUICulture = previousUi;
        CultureInfo.CurrentCulture = previous;
    }

    [Fact]
    public void Stock_movements_table_matches_the_pdf_columns_and_rows()
    {
        var previousUi = CultureInfo.CurrentUICulture;
        var previous = CultureInfo.CurrentCulture;
        var portuguese = CultureInfo.GetCultureInfo("pt-PT");
        CultureInfo.CurrentUICulture = portuguese;
        CultureInfo.CurrentCulture = portuguese;
        var when = new DateTime(2026, 5, 1, 8, 0, 0);
        var data = new StockMovementsReportData
        {
            Company = new CompanyInformation { Name = "Padaria Central" },
            Movements =
            [
                new StockMovement
                {
                    DocumentNumber = "ENT 1",
                    Date = when,
                    ArticleCode = "A1",
                    Article = "Farinha",
                    Quantity = 3.5m
                }
            ]
        };

        var report = StockMovementsExportTable.Create(data);

        Assert.Equal("Movimentos de Stock", report.Title);
        Assert.Equal(["Número do Doc.", "Data", "Código", "Designação", "Qnt"], Headers(report));
        Assert.Equal(ReportValueKind.Date, report.Columns[1].Kind);
        Assert.Equal(ReportValueKind.Number, report.Columns[4].Kind);
        var row = Assert.Single(report.Rows);
        Assert.Equal("ENT 1", row[0].TextValue);
        Assert.Equal(when, row[1].When);
        Assert.Equal("A1", row[2].TextValue);
        Assert.Equal("Farinha", row[3].TextValue);
        Assert.Equal(3.5m, row[4].NumberValue);
        Assert.Contains("Número do Doc.;Data;Código;Designação;Qnt", Csv(report));
        Assert.Contains("ENT 1;01/05/2026 08:00;A1;Farinha;3,5", Csv(report));
        CultureInfo.CurrentUICulture = previousUi;
        CultureInfo.CurrentCulture = previous;
    }

    private static string[] Headers(ExportableReport report) =>
        report.Columns.Select(column => column.Header).ToArray();

    private static string Csv(ExportableReport report) =>
        Encoding.UTF8.GetString(ListingTableExport.ToCsv(report));
}
