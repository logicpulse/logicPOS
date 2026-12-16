namespace LogicPOS.Shared.Features.Finance.Saft.Entities;

public record SaftDocumentLine {
    public SaftOrderReference? OrderReference { get; set; }
    public string ProductCode { get; init; } = null!;
    public string ProductDescription { get; init; } = null!;
    public decimal Quantity { get; init; } 
    public string UnitOfMeasure { get; init; } = null!;
    public decimal UnitPrice =>
        Math.Max(
            0,
            Math.Round(
                Price - TotalDiscount / (Quantity == 0 ? 1 : Quantity),
                6,
                MidpointRounding.AwayFromZero));
    public SaftDocumentLineReference? Reference { get; set; }
    public string Description { get; init; } = null!;
    public decimal Amount => TotalNet;
    public SaftTax Tax { get; init; } = null!;
    public string? TaxExemptionReason { get; init; } 
    public string? TaxExemptionCode { get; init; }
    public decimal SettlementAmount { get; init; } 
    /// <summary>Unit taxable base of a line that corrects only VAT. Such a line has no price and no amount.</summary>
    public decimal? TaxBase { get; init; }
    public decimal TaxPayable => TaxBase.HasValue ? TotalTax : Amount * (Tax.Percentage / 100);
    public decimal Price { get; init; }
    public decimal TotalDiscount { get; init; }
    public decimal TotalNet { get; init; }
    public decimal TotalTax { get; init; }
}