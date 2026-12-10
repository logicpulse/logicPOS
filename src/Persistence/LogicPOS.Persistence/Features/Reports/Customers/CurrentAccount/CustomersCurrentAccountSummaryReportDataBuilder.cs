using LogicPOS.Application.Features.Company;
using LogicPOS.Application.Features.Finance.Customers;
using LogicPOS.Application.Features.Reports.Customers.CurrentAccount;
using LogicPOS.Persistence.Database;
using LogicPOS.Shared.Features.Company;
using Microsoft.EntityFrameworkCore;

namespace LogicPOS.Persistence.Features.Reports.Customers.CurrentAccount;

/// <summary>
/// Single source of the summary current-account statement. Shared by every channel that renders
/// the report, so the balance rules live in one place.
/// </summary>
public class CustomersCurrentAccountSummaryReportDataBuilder : ICustomersCurrentAccountSummaryReportDataBuilder
{
    private readonly LogicPOSDbContext _database;
    private readonly ICompanyInformationService _companyInfoService;
    private readonly ICustomerOutstandingBalanceService _balanceService;

    public CustomersCurrentAccountSummaryReportDataBuilder(
        LogicPOSDbContext database,
        ICompanyInformationService? companyInfoService,
        ICustomerOutstandingBalanceService balanceService)
    {
        _database = database;
        _companyInfoService = companyInfoService ?? EmptyCompany.Instance;
        _balanceService = balanceService;
    }

    public async Task<CustomersCurrentAccountSummaryReportData> BuildAsync(
        CustomersCurrentAccountSummaryReportFilter filter,
        CancellationToken ct = default)
    {
        var periodStart = filter.Start.Date;
        var periodEnd = filter.End.Date.AddDays(1).AddTicks(-1);
        var customerId = filter.CustomerId is { } id && id != Guid.Empty ? id : (Guid?)null;

        var documentsQuery = _database.Documents!
            .Where(d => d.IsDeleted == false && d.IsDraft == false && d.Status != "A")
            .Where(d => d.CreatedAt >= periodStart && d.CreatedAt <= periodEnd)
            .Where(d => d.Type == "FT" || d.Type == "ND" || d.Type == "NC"
                || (filter.IncludeInvoiceReceipts && (d.Type == "FS" || d.Type == "FR")));
        if (customerId is { } documentCustomerId)
        {
            documentsQuery = documentsQuery.Where(d => d.CustomerId == documentCustomerId);
        }

        var documentRows = await documentsQuery
            .Select(d => new { d.CustomerId, d.Type, d.TotalFinal })
            .ToListAsync(ct);

        var documentByCustomer = documentRows
            .GroupBy(d => d.CustomerId)
            .ToDictionary(
                g => g.Key,
                g => (
                    Debit: g.Where(d => d.Type == "FT" || d.Type == "ND" || d.Type == "FS" || d.Type == "FR")
                        .Sum(d => d.TotalFinal),
                    Credit: g.Where(d => d.Type == "NC" || d.Type == "FS" || d.Type == "FR")
                        .Sum(d => d.TotalFinal)));

        var paymentsQuery = _database.Payments!
            .Where(p => p.Document != null && p.Receipt!.Status != "A")
            .Where(p => p.Receipt!.CreatedAt >= periodStart && p.Receipt.CreatedAt <= periodEnd);
        if (customerId is { } paymentCustomerId)
        {
            paymentsQuery = paymentsQuery.Where(p => p.Document!.CustomerId == paymentCustomerId);
        }

        var paymentRows = await paymentsQuery
            .Select(p => new { CustomerId = p.Document!.CustomerId, p.CreditAmount, p.DebitAmount })
            .ToListAsync(ct);

        var paymentByCustomer = paymentRows
            .GroupBy(p => p.CustomerId)
            .ToDictionary(
                g => g.Key,
                g => (Credit: g.Sum(p => p.CreditAmount), Debit: g.Sum(p => p.DebitAmount)));

        var customersQuery = _database.Customers!
            .Where(c => c.Supplier == false && c.CreatedAt <= periodEnd);
        if (customerId is { } filterCustomerId)
        {
            customersQuery = customersQuery.Where(c => c.Id == filterCustomerId);
        }

        var customers = await customersQuery
            .OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.FiscalNumber })
            .ToListAsync(ct);

        var lifetimeBalances = await _balanceService.GetLifetimeBalancesAsync(customers.Select(c => c.Id), ct);
        var rows = new List<CustomerCurrentAccountTotalRow>(customers.Count);
        foreach (var customer in customers)
        {
            documentByCustomer.TryGetValue(customer.Id, out var document);
            paymentByCustomer.TryGetValue(customer.Id, out var payment);
            var debit = document.Debit + payment.Debit;
            var credit = document.Credit + payment.Credit;
            rows.Add(new CustomerCurrentAccountTotalRow
            {
                FiscalNumber = customer.FiscalNumber ?? string.Empty,
                Name = customer.Name,
                TotalDebit = debit,
                TotalCredit = credit,
                PeriodBalance = debit - credit,
                LifetimeBalance = lifetimeBalances.GetValueOrDefault(customer.Id)
            });
        }

        return new CustomersCurrentAccountSummaryReportData
        {
            Company = await _companyInfoService.GetCompanyInformationAsync(ct),
            StartDate = DateOnly.FromDateTime(periodStart),
            EndDate = DateOnly.FromDateTime(filter.End),
            Rows = rows
        };
    }

    private sealed class EmptyCompany : ICompanyInformationService
    {
        public static readonly EmptyCompany Instance = new();

        public Task<CompanyInformation> GetCompanyInformationAsync(CancellationToken ct = default) =>
            Task.FromResult(new CompanyInformation());
    }
}
