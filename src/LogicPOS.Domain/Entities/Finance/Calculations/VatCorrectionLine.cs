namespace LogicPOS.Domain.Entities.Finance.Calculations;

/// <summary>One invoiced line and the VAT rate it should have had. Both applications build their notes from this.</summary>
public sealed class VatCorrectionLine
{
    public VatCorrectionLine(
        Guid articleId,
        string code,
        string designation,
        decimal taxableBase,
        decimal chargedVat,
        decimal chargedRate,
        Guid chargedRateId)
    {
        ArticleId = articleId;
        Code = code;
        Designation = designation;
        TaxableBase = taxableBase;
        ChargedVat = chargedVat;
        ChargedRate = chargedRate;
        ChargedRateId = chargedRateId;
        CorrectRate = chargedRate;
        CorrectRateId = chargedRateId;
    }

    public Guid ArticleId { get; }
    public string Code { get; }
    public string Designation { get; }
    public decimal TaxableBase { get; }
    public decimal ChargedVat { get; }
    public decimal ChargedRate { get; }
    public Guid ChargedRateId { get; }
    public decimal CorrectRate { get; private set; }
    public Guid CorrectRateId { get; private set; }

    /// <summary>Positive: VAT still owed (debit note). Negative: VAT charged in excess (credit note).</summary>
    public decimal Correction => CorrectRate == ChargedRate
        ? 0m
        : VatOnlyNote.Correction(TaxableBase, ChargedVat, CorrectRate);

    public decimal DeclaredRate => VatOnlyNote.DeclaredRate(ChargedRate, CorrectRate);

    public Guid DeclaredRateId => CorrectRate > 0 ? CorrectRateId : ChargedRateId;

    /// <summary>The sale should have had no VAT, so the note has to state the legal reason.</summary>
    public bool NeedsExemptionReason => Correction != 0 && CorrectRate == 0;

    public void Correct(Guid rateId, decimal rate)
    {
        CorrectRateId = rateId;
        CorrectRate = rate;
    }

    /// <summary>True when the line belongs on the other kind of note.</summary>
    public bool OpposesDocumentType(string? documentType)
        => documentType == "NC" ? Correction > 0 : Correction < 0;
}
