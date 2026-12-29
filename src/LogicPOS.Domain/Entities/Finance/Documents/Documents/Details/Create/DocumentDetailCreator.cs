using LogicPOS.Domain.Entities.Common.Utilities;
using LogicPOS.Domain.Entities.Dtos;
using LogicPOS.Domain.Entities.Finance.Calculations;
using LogicPOS.Domain.Entities.Finance.Documents.Details.Common;
using LogicPOS.Domain.Results;
using LogicPOS.Domain.ValueObjects;

namespace LogicPOS.Domain.Entities.Utilities;

internal class DocumentDetailCreator : EntityCreator<DocumentDetail>
{
    private readonly CreateDocumentDetailDto _dto;
    private readonly DocumentDetailReferences _references;
    private ArticleDetail? _article;
    private VatRate? _vatRate;
    private VatExemptionReason? _vatExemptionReason;
    private decimal _unitPrice;
    public DocumentDetailCreator(CreateDocumentDetailDto dto,
                                 DocumentDetailReferences references) : base(new())
    {
        _dto = dto;
        _references = references;
    }

    protected override async Task AssignDataAsync(CancellationToken ct = default)
    {
        _article = await ResolveArticleAsync(ct);
        _entity.Order = _article.Order;
        _entity.Code = _article.Code;
        _entity.Designation = _article.Designation;
        _entity.Unit = _article.Unit;
        _entity.Quantity = _dto.Quantity;
        _entity.ArticleId = _dto.ArticleId;
        _vatRate = await GetVatRateAsync(ct);
        var catalogPriceIncludesVat = _dto.PriceIncludesVat || _article.PriceWithVat;
        _unitPrice = ResolveUnitPrice(catalogPriceIncludesVat);
        _entity.Price = _unitPrice;

        _entity.Tax = new DocumentDetailTax
        {
            TaxId = _vatRate.Id,
            Designation = _vatRate.Designation,
            Percentage = _vatRate.Value,
            Code = _vatRate.TaxCode,
            Type = _vatRate.TaxType,
            CountryRegion = _vatRate.CountryRegion,
            Description = _vatRate.Description
        };

        _vatExemptionReason = await GetExemptionReasonAsync(ct);

        if (_vatExemptionReason != null)
        {
            _entity.VatExemptionReason = _vatExemptionReason.Designation;
            _entity.VatExemptionCode = _vatExemptionReason.Code;
        }
        _entity.VatExemptionReason = _vatExemptionReason?.Designation;
        _entity.VatExemptionCode = _vatExemptionReason?.Acronym;
        _entity.PriceType = _dto.PriceType;
        // Clients send an empty string when nothing was typed; that also falls back to the article notes.
        _entity.Notes = string.IsNullOrWhiteSpace(_dto.Notes) ? _article.Notes : _dto.Notes;

        if (_dto.VatOnlyAmount is { } vatAmount)
        {
            AssignVatOnlyTotals(vatAmount);
            return;
        }

        _entity.Discount = _dto.Discount;

        var totals = DocumentLineCalculator.Calculate(_unitPrice,
            _dto.Quantity,
            _dto.Discount,
            _vatRate.Value,
            _dto.UseAgtRounding);
        _entity.TotalNet = totals.TotalNet;
        _entity.TotalDiscount = totals.TotalDiscount;
        _entity.TotalTax = totals.TotalTax;
        _entity.TotalFinal = totals.TotalFinal;
        _entity.SerialNumber = _dto.SerialNumber;
    }

    private void AssignVatOnlyTotals(decimal vatAmount)
    {
        var vat = vatAmount.Round();
        _entity.Quantity = VatOnlyNote.StoredQuantity;
        _entity.Price = 0m;
        _entity.Discount = 0m;
        // A rate above zero never carries an exemption; the reason for the correction goes in the notes.
        _entity.VatExemptionReason = null;
        _entity.VatExemptionCode = null;
        _entity.TaxBase = _vatRate!.Value > 0 ? VatOnlyNote.TaxBase(vat, _vatRate.Value) : 0m;
        _entity.TotalNet = 0m;
        _entity.TotalDiscount = 0m;
        _entity.TotalTax = vat;
        _entity.TotalFinal = vat;
    }

    private async Task<ArticleDetail> ResolveArticleAsync(CancellationToken ct)
    {
        if (_references.Lookup?.Articles.TryGetValue(_dto.ArticleId, out var article) == true)
        {
            return article;
        }

        return await _references.ArticleRepository.GetArticleDetailAsync(_dto.ArticleId, ct);
    }

    private async Task<VatRate> GetVatRateAsync(CancellationToken ct)
    {
        Guid vatRateId = _dto.VatRateId ?? _article!.VatRateId;
        if (_references.Lookup?.VatRates.TryGetValue(vatRateId, out var vatRate) == true)
        {
            return vatRate;
        }

        return (await _references.VatRateRepository.GetByIdAsync(vatRateId, ct))!;
    }

    private async Task<VatExemptionReason?> GetExemptionReasonAsync(CancellationToken ct)
    {
        Guid? exemptionId = null;
        if (_dto.VatExemptionId.HasValue)
        {
            exemptionId = _dto.VatExemptionId.Value;
        }
        else if (_vatRate!.Value == 0 && _article!.VatExemptionReasonId.HasValue)
        {
            exemptionId = _article.VatExemptionReasonId.Value;
        }

        if (!exemptionId.HasValue)
        {
            return null;
        }

        if (_references.Lookup?.Exemptions.TryGetValue(exemptionId.Value, out var exemption) == true)
        {
            return exemption;
        }

        return await _references.VatExemptionRepository.GetByIdAsync(exemptionId.Value, ct);
    }

    private decimal ResolveUnitPrice(bool catalogPriceIncludesVat)
    {
        if (_dto.Price != null)
        {
            return DocumentLineCalculator.ToNetUnitPrice(_dto.Price.Value, _vatRate!.Value, _dto.PriceIncludesVat);
        }

        var catalogPrice = _dto.PriceType == null
            ? _article!.Price1
            : _article!.GetPriceByType(_dto.PriceType.Value);

        return DocumentLineCalculator.ToNetUnitPrice(catalogPrice, _vatRate!.Value, catalogPriceIncludesVat);
    }

    protected override Task<Result> CheckForConflictsAsync(CancellationToken ct = default)
    {
        return Task.FromResult(_dto.VatOnlyAmount.HasValue && _vatRate!.Value <= 0
            ? Result.InvalidOperation("A correção só de IVA exige uma taxa superior a zero.")
            : Result.Success());
    }

    protected override async Task<Result> CheckForExistenceAsync(CancellationToken ct = default)
    {
        if (!await _references.ArticleExistsAsync(_dto.ArticleId, ct))
        {
            return Result.NotFound(nameof(Article), _dto.ArticleId.ToString());
        }

        if (_dto.VatExemptionId.HasValue && !await _references.VatExemptionExistsAsync(_dto.VatExemptionId.Value, ct))
        {
            return Result.NotFound(nameof(VatExemptionReason), _dto.VatExemptionId.ToString());
        }

        if (_dto.VatRateId.HasValue && !await _references.VatRateExistsAsync(_dto.VatRateId.Value, ct))
        {
            return Result.NotFound(nameof(VatRate), _dto.VatRateId.ToString());
        }

        return Result.Success();
    }
}
