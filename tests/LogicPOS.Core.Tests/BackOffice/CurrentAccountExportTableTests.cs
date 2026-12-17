using System.Globalization;
using System.Text;
using LogicPOS.Application.Features.Reports.Customers.CurrentAccount;
using LogicPOS.Application.Features.Reports.Export;
using LogicPOS.Core.BackOffice;
using LogicPOS.Shared.Features.Company;

namespace LogicPOS.Core.Tests.BackOffice;

/// <summary>
/// The detailed statement export keeps each customer's opening balance, running balance and final balance.
/// CSV keeps the movement lines and the Saldo column, and drops the company header and company totals.
/// </summary>
public sealed class CurrentAccountExportTableTests
{
    [Fact]
    public void Statement_keeps_per_customer_balances_and_csv_keeps_only_movement_lines()
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("pt-PT");
        try
        {
            var report = CurrentAccountExportTable.Create(Sample());

            Assert.Equal("Extrato conta corrente detalhado", report.Title);
            Assert.Contains(report.Columns, column => column.Header == "Saldo");
            Assert.Contains(report.CompanyLines, line => line == "Padaria Central");

            AssertBalance(report.Rows, "Ana", "Saldo anterior", 60m);
            AssertBalance(report.Rows, "Ana", "Fatura", 40m);
            AssertBalance(report.Rows, "Ana", "Recibo", 30m);
            AssertBalance(report.Rows, "Bruno", "Saldo anterior", 5m);
            AssertBalance(report.Rows, "Bruno", "FT 8", 8m);
            Assert.DoesNotContain(report.Rows, row => row.Any(cell => cell.TextValue is "Total" or "Saldo final"));
            AssertBalance(report.Totals, "Ana", "Saldo final", 30m);
            AssertBalance(report.Totals, "Bruno", "Saldo final", 8m);

            var companyTotal = Assert.Single(
                report.Totals,
                row => row.Any(cell => cell.TextValue == "Saldo Total no Período"));
            Assert.Contains(companyTotal, cell => cell.Kind == ReportValueKind.Currency && cell.NumberValue == 38m);

            var csv = Encoding.UTF8.GetString(ListingTableExport.ToCsv(report));
            Assert.Contains("Data;Cliente;Documento;Número;Doc. associados;Débito;Crédito;Saldo", csv);
            Assert.Contains(";RC 10;FT 40;", csv);
            Assert.Contains("FT 40", csv);
            Assert.Contains("40,00", csv);
            Assert.Contains("Bruno", csv);
            Assert.Contains("8,00", csv);
            Assert.DoesNotContain("Padaria Central", csv);
            Assert.DoesNotContain("Saldo final", csv);
            Assert.DoesNotContain(";Total;", csv);
            Assert.DoesNotContain("Saldo Total no Período", csv);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Window_lines_match_the_statement_and_keep_related_documents()
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("pt-PT");
        try
        {
            var lines = CurrentAccountStatementRows.Build(Sample());

            Assert.Equal(
                ["Saldo anterior", "Fatura", "Recibo", "Total", "Saldo final", "Saldo anterior", "Fatura", "Total", "Saldo final", "Total", "Saldo final"],
                lines.Select(line => line.Document).ToArray());
            var receipt = Assert.Single(lines, line => line.Number == "RC 10");
            Assert.Equal("FT 40", receipt.RelatedDocuments);
            Assert.Equal(30m, receipt.Balance);
            Assert.Equal(38m, lines[^1].Balance);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static void AssertBalance(
        IReadOnlyList<IReadOnlyList<ReportCell>> rows,
        string customer,
        string marker,
        decimal balance)
    {
        var row = Assert.Single(rows, candidate =>
            candidate.Any(cell => cell.TextValue == customer)
            && candidate.Any(cell => cell.TextValue == marker));
        Assert.Contains(row, cell => cell.Kind == ReportValueKind.Currency && cell.NumberValue == balance);
    }

    private static CurrentAccountReportData Sample() => new()
    {
        Company = new CompanyInformation { Name = "Padaria Central", FiscalNumber = "500123456" },
        StartDate = new DateOnly(2026, 3, 1),
        EndDate = new DateOnly(2026, 3, 31),
        ListsAllCustomers = true,
        PeriodTotalDebit = 48m,
        PeriodTotalCredit = 10m,
        PeriodTotalBalance = 38m,
        Sections =
        [
            new CurrentAccountCustomerSection
            {
                CustomerName = "Ana",
                OpeningBalance = 60m,
                TotalDebit = 40m,
                TotalCredit = 10m,
                FinalBalance = 30m,
                Transactions =
                [
                    new Transaction
                    {
                        Date = new DateTime(2026, 3, 2),
                        CustomerName = "Ana",
                        Designation = "Fatura",
                        DocumentNumber = "FT 40",
                        RelatedDocuments = "RC 10",
                        Debit = 40m,
                        Credit = 0m,
                        Balance = 40m
                    },
                    new Transaction
                    {
                        Date = new DateTime(2026, 3, 5),
                        CustomerName = "Ana",
                        Designation = "Recibo",
                        DocumentNumber = "RC 10",
                        RelatedDocuments = "FT 40",
                        Debit = 0m,
                        Credit = 10m,
                        Balance = 30m
                    }
                ]
            },
            new CurrentAccountCustomerSection
            {
                CustomerName = "Bruno",
                OpeningBalance = 5m,
                TotalDebit = 8m,
                TotalCredit = 0m,
                FinalBalance = 8m,
                Transactions =
                [
                    new Transaction
                    {
                        Date = new DateTime(2026, 3, 4),
                        CustomerName = "Bruno",
                        Designation = "Fatura",
                        DocumentNumber = "FT 8",
                        Debit = 8m,
                        Credit = 0m,
                        Balance = 8m
                    }
                ]
            }
        ]
    };
}
