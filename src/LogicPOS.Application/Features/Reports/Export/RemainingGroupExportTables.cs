using LogicPOS.Application.Features.Reports.Customers.CurrentAccount;
using LogicPOS.Globalization;
using LogicPOS.Application.Features.Reports.Articles;
using LogicPOS.Application.Features.Reports.Customers;
using LogicPOS.Application.Features.Reports.Customers.Suppliers;
using LogicPOS.Application.Features.Reports.POS.DeletedOrders;
using LogicPOS.Application.Features.Reports.POS.SalesByCommission;
using LogicPOS.Application.Features.Reports.Stocks;
using LogicPOS.Application.Features.Reports.Stocks.Movements;
using LogicPOS.Application.Features.Reports.SystemAudits;

namespace LogicPOS.Application.Features.Reports.Export;

/// <summary>Shared pieces for the spreadsheet of a report that already has a PDF table.</summary>
internal static class ReportExportLayout
{
    public static IReadOnlyList<string> DateFilter(DateOnly start, DateOnly end) =>
        [SalesByDateExportTable.FilterLine(start, end)];

    public static IReadOnlyList<string> DateFilter(DateOnly? start, DateOnly? end) =>
        start is DateOnly from && end is DateOnly to ? DateFilter(from, to) : [];

    public static IReadOnlyList<ReportCell> RecordCount(int width, int count)
    {
        var cells = Empty(width);
        cells[0] = ReportCell.Text(ReportText.Get(ResourceNames.GLOBAL_RECORD_COUNT));
        cells[^1] = ReportCell.Number(count);
        return cells;
    }

    public static IReadOnlyList<ReportCell> MoneyTotal(int width, string label, decimal value)
    {
        var cells = Empty(width);
        cells[^2] = ReportCell.Text(label);
        cells[^1] = ReportCell.Currency(value);
        return cells;
    }

    private static ReportCell[] Empty(int width)
    {
        var cells = new ReportCell[width];
        for (var index = 0; index < width; index++)
        {
            cells[index] = ReportCell.Text(string.Empty);
        }

        return cells;
    }
}

/// <summary>Flat table of «Famílias, subfamílias e artigos», same columns as each PDF article table.</summary>
public static class ArticlesExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_LIST_FAMILY_SUBFAMILY_ARTICLES);

    public static ExportableReport Create(ArticlesReportData data)
    {
        var articles = data.Articles ?? [];
        var rows = new List<IReadOnlyList<ReportCell>>();
        foreach (var family in articles.GroupBy(article => article.Family))
        {
            foreach (var subfamily in family.GroupBy(article => article.Subfamily))
            {
                foreach (var article in subfamily)
                {
                    rows.Add(
                    [
                        ReportCell.Text(article.Code),
                        ReportCell.Text(article.Designation),
                        ReportCell.Number(article.Discount),
                        ReportCell.Currency(article.Price)
                    ]);
                }
            }
        }

        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Columns =
            [
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_ARTICLE_CODE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DESIGNATION), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DISCOUNT), ReportValueKind.Number),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_PRICE), ReportValueKind.Currency)
            ],
            Rows = rows,
            Totals = [ReportExportLayout.RecordCount(4, rows.Count)]
        };
    }
}

/// <summary>Flat table of «Clientes», same columns as the PDF customer table.</summary>
public static class CustomersExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_LIST_CUSTOMERS);

    public static ExportableReport Create(CustomersReportData data)
    {
        var customers = data.Customers ?? [];
        var rows = new List<IReadOnlyList<ReportCell>>();
        foreach (var group in customers.GroupBy(customer => customer.Type))
        {
            foreach (var customer in group)
            {
                rows.Add(
                [
                    ReportCell.Text(customer.Code),
                    ReportCell.Text(customer.Name),
                    ReportCell.Number(customer.Discount),
                    ReportCell.Text(customer.Telephone ?? "N/A"),
                    ReportCell.Text(customer.FiscalNumber)
                ]);
            }
        }

        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Columns =
            [
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_ARTICLE_CODE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_NAME), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DISCOUNT), ReportValueKind.Number),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_PHONE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.REPORT_EXPORT_FISCAL_NUMBER), ReportValueKind.Text)
            ],
            Rows = rows,
            Totals = [ReportExportLayout.RecordCount(5, rows.Count)]
        };
    }
}

/// <summary>Flat table of «Fornecedores», same columns as the PDF supplier table.</summary>
public static class SuppliersExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_EXPORT_SUPPLIERS);

    public static ExportableReport Create(SuppliersReportData data)
    {
        var suppliers = data.Suppliers ?? [];
        var rows = new List<IReadOnlyList<ReportCell>>();
        foreach (var group in suppliers.GroupBy(supplier => supplier.Country).OrderBy(group => group.Key))
        {
            foreach (var supplier in group)
            {
                rows.Add(
                [
                    ReportCell.Text(supplier.Code),
                    ReportCell.Text(supplier.Name),
                    ReportCell.Number(supplier.Discount),
                    ReportCell.Text(supplier.Telephone ?? "N/A"),
                    ReportCell.Text(supplier.FiscalNumber)
                ]);
            }
        }

        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Columns =
            [
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_ARTICLE_CODE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_NAME), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DISCOUNT), ReportValueKind.Number),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_PHONE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.REPORT_EXPORT_FISCAL_NUMBER), ReportValueKind.Text)
            ],
            Rows = rows,
            Totals = [ReportExportLayout.RecordCount(5, rows.Count)]
        };
    }
}

/// <summary>Flat table of «Auditoria do sistema», same columns as the PDF audit table.</summary>
public static class SystemAuditsExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_EXPORT_SYSTEM_AUDIT);

    public static ExportableReport Create(SystemAuditsReportData data, DateOnly? start = null, DateOnly? end = null)
    {
        var audits = data.Audits ?? [];
        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = ReportExportLayout.DateFilter(start, end),
            Columns =
            [
                new ReportColumn(CurrentAccountReportNames.Date, ReportValueKind.Date),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DESCRIPTION), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_USER), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_CONFIGURATIONPLACETERMINAL), ReportValueKind.Text)
            ],
            Rows = audits.Select(audit => (IReadOnlyList<ReportCell>)
            [
                ReportCell.Date(audit.Date),
                ReportCell.Text(audit.Description),
                ReportCell.Text(audit.UserName),
                ReportCell.Text(audit.TerminalDesignation)
            ]).ToList(),
            Totals = [ReportExportLayout.RecordCount(4, audits.Count)]
        };
    }
}

/// <summary>Flat table of «Comissões», same columns and article aggregation as the PDF.</summary>
public static class SalesByCommissionExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_LIST_USER_COMMISSION);

    public static ExportableReport Create(SalesByCommissionReportData data)
    {
        var sales = data.Sales ?? [];
        var rows = new List<IReadOnlyList<ReportCell>>();
        foreach (var dateGroup in sales.GroupBy(sale => DateOnly.FromDateTime(sale.Date)))
        {
            foreach (var userGroup in dateGroup.GroupBy(sale => sale.User))
            {
                var commissionRate = userGroup.First().UserCommission;
                foreach (var articleGroup in userGroup.GroupBy(sale => sale.Article))
                {
                    var last = articleGroup.Last();
                    var commission = commissionRate == 0 ? 0m : last.Price * 100m / commissionRate;
                    rows.Add(
                    [
                        ReportCell.Text(last.ArticleCode),
                        ReportCell.Text(last.Article),
                        ReportCell.Currency(last.Price),
                        ReportCell.Number(articleGroup.Sum(sale => sale.Quantity)),
                        ReportCell.Number(articleGroup.Sum(sale => sale.Discount)),
                        ReportCell.Currency(articleGroup.Sum(sale => sale.NetTotal)),
                        ReportCell.Currency(commission)
                    ]);
                }
            }
        }

        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = ReportExportLayout.DateFilter(data.StartDate, data.EndDate),
            Columns =
            [
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_ARTICLE_CODE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DESIGNATION), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_PRICE), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_QUANTITY_ACRONYM), ReportValueKind.Number),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DISCOUNT_ACRONYM), ReportValueKind.Number),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_TOTAL), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_COMMISSION), ReportValueKind.Currency)
            ],
            Rows = rows,
            Totals =
            [
                ReportExportLayout.RecordCount(7, rows.Count),
                ReportExportLayout.MoneyTotal(7, ReportText.Get(ResourceNames.REPORT_EXPORT_COMMISSION_TOTAL), rows.Sum(row => row[6].NumberValue ?? 0m))
            ]
        };
    }
}

/// <summary>Flat table of «Pedidos eliminados», same columns as the PDF order table.</summary>
public static class DeletedOrdersExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_EXPORT_DELETED_ORDERS);

    public static ExportableReport Create(DeletedOrdersReportData data)
    {
        var items = data.Items ?? [];
        var rows = new List<IReadOnlyList<ReportCell>>();
        foreach (var userGroup in items.GroupBy(item => item.User))
        {
            foreach (var item in userGroup)
            {
                rows.Add(
                [
                    ReportCell.Date(item.DeletedAt),
                    ReportCell.Text(item.Article),
                    ReportCell.Text(item.Reason),
                    ReportCell.Number(item.Quantity),
                    ReportCell.Currency(item.UnitPrice),
                    ReportCell.Currency(item.FinalTotal)
                ]);
            }
        }

        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = ReportExportLayout.DateFilter(data.StartDate, data.EndDate),
            Columns =
            [
                new ReportColumn(CurrentAccountReportNames.Date, ReportValueKind.Date),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DESIGNATION), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_REASON), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_QUANTITY), ReportValueKind.Number),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_PRICE), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_TOTALFINAL_ACRONYM), ReportValueKind.Currency)
            ],
            Rows = rows,
            Totals =
            [
                ReportExportLayout.RecordCount(6, rows.Count),
                ReportExportLayout.MoneyTotal(6, ReportText.Get(ResourceNames.GLOBAL_TOTAL), data.FinalTotal)
            ]
        };
    }
}

/// <summary>Flat table of stock movements (and entries), same columns as the PDF movement table.</summary>
public static class StockMovementsExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_LIST_STOCK_MOVEMENTS);

    public static ExportableReport Create(
        StockMovementsReportData data,
        DateOnly? start = null,
        DateOnly? end = null)
    {
        var movements = data.Movements ?? [];
        var rows = new List<IReadOnlyList<ReportCell>>();
        foreach (var day in movements.GroupBy(movement => DateOnly.FromDateTime(movement.Date)))
        {
            foreach (var movement in day)
            {
                rows.Add(
                [
                    ReportCell.Text(movement.DocumentNumber),
                    ReportCell.Date(movement.Date),
                    ReportCell.Text(movement.ArticleCode),
                    ReportCell.Text(movement.Article),
                    ReportCell.Number(movement.Quantity)
                ]);
            }
        }

        return new ExportableReport
        {
            Title = string.IsNullOrWhiteSpace(data.Title) ? ReportName : data.Title,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = ReportExportLayout.DateFilter(start, end),
            Columns =
            [
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DOCUMENT_NUMBER), ReportValueKind.Text),
                new ReportColumn(CurrentAccountReportNames.Date, ReportValueKind.Date),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_ARTICLE_CODE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DESIGNATION), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_QUANTITY_ACRONYM), ReportValueKind.Number)
            ],
            Rows = rows,
            Totals = [ReportExportLayout.RecordCount(5, rows.Count)]
        };
    }
}

/// <summary>Flat table of «Stock em armazém», same columns as the PDF warehouse table.</summary>
public static class StockByWarehouseExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_LIST_STOCK_WAREHOUSE);

    public static ExportableReport Create(StockReportData data, DateOnly? start = null, DateOnly? end = null)
    {
        var articles = data.Articles ?? [];
        var rows = new List<IReadOnlyList<ReportCell>>();
        foreach (var warehouse in articles.GroupBy(article => article.Warehouse))
        {
            foreach (var article in warehouse)
            {
                rows.Add(
                [
                    ReportCell.Text(article.Code),
                    ReportCell.Text(article.Designation),
                    ReportCell.Text(article.Location),
                    ReportCell.Text(article.SerialNumber),
                    ReportCell.Number(article.Quantity)
                ]);
            }
        }

        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = ReportExportLayout.DateFilter(start, end),
            Columns =
            [
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_ARTICLE_CODE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DESIGNATION), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_CONFIGURATIONDEVICE_PLACETERMINAL), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_SERIALNUMBER), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_QUANTITY_ACRONYM), ReportValueKind.Number)
            ],
            Rows = rows,
            Totals = [ReportExportLayout.RecordCount(5, rows.Count)]
        };
    }
}

/// <summary>Flat table of «Stock por artigo», one row per designation like the PDF.</summary>
public static class StockByArticleExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_LIST_STOCK_ARTICLE);

    public static ExportableReport Create(StockReportData data)
    {
        var articles = data.Articles ?? [];
        var rows = new List<IReadOnlyList<ReportCell>>();
        foreach (var family in articles.GroupBy(article => article.Family))
        {
            foreach (var designation in family.GroupBy(article => article.Designation))
            {
                var first = designation.First();
                rows.Add(
                [
                    ReportCell.Text(first.Code),
                    ReportCell.Text(first.Designation),
                    ReportCell.Text(first.Subfamily),
                    ReportCell.Number(first.MinimumStock),
                    ReportCell.Number(designation.Sum(article => article.Quantity))
                ]);
            }
        }

        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Columns =
            [
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_ARTICLE_CODE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DESIGNATION), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_ARTICLE_SUBFAMILY), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_MINIMUM_STOCK), ReportValueKind.Number),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_TOTAL_STOCK), ReportValueKind.Number)
            ],
            Rows = rows,
            Totals = [ReportExportLayout.RecordCount(5, rows.Count)]
        };
    }
}

/// <summary>Flat table of «Stock por fornecedor». The PDF «Preço Compra» column shows <c>Price</c>.</summary>
public static class StockBySupplierExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_LIST_STOCK_SUPPLIER);

    public static ExportableReport Create(StockReportData data)
    {
        var articles = data.Articles ?? [];
        var rows = new List<IReadOnlyList<ReportCell>>();
        foreach (var supplier in articles.GroupBy(article => article.Customer))
        {
            foreach (var article in supplier)
            {
                rows.Add(
                [
                    ReportCell.Date(article.Date),
                    ReportCell.Text(article.Code),
                    ReportCell.Text(article.Designation),
                    ReportCell.Text(article.SerialNumber),
                    ReportCell.Text(article.DocumentNumber),
                    ReportCell.Currency(article.Price),
                    ReportCell.Number(article.Quantity)
                ]);
            }
        }

        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Columns =
            [
                new ReportColumn(CurrentAccountReportNames.Date, ReportValueKind.Date),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_ARTICLE_CODE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DESIGNATION), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_SERIALNUMBER), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DOCUMENT_NUMBER), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_PURCHASE_PRICE), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_QUANTITY_ACRONYM), ReportValueKind.Number)
            ],
            Rows = rows,
            Totals = [ReportExportLayout.RecordCount(7, rows.Count)]
        };
    }
}

/// <summary>Flat table of «Ganho por artigo», same columns as the PDF, with the per-article totals.</summary>
public static class StockByArticleGainExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_EXPORT_ARTICLE_GAIN);

    public static ExportableReport Create(StockReportData data)
    {
        var articles = data.Articles ?? [];
        var rows = new List<IReadOnlyList<ReportCell>>();
        var totals = new List<IReadOnlyList<ReportCell>>();
        foreach (var group in articles.GroupBy(article => article.Designation))
        {
            foreach (var article in group)
            {
                rows.Add(
                [
                    ReportCell.Date(article.Date),
                    ReportCell.Text(article.Code),
                    ReportCell.Text(article.Designation),
                    ReportCell.Text(article.Customer),
                    ReportCell.Currency(article.Price),
                    ReportCell.Currency(article.PurchasePrice),
                    ReportCell.Number(article.Quantity)
                ]);
            }

            var purchase = group.Sum(article => article.PurchasePrice);
            totals.Add(ReportExportLayout.MoneyTotal(7, ReportText.Get(ResourceNames.REPORT_EXPORT_PURCHASE_TOTAL), purchase));
            totals.Add(ReportExportLayout.MoneyTotal(7, ReportText.Get(ResourceNames.REPORT_STOCK_GAIN), group.Sum(article => article.Price) - purchase));
            var stock = ReportExportLayout.RecordCount(7, 0);
            var stockCells = stock.ToArray();
            stockCells[0] = ReportCell.Text(ReportText.Get(ResourceNames.GLOBAL_TOTAL_STOCK));
            stockCells[^1] = ReportCell.Number(group.Sum(article => article.Quantity));
            totals.Add(stockCells);
        }

        totals.Add(ReportExportLayout.RecordCount(7, rows.Count));
        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Columns =
            [
                new ReportColumn(CurrentAccountReportNames.Date, ReportValueKind.Date),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_ARTICLE_CODE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DESIGNATION), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_SUPPLIER), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_PRICE), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_PURCHASE_PRICE), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_QUANTITY_ACRONYM), ReportValueKind.Number)
            ],
            Rows = rows,
            Totals = totals
        };
    }
}
