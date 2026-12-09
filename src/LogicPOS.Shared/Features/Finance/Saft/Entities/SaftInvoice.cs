using LogicPOS.Shared.Extensions;

namespace LogicPOS.Shared.Features.Finance.Saft.Entities;

public record SaftInvoice : SaftDocument
{
    public decimal TotalDelivery { get; set; }
    public decimal TotalChange { get; set; }
    public decimal SettlementAmount { get; set; }
    // Required like the document totals: written after GrossTotal when there is withholding.
    public required decimal WithholdingTaxAmount { get; set; }
    
    public IEnumerable<SaftPaymentMechanism>? PaymentMechanisms { get; set; }

}