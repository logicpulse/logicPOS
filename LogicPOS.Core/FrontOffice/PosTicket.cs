using LogicPOS.Domain.Entities.Finance.Calculations;

namespace LogicPOS.Core.FrontOffice;

public sealed class PosTicketLine
{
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
        NetUnitPrice = DocumentLineCalculator.ToNetUnitPrice(ShelfUnitPrice, VatPercentage, PriceIncludesVat);
        ClassAcronym = article.ClassAcronym;
    }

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

    public decimal NetUnitPrice { get; set; }

    public decimal DisplayUnitPrice => PriceIncludesVat
        ? ShelfUnitPrice
        : NetUnitPrice;

    public decimal TotalNet => LineTotals().TotalNet;

    public decimal Total => LineTotals().TotalFinal.Round();

    public void SetDisplayPrice(decimal price)
    {
        ShelfUnitPrice = price;
        NetUnitPrice = DocumentLineCalculator.ToNetUnitPrice(price, VatPercentage, PriceIncludesVat);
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
            Quantity = stored.Quantity,
            NetUnitPrice = stored.NetUnitPrice
        };
        if (stored.Discount is decimal discount)
        {
            line.Discount = discount;
        }

        // The order only keeps the net price. One that is not the catalog's was changed in the sale,
        // and it is the price with VAT that the screen shows and the document bills.
        if (line.PriceIncludesVat
            && decimal.Round(ToNetUnitPrice(line.ShelfUnitPrice, line.VatPercentage, true), 4) != decimal.Round(stored.NetUnitPrice, 4))
        {
            line.ShelfUnitPrice = decimal.Round(stored.NetUnitPrice * (1 + line.VatPercentage / 100m), 4);
        }

        return line;
    }

    public static decimal ToNetUnitPrice(decimal price, decimal vatPercentage, bool priceIncludesVat)
        => DocumentLineCalculator.ToNetUnitPrice(price, vatPercentage, priceIncludesVat);

    private DocumentLineTotals LineTotals()
        => DocumentLineCalculator.Calculate(NetUnitPrice, Quantity, Discount, VatPercentage, useAgtRounding: false);
}

public sealed class PosTicket
{
    private readonly List<PosTicketLine> _lines = new();

    public IReadOnlyList<PosTicketLine> Lines => _lines;

    public int SelectedIndex { get; private set; } = -1;

    public PosTicketLine? Selected => SelectedIndex >= 0 && SelectedIndex < _lines.Count ? _lines[SelectedIndex] : null;

    public decimal Total => _lines.Sum(line => line.Total);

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
