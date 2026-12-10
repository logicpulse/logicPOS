using System.Globalization;
using LogicPOS.Application.Features.Reports.ArticleTotalSold;
using LogicPOS.Application.Features.Reports.POS.SalesByPlace;
using LogicPOS.Application.Features.Reports.POS.SalesByTable;
using LogicPOS.Application.Features.Reports.POS.SalesByTerminal;
using LogicPOS.Application.Features.Reports.Receipts;
using LogicPOS.Application.Features.Reports.SalesByCountry;
using LogicPOS.Application.Features.Reports.SalesByCurrency;
using LogicPOS.Application.Features.Reports.SalesByCustomer;
using LogicPOS.Application.Features.Reports.SalesByDate;
using LogicPOS.Application.Features.Reports.SalesByDocumentType;
using LogicPOS.Application.Features.Reports.SalesByEmployee;
using LogicPOS.Application.Features.Reports.SalesByFamily;
using LogicPOS.Application.Features.Reports.SalesByPaymentCondition;
using LogicPOS.Application.Features.Reports.SalesByPaymentMethod;
using LogicPOS.Application.Features.Reports.SalesBySubfamily;
using LogicPOS.Application.Features.Reports.SalesByTax.SalesByTaxGroup;
using LogicPOS.Shared.Features.Company;

namespace LogicPOS.Application.Features.Reports.Export;

/// <summary>Line-item sheet shared by the detailed sales reports. Company totals stay out of CSV.</summary>
public static class DetailedSalesSheet
{
    public static ExportableReport Create(
        string title,
        CompanyInformation? company,
        DateOnly start,
        DateOnly end,
        IReadOnlyList<SalesBand> bands,
        decimal quantity,
        decimal net,
        decimal tax,
        decimal finalTotal)
    {
        var rows = new List<IReadOnlyList<ReportCell>>();
        foreach (var band in bands)
        {
            foreach (var line in band.Lines)
            {
                rows.Add(
                [
                    ReportCell.Text(band.Name),
                    ReportCell.Date(line.When),
                    ReportCell.Text(line.Number),
                    ReportCell.Text(line.Code),
                    ReportCell.Text(line.Designation),
                    ReportCell.Number(line.Quantity),
                    ReportCell.Currency(line.Net),
                    ReportCell.Currency(line.Tax),
                    ReportCell.Currency(line.Final)
                ]);
            }

            rows.Add(
            [
                ReportCell.Text(band.Name),
                ReportCell.Text(string.Empty),
                ReportCell.Text(string.Empty),
                ReportCell.Text(string.Empty),
                ReportCell.Text("Subtotal"),
                ReportCell.Number(band.Quantity),
                ReportCell.Currency(band.Net),
                ReportCell.Currency(band.Tax),
                ReportCell.Currency(band.Final)
            ]);
        }

        return new ExportableReport
        {
            Title = title,
            CompanyLines = ReportCompanyHeader.Lines(company),
            Filters = [$"Filtro: [ Data inicial '{start:yyyy-MM-dd}' , Data Final: '{end:yyyy-MM-dd}' ]"],
            Columns =
            [
                new ReportColumn("Grupo", ReportValueKind.Text),
                new ReportColumn("Data", ReportValueKind.Date),
                new ReportColumn("Num.Doc.", ReportValueKind.Text),
                new ReportColumn("Código", ReportValueKind.Text),
                new ReportColumn("Designação", ReportValueKind.Text),
                new ReportColumn("Quantidade", ReportValueKind.Number),
                new ReportColumn("Total Liq.", ReportValueKind.Currency),
                new ReportColumn("T.Imp.", ReportValueKind.Currency),
                new ReportColumn("T.Ilíq.", ReportValueKind.Currency)
            ],
            Rows = rows,
            Totals =
            [
                [
                    ReportCell.Text(string.Empty),
                    ReportCell.Text(string.Empty),
                    ReportCell.Text(string.Empty),
                    ReportCell.Text(string.Empty),
                    ReportCell.Text("Totais"),
                    ReportCell.Number(quantity),
                    ReportCell.Currency(net),
                    ReportCell.Currency(tax),
                    ReportCell.Currency(finalTotal)
                ]
            ]
        };
    }
}

public sealed class SalesBand
{
    public required string Name { get; init; }

    public required IReadOnlyList<SalesBandLine> Lines { get; init; }

    public decimal Quantity { get; init; }

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Final { get; init; }
}

public sealed record SalesBandLine(
    DateTime When,
    string? Number,
    string? Code,
    string? Designation,
    decimal Quantity,
    decimal Net,
    decimal Tax,
    decimal Final);

public static class SalesByDateDetailedExportTable
{
    public const string ReportName = "Vendas por Dia (Detalhado)";

    public static ExportableReport Create(SalesByDateReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => DateOnly.FromDateTime(sale.Date))
            .Select(group => Band(
                group.Key.ToString("yyyy-MM-dd"),
                group,
                sale => sale.MovementStartTime == default ? sale.Date : sale.MovementStartTime,
                sale => sale.DocumentNumber,
                sale => sale.Items,
                item => item.Code,
                item => item.Article,
                item => item.Quantity,
                item => item.NetTotal,
                item => item.TaxTotal,
                item => item.FinalTotal,
                sale => sale.NetTotal,
                sale => sale.TaxTotal,
                sale => sale.FinalTotal))
            .ToList();
        return Sheet(ReportName, data, bands);
    }

    internal static SalesBand Band<TSale, TItem>(
        string name,
        IEnumerable<TSale> sales,
        Func<TSale, DateTime> when,
        Func<TSale, string?> number,
        Func<TSale, IEnumerable<TItem>?> items,
        Func<TItem, string?> code,
        Func<TItem, string?> designation,
        Func<TItem, decimal> quantity,
        Func<TItem, decimal> net,
        Func<TItem, decimal> tax,
        Func<TItem, decimal> final,
        Func<TSale, decimal> saleNet,
        Func<TSale, decimal> saleTax,
        Func<TSale, decimal> saleFinal)
    {
        var list = sales.ToList();
        var lines = new List<SalesBandLine>();
        decimal quantityTotal = 0;
        foreach (var sale in list)
        {
            foreach (var item in items(sale) ?? [])
            {
                var qty = quantity(item);
                quantityTotal += qty;
                lines.Add(new SalesBandLine(when(sale), number(sale), code(item), designation(item), qty, net(item), tax(item), final(item)));
            }
        }

        return new SalesBand
        {
            Name = name,
            Lines = lines,
            Quantity = quantityTotal,
            Net = list.Sum(saleNet),
            Tax = list.Sum(saleTax),
            Final = list.Sum(saleFinal)
        };
    }

    internal static ExportableReport Sheet<T>(string title, T data, IReadOnlyList<SalesBand> bands)
        where T : LogicPOS.Application.Features.Reports.Common.SalesReportData =>
        DetailedSalesSheet.Create(
            title,
            data.Company,
            data.StartDate,
            data.EndDate,
            bands,
            data.SalesItemsTotalQuantity,
            data.NetTotal,
            data.TaxTotal,
            data.FinalTotal);
}

public static class SalesByDocumentTypeDetailedExportTable
{
    public const string ReportName = "Vendas por tipo de documento fiscal (Detalhado)";

    public static ExportableReport Create(SalesByDocumentTypeReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => sale.DocumentType ?? string.Empty)
            .Select(group => SalesByDateDetailedExportTable.Band(
                group.Key,
                group,
                sale => sale.Date,
                sale => sale.DocumentNumber,
                sale => sale.Items,
                item => item.Code,
                item => item.Designation,
                item => item.Quantity,
                item => item.NetTotal,
                item => item.TaxTotal,
                item => item.FinalTotal,
                sale => sale.NetTotal,
                sale => sale.TaxTotal,
                sale => sale.FinalTotal))
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesByEmployeeDetailedExportTable
{
    public const string ReportName = "Vendas por Funcionário (Detalhado)";

    public static ExportableReport Create(SalesByEmployeeReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => sale.Employee ?? string.Empty)
            .Select(group => SalesByDateDetailedExportTable.Band(
                group.Key,
                group,
                sale => sale.Date,
                sale => sale.DocumentNumber,
                sale => sale.Items,
                item => item.Code,
                item => item.Designation,
                item => item.Quantity,
                item => item.NetTotal,
                item => item.TaxTotal,
                item => item.FinalTotal,
                sale => sale.NetTotal,
                sale => sale.TaxTotal,
                sale => sale.FinalTotal))
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesByTerminalDetailedExportTable
{
    public const string ReportName = "Vendas por Terminal (Detalhado)";

    public static ExportableReport Create(SalesByTerminalReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => sale.Terminal ?? string.Empty)
            .Select(group => SalesByDateDetailedExportTable.Band(
                group.Key,
                group,
                sale => sale.Date,
                sale => sale.DocumentNumber,
                sale => sale.Items,
                item => item.Code,
                item => item.Article,
                item => item.Quantity,
                item => item.NetTotal,
                item => item.TaxTotal,
                item => item.FinalTotal,
                sale => sale.NetTotal,
                sale => sale.TaxTotal,
                sale => sale.FinalTotal))
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesByCustomerDetailedExportTable
{
    public const string ReportName = "Relatório de Vendas por Cliente (Detalhado)";

    public static ExportableReport Create(SalesByCustomerReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => sale.Customer ?? string.Empty)
            .Select(group => SalesByDateDetailedExportTable.Band(
                group.Key,
                group,
                sale => sale.Date,
                sale => sale.DocumentNumber,
                sale => sale.Items,
                item => item.Code,
                item => item.Article,
                item => item.Quantity,
                item => item.NetTotal,
                item => item.TaxTotal,
                item => item.FinalTotal,
                sale => sale.NetTotal,
                sale => sale.TaxTotal,
                sale => sale.FinalTotal))
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesByPaymentMethodDetailedExportTable
{
    public const string ReportName = "Vendas por Método de Pagamento (Detalhado)";

    public static ExportableReport Create(SalesByPaymentMethodReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => sale.PaymentMethod ?? string.Empty)
            .Select(group => SalesByDateDetailedExportTable.Band(
                group.Key,
                group,
                sale => sale.Date,
                sale => sale.DocumentNumber,
                sale => sale.Items,
                item => item.Code,
                item => item.Article,
                item => item.Quantity,
                item => item.NetTotal,
                item => item.TaxTotal,
                item => item.FinalTotal,
                sale => sale.NetTotal,
                sale => sale.TaxTotal,
                sale => sale.FinalTotal))
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesByPaymentConditionDetailedExportTable
{
    public const string ReportName = "Vendas por Condição de Pagamento (Detalhado)";

    public static ExportableReport Create(SalesByPaymentConditionReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => sale.PaymentCondition ?? string.Empty)
            .Select(group => SalesByDateDetailedExportTable.Band(
                group.Key,
                group,
                sale => sale.MovementStartTime,
                sale => sale.DocumentNumber,
                sale => sale.Items,
                item => item.Code,
                item => item.Designation,
                item => item.Quantity,
                item => item.NetTotal,
                item => item.TaxTotal,
                item => item.FinalTotal,
                sale => sale.Items?.Sum(item => item.NetTotal) ?? 0,
                sale => sale.TaxTotal,
                sale => sale.FinalTotal))
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesByCurrencyDetailedExportTable
{
    public const string ReportName = "Relatório de Vendas por Moeda (Detalhado)";

    public static ExportableReport Create(SalesByCurrencyReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => sale.Currency ?? string.Empty)
            .Select(group => SalesByDateDetailedExportTable.Band(
                group.Key,
                group,
                sale => sale.Date,
                sale => sale.DocumentNumber,
                sale => sale.Items,
                item => item.Code,
                item => item.Article,
                item => item.Quantity,
                item => item.NetTotal,
                item => item.TaxTotal,
                item => item.FinalTotal,
                sale => sale.NetTotal,
                sale => sale.TaxTotal,
                sale => sale.FinalTotal))
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesByCountryDetailedExportTable
{
    public const string ReportName = "Relatório de Vendas por País (Detalhado)";

    public static ExportableReport Create(SalesByCountryReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => sale.Country ?? string.Empty)
            .Select(group => SalesByDateDetailedExportTable.Band(
                group.Key,
                group,
                sale => sale.Date,
                sale => sale.DocumentNumber,
                sale => sale.Items,
                item => item.Code,
                item => item.Article,
                item => item.Quantity,
                item => item.NetTotal,
                item => item.TaxTotal,
                item => item.FinalTotal,
                sale => sale.NetTotal,
                sale => sale.TaxTotal,
                sale => sale.FinalTotal))
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesByFamilyDetailedExportTable
{
    public const string ReportName = "Vendas por Família (Detalhado)";

    public static ExportableReport Create(SalesByFamilyReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => sale.Family ?? string.Empty)
            .Select(group => new SalesBand
            {
                Name = group.Key,
                Lines = group.Select(sale => new SalesBandLine(
                    sale.MovementStartTime == default ? sale.Date : sale.MovementStartTime,
                    sale.DocumentNumber,
                    sale.Code,
                    sale.Article,
                    sale.Quantity,
                    sale.NetTotal,
                    sale.TaxTotal,
                    sale.FinalTotal)).ToList(),
                Quantity = group.Sum(sale => sale.Quantity),
                Net = group.Sum(sale => sale.NetTotal),
                Tax = group.Sum(sale => sale.TaxTotal),
                Final = group.Sum(sale => sale.FinalTotal)
            })
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesBySubfamilyDetailedExportTable
{
    public const string ReportName = "Vendas por família/subfamília (Detalhado)";

    public static ExportableReport Create(SalesBySubfamilyReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => sale.SubfamilyCode ?? string.Empty)
            .Select(group =>
            {
                var first = group.First();
                return new SalesBand
                {
                    Name = $"{first.Family} / {first.Subfamily}",
                    Lines = group.Select(sale => new SalesBandLine(
                        sale.MovementStartTime,
                        sale.DocumentNumber,
                        sale.ArticleCode,
                        sale.Article,
                        sale.Quantity,
                        sale.NetTotal,
                        sale.TaxTotal,
                        sale.FinalTotal)).ToList(),
                    Quantity = group.Sum(sale => sale.Quantity),
                    Net = group.Sum(sale => sale.NetTotal),
                    Tax = group.Sum(sale => sale.TaxTotal),
                    Final = group.Sum(sale => sale.FinalTotal)
                };
            })
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesByPlaceDetailedExportTable
{
    public const string ReportName = "Vendas por Zona (Detalhado)";

    public static ExportableReport Create(SalesByPlaceReportData data)
    {
        var bands = (data.Orders ?? []).GroupBy(order => order.Place ?? string.Empty)
            .Select(group => SalesByDateDetailedExportTable.Band(
                group.Key,
                group,
                order => order.Date,
                order => order.DocumentNumber,
                order => order.Items,
                item => item.Code,
                item => item.Designation,
                item => item.Quantity,
                item => item.NetTotal,
                item => item.TaxTotal,
                item => item.FinalTotal,
                order => order.NetTotal,
                order => order.TaxTotal,
                order => order.FinalTotal))
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesByTableDetailedExportTable
{
    public const string ReportName = "Vendas por mesa (Detalhado)";

    public static ExportableReport Create(SalesByTableReportData data)
    {
        var bands = (data.Orders ?? []).GroupBy(order => order.Table ?? string.Empty)
            .Select(group => SalesByDateDetailedExportTable.Band(
                group.Key,
                group,
                order => order.Date,
                order => order.DocumentNumber,
                order => order.Items,
                item => item.Code,
                item => item.Designation,
                item => item.Quantity,
                item => item.NetTotal,
                item => item.TaxTotal,
                item => item.FinalTotal,
                order => order.NetTotal,
                order => order.TaxTotal,
                order => order.FinalTotal))
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class SalesByTaxGroupDetailedExportTable
{
    public const string ReportName = "Vendas por taxa IVA (Detalhado/Agrupado)";

    public static ExportableReport Create(SalesByTaxReportData data)
    {
        var bands = (data.Sales ?? []).GroupBy(sale => sale.TaxPercentage)
            .Select(group => new SalesBand
            {
                Name = group.Key.ToString("0.##", CultureInfo.InvariantCulture) + "%",
                Lines = group.Select(sale => new SalesBandLine(
                    sale.Date,
                    sale.DocumentNumber,
                    sale.ArticleCode,
                    sale.Article,
                    sale.Quantity,
                    sale.NetTotal,
                    sale.TaxTotal,
                    sale.FinalTotal)).ToList(),
                Quantity = group.Sum(sale => sale.Quantity),
                Net = group.Sum(sale => sale.NetTotal),
                Tax = group.Sum(sale => sale.TaxTotal),
                Final = group.Sum(sale => sale.FinalTotal)
            })
            .ToList();
        return SalesByDateDetailedExportTable.Sheet(ReportName, data, bands);
    }
}

public static class ArticleTotalSoldExportTable
{
    public const string ReportName = "Total de Artigo Vendido";

    public static ExportableReport Create(ArticleTotalSoldReportData data)
    {
        var rows = new List<IReadOnlyList<ReportCell>>();
        foreach (var group in (data.Sales ?? []).GroupBy(sale => sale.SubfamilyCode ?? string.Empty))
        {
            var first = group.First();
            var name = $"{first.Family} / {first.Subfamily}";
            foreach (var article in group.GroupBy(sale => sale.Article ?? string.Empty))
            {
                rows.Add(
                [
                    ReportCell.Text(name),
                    ReportCell.Text(article.Key),
                    ReportCell.Number(article.Sum(sale => sale.Quantity)),
                    ReportCell.Currency(article.Last().Price),
                    ReportCell.Currency(article.Sum(sale => sale.NetTotal)),
                    ReportCell.Currency(article.Sum(sale => sale.TaxTotal)),
                    ReportCell.Currency(article.Sum(sale => sale.FinalTotal))
                ]);
            }

            rows.Add(
            [
                ReportCell.Text(name),
                ReportCell.Text("Subtotal"),
                ReportCell.Number(articleCount(group)),
                ReportCell.Text(string.Empty),
                ReportCell.Currency(group.Sum(sale => sale.NetTotal)),
                ReportCell.Currency(group.Sum(sale => sale.TaxTotal)),
                ReportCell.Currency(group.Sum(sale => sale.FinalTotal))
            ]);
        }

        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = [$"Filtro: [ Data inicial '{data.StartDate:yyyy-MM-dd}' , Data Final: '{data.EndDate:yyyy-MM-dd}' ]"],
            Columns =
            [
                new ReportColumn("Família / Subfamília", ReportValueKind.Text),
                new ReportColumn("Designação", ReportValueKind.Text),
                new ReportColumn("Quantidade", ReportValueKind.Number),
                new ReportColumn("Preço", ReportValueKind.Currency),
                new ReportColumn("Total Liq.", ReportValueKind.Currency),
                new ReportColumn("T.Imp.", ReportValueKind.Currency),
                new ReportColumn("T.Ilíq.", ReportValueKind.Currency)
            ],
            Rows = rows,
            Totals =
            [
                [
                    ReportCell.Text(string.Empty),
                    ReportCell.Text("Totais"),
                    ReportCell.Number(data.SalesItemsTotalQuantity),
                    ReportCell.Text(string.Empty),
                    ReportCell.Currency(data.NetTotal),
                    ReportCell.Currency(data.TaxTotal),
                    ReportCell.Currency(data.FinalTotal)
                ]
            ]
        };

        static int articleCount(IEnumerable<LogicPOS.Application.Features.Reports.ArticleTotalSold.Sale> sales) =>
            sales.GroupBy(sale => sale.Article ?? string.Empty).Count();
    }
}

public static class ReceiptsListExportTable
{
    public const string ReportName = "Lista de recibos";

    public static ExportableReport Create(ReceiptsListReportData data)
    {
        var rows = (data.Rows ?? []).Select(row => (IReadOnlyList<ReportCell>)
        [
            ReportCell.Date(row.Date.ToDateTime(TimeOnly.MinValue)),
            ReportCell.Text(row.Number),
            ReportCell.Text(row.CustomerName),
            ReportCell.Text(row.FiscalNumber),
            ReportCell.Text(string.Join(", ", row.SettledDocuments ?? [])),
            ReportCell.Text(row.PaymentMethod),
            ReportCell.Text(row.IsCancelled ? "Anulado" : "Normal"),
            ReportCell.Currency(row.Amount)
        ]).ToList();

        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = [Filter(data)],
            Columns =
            [
                new ReportColumn("Data", ReportValueKind.Date),
                new ReportColumn("Nº", ReportValueKind.Text),
                new ReportColumn("Cliente", ReportValueKind.Text),
                new ReportColumn("NIF", ReportValueKind.Text),
                new ReportColumn("Documentos liquidados", ReportValueKind.Text),
                new ReportColumn("Método de pagamento", ReportValueKind.Text),
                new ReportColumn("Estado", ReportValueKind.Text),
                new ReportColumn("Valor", ReportValueKind.Currency)
            ],
            Rows = rows,
            Totals =
            [
                [
                    ReportCell.Text(string.Empty),
                    ReportCell.Text(string.Empty),
                    ReportCell.Text(string.Empty),
                    ReportCell.Text(string.Empty),
                    ReportCell.Text(string.Empty),
                    ReportCell.Text(string.Empty),
                    ReportCell.Text("Total geral"),
                    ReportCell.Currency(data.TotalAmount)
                ]
            ]
        };
    }

    private static string Filter(ReceiptsListReportData data)
    {
        var customer = string.IsNullOrWhiteSpace(data.CustomerName) ? "Todos" : data.CustomerName;
        var text =
            $"Filtro: [ Data inicial '{data.StartDate:yyyy-MM-dd}' , Data final '{data.EndDate:yyyy-MM-dd}' , Cliente '{customer}'";
        if (data.IncludeInvoiceReceipts)
        {
            text += " , Incluir FS/FR";
        }

        if (data.IncludeCancelled)
        {
            text += " , Incluir anulados";
        }

        return text + " ]";
    }
}
