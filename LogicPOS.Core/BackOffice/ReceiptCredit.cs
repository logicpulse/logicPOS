using LogicPOS.Domain.Entities;
using LogicPOS.Domain.Entities.Finance.Calculations;

namespace LogicPOS.Core.BackOffice;

/// <summary>Amount a receipt payment credits against an invoice. Never the invoice total when part was already paid.</summary>
public static class ReceiptCredit
{
    public static decimal Outstanding(decimal totalFinal, decimal alreadyPaid)
    {
        var due = (totalFinal - alreadyPaid).Round();
        return due > 0 ? due : 0m;
    }

    /// <summary>Keeps only payments that still count: those of receipts neither cancelled nor deleted.</summary>
    public static IQueryable<Payment> WhereReceiptIsActive(this IQueryable<Payment> payments)
        => payments.Where(item => item.IsDeleted == false
            && item.Receipt!.IsDeleted == false
            && item.Receipt.Status == "N");
}
