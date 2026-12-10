using LogicPOS.Application.Features.Reports.Common;

namespace LogicPOS.Application.Features.Reports.Customers.CurrentAccount;

public record CustomersCurrentAccountSummaryReportData : ReportData
{
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public IReadOnlyList<CustomerCurrentAccountTotalRow> Rows { get; set; } = [];
}

public record CustomerCurrentAccountTotalRow
{
    public string FiscalNumber { get; set; } = null!;
    public string Name { get; set; } = null!;
    /// <summary>Debit in the period: invoices (FT), debit notes (ND), receipt debit lines, and FS/FR totals when included.</summary>
    public decimal TotalDebit { get; set; }
    /// <summary>Credit in the period: credit notes (NC), receipt credit lines, and FS/FR totals when included.</summary>
    public decimal TotalCredit { get; set; }
    /// <summary>Period balance = debit − credit. Positive means the customer owes the company.</summary>
    public decimal PeriodBalance { get; set; }
    /// <summary>Open balance (sum of unpaid FT/ND). Keeps the legacy sign: credit − debit.</summary>
    public decimal LifetimeBalance { get; set; }
}
