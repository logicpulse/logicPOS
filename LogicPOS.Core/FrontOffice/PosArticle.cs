namespace LogicPOS.Core.FrontOffice;

public sealed class PosArticle
{
    public PosArticle(
        Guid id,
        Guid subfamilyId,
        string text,
        string designation,
        string code,
        string? barcode,
        bool favorite,
        decimal catalogPrice,
        bool priceIncludesVat,
        decimal vatPercentage,
        decimal defaultQuantity,
        decimal discount,
        Guid vatRateId,
        string? imageBase64 = null,
        bool pvpVariable = false,
        Guid? vatExemptionReasonId = null,
        string classAcronym = ProductsClassAcronym,
        string? notes = null)
    {
        Id = id;
        SubfamilyId = subfamilyId;
        Text = text;
        Designation = designation;
        Code = code;
        Barcode = barcode;
        Favorite = favorite;
        CatalogPrice = catalogPrice;
        PriceIncludesVat = priceIncludesVat;
        VatPercentage = vatPercentage;
        DefaultQuantity = defaultQuantity;
        Discount = discount;
        VatRateId = vatRateId;
        ImageBase64 = imageBase64;
        PvpVariable = pvpVariable;
        VatExemptionReasonId = vatExemptionReasonId;
        ClassAcronym = classAcronym;
        Notes = notes;
    }

    public const string ProductsClassAcronym = "P";

    public Guid Id { get; }

    public Guid SubfamilyId { get; }

    public string Text { get; }

    public string Designation { get; }

    public string Code { get; }

    public string? Barcode { get; }

    public bool Favorite { get; }

    public decimal CatalogPrice { get; }

    public bool PriceIncludesVat { get; }

    public decimal VatPercentage { get; }

    public decimal DefaultQuantity { get; }

    public decimal Discount { get; }

    public Guid VatRateId { get; }

    /// <summary>Optional button image from seed/DB (base64, no data: prefix).</summary>
    public string? ImageBase64 { get; }

    /// <summary>GTK <c>PVPVariable</c>: always ask for the unit price when selling.</summary>
    public bool PvpVariable { get; }

    /// <summary>Default VAT exemption reason when the article VAT rate is 0%.</summary>
    public Guid? VatExemptionReasonId { get; }

    public string ClassAcronym { get; }

    /// <summary>Notes of the article record, printed on document lines without notes of their own.</summary>
    public string? Notes { get; }

    public decimal QuantityStep => DefaultQuantity > 0 ? DefaultQuantity : 1m;

    /// <summary>GTK TicketList: price pad when catalog price is zero/empty or PVP is variable.</summary>
    public bool RequiresPriceEntry => CatalogPrice <= 0m || PvpVariable;
}
