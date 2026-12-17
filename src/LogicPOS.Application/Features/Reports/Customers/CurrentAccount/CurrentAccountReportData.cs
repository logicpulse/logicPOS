
using LogicPOS.Application.Features.Reports.Common;

namespace LogicPOS.Application.Features.Reports.Customers.CurrentAccount;

public record CurrentAccountReportData : ReportData
{
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public Customer Customer { get; set; } = null!;

    /// <summary>True when no customer was chosen: every movement is listed and names its customer.</summary>
    public bool ListsAllCustomers { get; set; }

    public decimal PeriodTotalBalance { get; set; }
    public decimal PeriodTotalCredit { get; set; }
    public decimal PeriodTotalDebit { get; set; }

    /// <summary>Debit minus credit of movements dated before the period. Cancelled documents never count.</summary>
    public decimal OpeningBalance { get; set; }

    /// <summary>Lifetime balance of the chosen customer, debit minus credit like the statement: positive means the customer owes.</summary>
    public decimal CustomerBalance { get; set; }
    public List<Transaction> Transactions { get; set; } = [];

    /// <summary>One block per customer. Each block has its own opening balance, movements and final balance.</summary>
    public List<CurrentAccountCustomerSection> Sections { get; set; } = [];
}

public record CurrentAccountCustomerSection
{
    public Guid CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public decimal OpeningBalance { get; set; }
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }

    /// <summary>Period balance, debit minus credit. Same figure as the summary for this customer, period and options. The opening balance is not included.</summary>
    public decimal FinalBalance { get; set; }
    public List<Transaction> Transactions { get; set; } = [];
}

public record Transaction
{
    public Guid? DocumentId { get; set; }
    public DateTime Date { get; set; }
    public string DocumentNumber { get; set; } = null!;
    public string Designation { get; set; } = null!;
    public string? References { get; set; }

    /// <summary>
    /// Numbers of the documents linked to this movement, comma separated: the origin of a credit or debit note,
    /// the notes and receipts of an invoice, or the document a receipt line pays.
    /// </summary>
    public string RelatedDocuments { get; set; } = string.Empty;
    public decimal Credit { get; set; }
    public decimal Debit { get; set; }

    /// <summary>Running period balance after this movement. Debit increases it and credit decreases it. The opening balance is separate. Cancelled lines do not change it.</summary>
    public decimal Balance { get; set; }

    /// <summary>Cancelled documents stay on the statement only when requested, and never change the balance.</summary>
    public bool IsCancelled { get; set; }
    public string DocumentType { get; set; } = null!;

    /// <summary>Customer of this movement. Printed only when the statement lists every customer.</summary>
    public Guid CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
}