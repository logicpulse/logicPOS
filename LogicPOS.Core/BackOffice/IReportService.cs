using LogicPOS.Application.Features.Reports.Customers.CurrentAccount;
using LogicPOS.Application.Features.Reports.Export;

namespace LogicPOS.Core.BackOffice;

public sealed class ReportDefinition
{
    public required string Key { get; init; }

    /// <summary>Resource key for <see cref="Name"/> when the menu title is localized. Null keeps <see cref="Name"/> as stored.</summary>
    public string? NameResourceKey { get; init; }

    private readonly string _name = "";

    public required string Name
    {
        get => string.IsNullOrWhiteSpace(NameResourceKey)
            ? _name
            : CurrentAccountReportNames.Get(NameResourceKey);
        init => _name = value;
    }

    public required string Group { get; init; }

    /// <summary>BackOffice Menu SVG path relative to Assets/Images/BackOffice/ (e.g. Menu/menu_….svg).</summary>
    public string? Icon { get; init; }

    public bool Dated { get; init; } = true;

    public ReportFilterProfile FilterProfile { get; init; } = ReportFilterProfile.DateRangeOnly;

    public string? Endpoint { get; init; }

    public bool ShowDates =>
        Dated && FilterProfile is not (
            ReportFilterProfile.None
            or ReportFilterProfile.StockArticle
            or ReportFilterProfile.StockSupplier
            or ReportFilterProfile.StockArticleGain);

    public bool ShowDocumentType =>
        FilterProfile is ReportFilterProfile.DateRangeDocTerminal
            or ReportFilterProfile.DateRangeCommissions;

    public bool ShowTerminal =>
        FilterProfile is ReportFilterProfile.DateRangeDocTerminal
            or ReportFilterProfile.DateRangeAudit
            or ReportFilterProfile.DateRangeCommissions;

    public bool ShowVat => FilterProfile is ReportFilterProfile.DateRangeVat;

    public bool ShowCustomer =>
        FilterProfile is ReportFilterProfile.DateRangeCustomerOptional
            or ReportFilterProfile.DateRangeCustomerReceiptOptions
            or ReportFilterProfile.DateRangeCustomerRequired
            or ReportFilterProfile.StockSupplier
            or ReportFilterProfile.StockMovements
            or ReportFilterProfile.StockArticleGain;

    /// <summary>Shows the «include invoice-receipts» and «include cancelled» check boxes.</summary>
    public bool ShowReceiptOptions => FilterProfile is ReportFilterProfile.DateRangeCustomerReceiptOptions;

    public bool NeedsCustomer => FilterProfile is ReportFilterProfile.DateRangeCustomerRequired;

    public bool CustomerIsSupplier => FilterProfile is ReportFilterProfile.StockSupplier;

    public bool ShowArticle =>
        FilterProfile is ReportFilterProfile.StockWarehouse
            or ReportFilterProfile.StockArticle
            or ReportFilterProfile.SubfamilyDetailed
            or ReportFilterProfile.StockMovements
            or ReportFilterProfile.StockArticleGain;

    public bool NeedsArticle => false;

    public bool ShowWarehouse => FilterProfile is ReportFilterProfile.StockWarehouse;

    public bool ShowFamily => FilterProfile is ReportFilterProfile.SubfamilyDetailed;

    public bool ShowSubfamily => FilterProfile is ReportFilterProfile.SubfamilyDetailed;

    public bool ShowSerial => FilterProfile is ReportFilterProfile.StockWarehouse;

    public bool ShowDocumentNumber => FilterProfile is ReportFilterProfile.StockSupplier;

    /// <summary>True when the report needs a filter dialog before generate.</summary>
    public bool HasFilters =>
        ShowDates
        || ShowDocumentType
        || ShowTerminal
        || ShowVat
        || ShowCustomer
        || ShowReceiptOptions
        || ShowArticle
        || ShowWarehouse
        || ShowFamily
        || ShowSubfamily
        || ShowSerial
        || ShowDocumentNumber;
}

public interface IReportService
{
    IReadOnlyList<ReportDefinition> Catalog { get; }

    Task<ListingSaveResult> GenerateAsync(
        string key,
        ReportFilterRequest filters,
        CancellationToken cancellationToken = default,
        ReportExportFormat format = ReportExportFormat.Pdf);
}

/// <summary>Extra export formats offered by whoever opened the preview. The viewer does not decide which documents qualify.</summary>
public sealed class ReportPreviewExports
{
    public ReportPreviewExports(
        Func<CancellationToken, Task<byte[]?>> excel,
        Func<CancellationToken, Task<byte[]?>>? csv = null)
    {
        Excel = excel;
        Csv = csv;
    }

    public Func<CancellationToken, Task<byte[]?>> Excel { get; }

    public Func<CancellationToken, Task<byte[]?>>? Csv { get; }
}
