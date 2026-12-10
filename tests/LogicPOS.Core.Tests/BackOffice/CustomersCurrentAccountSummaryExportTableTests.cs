using System.Globalization;
using LogicPOS.Application.Features.Reports.Customers.CurrentAccount;
using LogicPOS.Application.Features.Reports.Export;
using LogicPOS.Shared.Features.Company;

namespace LogicPOS.Core.Tests.BackOffice;

public sealed class CustomersCurrentAccountSummaryExportTableTests
{
    [Fact]
    public void Extrato_rows_and_totals_match_the_pdf_figures()
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("pt-PT");
        try
        {
            var data = new CustomersCurrentAccountSummaryReportData
            {
                Company = new CompanyInformation { Name = "Padaria Central", FiscalNumber = "500123456" },
                StartDate = new DateOnly(2026, 3, 1),
                EndDate = new DateOnly(2026, 3, 31),
                Rows =
                [
                    new CustomerCurrentAccountTotalRow
                    {
                        FiscalNumber = "200000002",
                        Name = "Ana",
                        TotalDebit = 140m,
                        TotalCredit = 55m,
                        PeriodBalance = 85m,
                        LifetimeBalance = 40m
                    },
                    new CustomerCurrentAccountTotalRow
                    {
                        FiscalNumber = "200000003",
                        Name = "Bruno",
                        TotalDebit = 20m,
                        TotalCredit = 50m,
                        PeriodBalance = -30m,
                        LifetimeBalance = 5m
                    }
                ]
            };

            var report = CustomersCurrentAccountSummaryExportTable.Create(data);

            Assert.Equal("Extrato conta corrente", report.Title);
            Assert.Contains(report.CompanyLines, line => line == "Padaria Central");
            Assert.Equal(
                ["NIF", "Cliente", "Total débito (período)", "Total crédito (período)", "Saldo (período)", "Saldo (todos os tempos)"],
                report.Columns.Select(column => column.Header).ToArray());

            Assert.Equal(2, report.Rows.Count);
            AssertRow(report.Rows[0], "200000002", "Ana", 140m, 55m, 85m, 40m);
            AssertRow(report.Rows[1], "200000003", "Bruno", 20m, 50m, -30m, 5m);

            var totals = Assert.Single(report.Totals);
            Assert.Equal("Totais (todos os clientes)", totals[1].TextValue);
            Assert.Equal(160m, totals[2].NumberValue);
            Assert.Equal(105m, totals[3].NumberValue);
            Assert.Equal(55m, totals[4].NumberValue);
            Assert.Equal(45m, totals[5].NumberValue);
            Assert.Equal(ReportValueKind.Currency, totals[2].Kind);
            Assert.Equal(ReportValueKind.Currency, totals[4].Kind);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static void AssertRow(
        IReadOnlyList<ReportCell> row,
        string fiscalNumber,
        string name,
        decimal debit,
        decimal credit,
        decimal periodBalance,
        decimal lifetimeBalance)
    {
        Assert.Equal(fiscalNumber, row[0].TextValue);
        Assert.Equal(name, row[1].TextValue);
        Assert.Equal(debit, row[2].NumberValue);
        Assert.Equal(credit, row[3].NumberValue);
        Assert.Equal(periodBalance, row[4].NumberValue);
        Assert.Equal(lifetimeBalance, row[5].NumberValue);
    }
}
