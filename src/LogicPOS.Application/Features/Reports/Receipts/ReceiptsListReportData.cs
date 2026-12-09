using LogicPOS.Application.Features.Reports.Common;

namespace LogicPOS.Application.Features.Reports.Receipts;

public record ReceiptsListReportData : ReportData
{
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }

    /// <summary>Name of the customer the report was filtered by; null means all customers.</summary>
    public string? CustomerName { get; set; }

    /// <summary>True when simplified invoices and invoice-receipts were included in the listing.</summary>
    public bool IncludeInvoiceReceipts { get; set; }

    /// <summary>True when cancelled documents were included in the listing (never added to the total).</summary>
    public bool IncludeCancelled { get; set; }

    public IReadOnlyList<ReceiptsListRow> Rows { get; set; } = [];

    /// <summary>Sum of the listed amounts (each rounded to 2 decimals as printed), cancelled rows excluded.</summary>
    public decimal TotalAmount { get; set; }
}

public record ReceiptsListRow
{
    public DateOnly Date { get; set; }

    /// <summary>Document type of the row: RC (receipt), FS (simplified invoice) or FR (invoice-receipt).</summary>
    public string Type { get; set; } = string.Empty;

    public string Number { get; set; } = string.Empty;

    /// <summary>Customer of the first settled document of the receipt.</summary>
    public string CustomerName { get; set; } = string.Empty;
    public string FiscalNumber { get; set; } = string.Empty;

    /// <summary>Numbers of the documents settled by the receipt, listed once each.</summary>
    public IReadOnlyList<string> SettledDocuments { get; set; } = [];

    public string PaymentMethod { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public bool IsCancelled { get; set; }
}
