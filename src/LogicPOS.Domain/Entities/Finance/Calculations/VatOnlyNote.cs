namespace LogicPOS.Domain.Entities.Finance.Calculations;

/// <summary>
/// Credit and debit notes that correct only the VAT of an invoice (wrong rate, VAT charged instead of
/// reverse charge, undue exemption). The line carries no price: the corrected VAT is stored together with the
/// taxable base it derives from, which never adds to the net total (SAF-T PT field TaxBase).
/// </summary>
public static class VatOnlyNote
{
    /// <summary>
    /// Stored quantity. No goods move, so stock, quantity ceilings and sales reports must not count the line.
    /// </summary>
    public const decimal StoredQuantity = 0m;

    /// <summary>Quantity written to SAF-T and paper, where Quantity x TaxBase x rate must give the VAT.</summary>
    public const decimal DeclaredQuantity = 1m;

    public static bool AppliesTo(string? documentType) => documentType is "NC" or "ND";

    public static decimal TaxBase(decimal vatAmount, decimal vatPercentage)
    {
        if (vatPercentage <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(vatPercentage), "A VAT-only line needs a rate above zero.");
        }

        return (vatAmount * 100m / vatPercentage).ToStoredPrecision();
    }

    /// <summary>
    /// VAT to correct on an invoiced line. Positive: VAT still owed (debit note). Negative: VAT charged in
    /// excess (credit note).
    /// </summary>
    public static decimal Correction(decimal taxableBase, decimal chargedVat, decimal correctPercentage)
        => (taxableBase * correctPercentage / 100m).Round() - chargedVat.Round();

    /// <summary>
    /// Rate declared on the line: the correct one, or the charged one when the sale bears no VAT at all.
    /// </summary>
    public static decimal DeclaredRate(decimal chargedPercentage, decimal correctPercentage)
        => correctPercentage > 0 ? correctPercentage : chargedPercentage;
}
