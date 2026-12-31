using LogicPOS.Domain.Entities.Finance.Calculations;

namespace LogicPOS.Core.FrontOffice;

public sealed class PosTicketLine
{
    /// <summary>The order keeps six decimals and each database may cut the last one its own way.</summary>
    private const decimal StoredPriceTolerance = 0.000001m;

    private decimal? _orderNetUnitPrice;
    private decimal _netUnitPrice;

    public PosTicketLine(PosArticle article)
    {
        ArticleId = article.Id;
        Code = article.Code;
        Designation = article.Designation;
        PriceIncludesVat = article.PriceIncludesVat;
        VatPercentage = article.VatPercentage;
        QuantityStep = article.QuantityStep;
        Discount = article.Discount;
        VatRateId = article.VatRateId;
        Quantity = article.QuantityStep;
        ShelfUnitPrice = article.PriceIncludesVat ? article.CatalogPrice : ToNetUnitPrice(article.CatalogPrice, article.VatPercentage, false);
        _netUnitPrice = DocumentLineCalculator.ToNetUnitPrice(ShelfUnitPrice, VatPercentage, PriceIncludesVat);
        ClassAcronym = article.ClassAcronym;
    }

    /// <summary>The line of the saved order it was read from, or null when it is new or that is not known.</summary>
    public Guid? OrderLineId { get; private init; }

    public Guid ArticleId { get; }

    public string Code { get; }

    public string ClassAcronym { get; }

    public string Designation { get; }

    public bool PriceIncludesVat { get; }

    public decimal VatPercentage { get; }

    public decimal QuantityStep { get; }

    public decimal Discount { get; set; }

    public Guid VatRateId { get; }

    public decimal Quantity { get; set; }

    public decimal ShelfUnitPrice { get; private set; }

    /// <summary>The price with VAT follows it, because that is the price the document bills.</summary>
    public decimal NetUnitPrice
    {
        get => _netUnitPrice;
        set
        {
            _netUnitPrice = value;
            if (PriceIncludesVat == false || IsNetOf(ShelfUnitPrice, value, VatPercentage) == false)
            {
                ShelfUnitPrice = PriceIncludesVat ? ToShelfUnitPrice(value, VatPercentage) : value;
            }
        }
    }

    /// <summary>The net price the saved order has for this line. The order is asked for it when the line changes there.</summary>
    public decimal OrderNetUnitPrice => _orderNetUnitPrice ?? NetUnitPrice;

    /// <summary>A net price of this line at the VAT rate the saved order has, which the article may no longer have.</summary>
    public decimal ToOrderNetUnitPrice(decimal netUnitPrice)
        => netUnitPrice == NetUnitPrice || NetUnitPrice == 0m
            ? OrderNetUnitPrice
            : (netUnitPrice * OrderNetUnitPrice / NetUnitPrice).ToStoredPrecision();

    public decimal DisplayUnitPrice => PriceIncludesVat
        ? ShelfUnitPrice
        : NetUnitPrice;

    public decimal TotalNet => Totals().TotalNet;

    /// <summary>What the line shows. Adding these can be cents away from the document: use <see cref="PosBillTotal"/>.</summary>
    public decimal Total => Totals().TotalFinal.Round();

    /// <summary>The totals of this line in the document, which adds them before rounding.</summary>
    public DocumentLineTotals Totals(decimal documentDiscount = 0m)
        => DocumentLineCalculator.CalculateLine(
            DisplayUnitPrice, PriceIncludesVat, Quantity, Discount, documentDiscount, VatPercentage, useAgtRounding: false);

    public void SetDisplayPrice(decimal price)
    {
        ShelfUnitPrice = price;
        _netUnitPrice = DocumentLineCalculator.ToNetUnitPrice(price, VatPercentage, PriceIncludesVat);
    }

    public PosTicketLine WithQuantity(decimal quantity)
    {
        var copy = (PosTicketLine)MemberwiseClone();
        copy.Quantity = quantity;
        return copy;
    }

    /// <summary>Rebuilds a saved order line; <paramref name="article"/> is null when it left the catalog.</summary>
    public static PosTicketLine FromStored(PosStoredLine stored, PosArticle? article)
    {
        article ??= new PosArticle(
            stored.ArticleId,
            Guid.Empty,
            stored.Designation ?? "Artigo",
            stored.Designation ?? "Artigo",
            stored.Code ?? string.Empty,
            null,
            favorite: false,
            catalogPrice: stored.NetUnitPrice,
            priceIncludesVat: false,
            vatPercentage: stored.VatPercentage ?? 0m,
            defaultQuantity: 1m,
            discount: stored.Discount ?? 0m,
            vatRateId: Guid.Empty);

        var line = new PosTicketLine(article)
        {
            OrderLineId = stored.OrderLineId,
            Quantity = stored.Quantity,
            NetUnitPrice = stored.NetUnitPrice,
            _orderNetUnitPrice = stored.NetUnitPrice
        };
        if (stored.Discount is decimal discount)
        {
            line.Discount = discount;
        }

        // The order only keeps the net price, at the rate the article had when it was sold. What the customer was
        // told is the price with VAT, and the document bills it at the rate the article has now.
        if (line.PriceIncludesVat && stored.VatPercentage is decimal soldVat && soldVat != line.VatPercentage)
        {
            line.SetDisplayPrice(ToShelfUnitPrice(stored.NetUnitPrice, soldVat));
        }

        return line;
    }

    public static decimal ToNetUnitPrice(decimal price, decimal vatPercentage, bool priceIncludesVat)
        => DocumentLineCalculator.ToNetUnitPrice(price, vatPercentage, priceIncludesVat);

    /// <summary>The price with VAT, with the fewest decimals that still give the net price.</summary>
    private static decimal ToShelfUnitPrice(decimal netUnitPrice, decimal vatPercentage)
    {
        var price = netUnitPrice * (1 + vatPercentage / 100m);
        for (var decimals = 2; decimals < RoundingExtension.StoredDecimals; decimals++)
        {
            var rounded = decimal.Round(price, decimals, MidpointRounding.AwayFromZero);
            if (IsNetOf(rounded, netUnitPrice, vatPercentage))
            {
                return rounded;
            }
        }

        return price.ToStoredPrecision();
    }

    private static bool IsNetOf(decimal shelfUnitPrice, decimal netUnitPrice, decimal vatPercentage)
        => Math.Abs(ToNetUnitPrice(shelfUnitPrice, vatPercentage, true).ToStoredPrecision() - netUnitPrice) <= StoredPriceTolerance;
}

public sealed class PosTicket
{
    private readonly List<PosTicketLine> _lines = new();

    public IReadOnlyList<PosTicketLine> Lines => _lines;

    public int SelectedIndex { get; private set; } = -1;

    public PosTicketLine? Selected => SelectedIndex >= 0 && SelectedIndex < _lines.Count ? _lines[SelectedIndex] : null;

    public decimal Total => PosBillTotal.Of(_lines);

    public bool HasLines => _lines.Count > 0;

    public void Add(PosArticle article, decimal? displayUnitPrice = null)
    {
        var line = new PosTicketLine(article);
        if (displayUnitPrice is decimal price)
        {
            line.SetDisplayPrice(price);
        }

        var existing = _lines.FindIndex(item =>
            item.ArticleId == article.Id && item.NetUnitPrice == line.NetUnitPrice);
        if (existing >= 0)
        {
            _lines[existing].Quantity += article.QuantityStep;
            SelectedIndex = existing;
            return;
        }

        _lines.Add(line);
        SelectedIndex = _lines.Count - 1;
    }

    public void Select(int index)
    {
        if (index < 0 || index >= _lines.Count)
        {
            return;
        }

        SelectedIndex = index;
    }

    public void SelectPrevious()
    {
        if (SelectedIndex > 0)
        {
            SelectedIndex--;
        }
    }

    public void SelectNext()
    {
        if (SelectedIndex >= 0 && SelectedIndex < _lines.Count - 1)
        {
            SelectedIndex++;
        }
    }

    public void IncreaseSelected()
    {
        var line = Selected;
        if (line is null)
        {
            return;
        }

        line.Quantity += line.QuantityStep;
    }

    public void DecreaseSelected()
    {
        var line = Selected;
        if (line is null)
        {
            return;
        }

        line.Quantity -= line.QuantityStep;
        if (line.Quantity <= 0)
        {
            RemoveAt(SelectedIndex);
        }
    }

    public void SetSelectedQuantity(decimal quantity)
    {
        var line = Selected;
        if (line is null || quantity <= 0)
        {
            return;
        }

        line.Quantity = quantity;
    }

    public void SetSelectedDisplayPrice(decimal price)
    {
        Selected?.SetDisplayPrice(price);
    }

    public void SetSelectedDiscount(decimal discount)
    {
        var line = Selected;
        if (line is null || discount < 0m)
        {
            return;
        }

        line.Discount = discount;
    }

    public void Clear()
    {
        _lines.Clear();
        SelectedIndex = -1;
    }

    public void Load(IReadOnlyList<PosTicketLine> lines)
    {
        _lines.Clear();
        _lines.AddRange(lines);
        SelectedIndex = _lines.Count == 0 ? -1 : 0;
    }

    public void RemoveIndexes(IReadOnlyList<int> indexes)
    {
        foreach (var index in indexes.Distinct().OrderByDescending(index => index))
        {
            RemoveAt(index);
        }
    }

    private void RemoveAt(int index)
    {
        if (index < 0 || index >= _lines.Count)
        {
            return;
        }

        _lines.RemoveAt(index);
        if (_lines.Count == 0)
        {
            SelectedIndex = -1;
            return;
        }

        SelectedIndex = Math.Min(index, _lines.Count - 1);
    }
}
