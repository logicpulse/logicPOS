using System.Globalization;
using LogicPOS.Core;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Domain.Entities;
using LogicPOS.Domain.Enums;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.BackOffice;

public sealed class LocalStockService : IStockManagementService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IPosDocumentService? _documents;

    public LocalStockService(IServiceScopeFactory scopes, IPosDocumentService? documents = null)
    {
        _scopes = scopes;
        _documents = documents;
    }

    public async Task<StockPageResult<StockArticleRow>> GetArticlesAsync(StockPageRequest request, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var query = database.Articles.AsNoTracking()
            .Include(item => item.MeasurementUnit)
            .Include(item => item.Subfamily)!.ThenInclude(sub => sub!.Family)
            .Where(item => item.IsDeleted == false);
        var pageSize = Math.Max(1, request.PageSize);
        var page = Math.Max(1, request.Page);
        List<Article> articles;
        int totalCount;
        if (string.IsNullOrWhiteSpace(request.Search))
        {
            totalCount = await query.CountAsync(cancellationToken);
            articles = await query
                .OrderBy(item => item.Code)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);
        }
        else
        {
            var search = request.Search.Trim();
            var matched = (await query.OrderBy(item => item.Code).ToListAsync(cancellationToken))
                .Where(item => TextSearch.ContainsAny(search, item.Code, item.Designation))
                .ToList();
            totalCount = matched.Count;
            articles = matched
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();
        }

        var ids = articles.Select(item => item.Id).ToList();
        var totals = await database.StockMovements.AsNoTracking()
            .Where(item => item.IsDeleted == false && ids.Contains(item.ArticleId))
            .GroupBy(item => item.ArticleId)
            .Select(group => new { ArticleId = group.Key, Quantity = group.Sum(item => item.Quantity) })
            .ToListAsync(cancellationToken);
        var byId = totals.ToDictionary(item => item.ArticleId, item => item.Quantity);

        return new StockPageResult<StockArticleRow>
        {
            Page = page,
            TotalCount = totalCount,
            TotalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize)),
            Items = articles.Select(item => new StockArticleRow
            {
                Id = item.Id,
                Code = item.Code ?? string.Empty,
                Designation = item.Designation ?? string.Empty,
                Family = item.Subfamily?.Family?.Designation ?? string.Empty,
                MinimumStock = item.MinimumStock,
                TotalStock = byId.TryGetValue(item.Id, out var quantity) ? quantity : 0m,
                Unit = item.MeasurementUnit?.Designation ?? string.Empty,
                UpdatedAt = item.UpdatedAt
            }).ToList()
        };
    }

    public async Task<ListingSaveResult> SaveMinimumStockAsync(Guid articleId, decimal minimumStock, CancellationToken cancellationToken = default)
    {
        if (minimumStock < 0)
        {
            return ListingSaveResult.Fail("O stock mínimo não pode ser negativo.");
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var article = await database.Articles.FirstOrDefaultAsync(item => item.Id == articleId && item.IsDeleted == false, cancellationToken);
        if (article is null)
        {
            return ListingSaveResult.Fail("Artigo não encontrado.");
        }

        article.MinimumStock = minimumStock;
        article.UpdatedAt = DateTime.Now;
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(articleId, "Stock mínimo atualizado.");
    }

    public async Task<ListingSaveResult> AdjustArticleStockAsync(Guid articleId, decimal newTotal, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var current = await database.StockMovements.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.ArticleId == articleId)
            .SumAsync(item => item.Quantity, cancellationToken);
        var delta = newTotal - current;
        if (delta == 0)
        {
            return ListingSaveResult.Ok(articleId, "Stock sem alterações.");
        }

        var locationId = await ResolveDefaultLocationAsync(database, cancellationToken);
        await ApplyMovementAsync(database, new StockMovementCreateRequest
        {
            SupplierId = await ResolveSupplierAsync(database, cancellationToken),
            Date = DateTime.Today,
            DocumentNumber = $"ST{DateTime.Now:yyyyMMddHHmmss}",
            Notes = "Ajuste de stock",
            Items =
            [
                new StockMovementLineInput
                {
                    ArticleId = articleId,
                    Quantity = delta,
                    Price = 0,
                    WarehouseLocationId = locationId
                }
            ]
        }, cancellationToken);

        return ListingSaveResult.Ok(articleId, "Stock ajustado.");
    }

    public async Task<StockPageResult<StockMovementRow>> GetMovementsAsync(StockPageRequest request, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var query = database.StockMovements.AsNoTracking()
            .Include(item => item.Customer)
            .Include(item => item.Article)
            .Include(item => item.Detail)!.ThenInclude(detail => detail!.Document)
            .Where(item => item.IsDeleted == false);

        if (request.StartDate is DateTime start)
        {
            query = query.Where(item => item.Date >= start.Date);
        }

        if (request.EndDate is DateTime end)
        {
            var until = DefaultPeriods.ExclusiveEnd(end);
            query = query.Where(item => item.Date < until);
        }

        if (request.ArticleId is Guid articleId)
        {
            query = query.Where(item => item.ArticleId == articleId);
        }

        if (request.CustomerId is Guid customerId)
        {
            query = query.Where(item => item.CustomerId == customerId);
        }

        var pageSize = Math.Max(1, request.PageSize);
        var page = Math.Max(1, request.Page);
        List<StockMovement> items;
        int totalCount;
        if (string.IsNullOrWhiteSpace(request.Search))
        {
            totalCount = await query.CountAsync(cancellationToken);
            items = await query
                .OrderByDescending(item => item.Date)
                .ThenByDescending(item => item.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);
        }
        else
        {
            var search = request.Search.Trim();
            var matched = (await query
                .OrderByDescending(item => item.Date)
                .ThenByDescending(item => item.CreatedAt)
                .ToListAsync(cancellationToken))
                .Where(item => TextSearch.ContainsAny(
                    search,
                    item.DocumentNumber,
                    item.Article?.Designation,
                    item.SerialNumber,
                    item.Customer?.Name))
                .ToList();
            totalCount = matched.Count;
            items = matched
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();
        }

        return new StockPageResult<StockMovementRow>
        {
            Page = page,
            TotalCount = totalCount,
            TotalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize)),
            Items = items.Select(item =>
            {
                var saleNumber = item.Detail?.Document?.Number;
                if (string.IsNullOrWhiteSpace(saleNumber) && item.Quantity < 0)
                {
                    saleNumber = item.DocumentNumber;
                }

                return new StockMovementRow
                {
                    Id = item.Id,
                    Date = item.Date,
                    Customer = item.Customer?.Name ?? string.Empty,
                    CustomerId = item.CustomerId,
                    DocumentNumber = item.DocumentNumber ?? string.Empty,
                    Article = item.Article?.Designation ?? string.Empty,
                    ArticleId = item.ArticleId,
                    SerialNumber = item.SerialNumber ?? string.Empty,
                    Quantity = item.Quantity,
                    Price = item.Price,
                    HasExternalDocument = item.ExternalDocument is { Length: > 0 },
                    HasSaleDocument = string.IsNullOrWhiteSpace(saleNumber) == false,
                    SaleDocumentNumber = saleNumber,
                    CanEdit = item.DetailId is null
                };
            }).ToList()
        };
    }

    public async Task<ListingSaveResult> CreateMovementAsync(StockMovementCreateRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Items.Count == 0)
        {
            return ListingSaveResult.Fail("Indique pelo menos um artigo.");
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        try
        {
            await ApplyMovementAsync(database, request, cancellationToken);
            return ListingSaveResult.Ok(Guid.Empty, "Movimento de stock registado.");
        }
        catch (BusinessException exception)
        {
            return ListingSaveResult.Fail(exception.Message);
        }
        catch (Exception)
        {
            return ListingSaveResult.Fail("Não foi possível registar o movimento de stock.");
        }
    }

    public async Task<ListingSaveResult> UpdateMovementAsync(StockMovementUpdateRequest request, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var movement = await database.StockMovements.FirstOrDefaultAsync(item => item.Id == request.Id && item.IsDeleted == false, cancellationToken);
        if (movement is null)
        {
            return ListingSaveResult.Fail("Movimento não encontrado.");
        }

        if (movement.DetailId is not null)
        {
            return ListingSaveResult.Fail("Este movimento está ligado a um documento e não pode ser editado.");
        }

        var oldQuantity = movement.Quantity;
        if (request.SupplierId is Guid supplier)
        {
            movement.CustomerId = supplier;
        }

        if (request.Date is DateTime date)
        {
            movement.Date = date;
        }

        if (request.DocumentNumber is not null)
        {
            movement.DocumentNumber = request.DocumentNumber;
        }

        if (request.Quantity is decimal quantity)
        {
            movement.Quantity = quantity;
        }

        if (request.Price is decimal price)
        {
            movement.Price = price;
        }

        if (request.ExternalDocument is { Length: > 0 })
        {
            movement.ExternalDocument = request.ExternalDocument;
        }

        movement.UpdatedAt = DateTime.Now;

        if (request.Quantity is decimal updatedQuantity && updatedQuantity != oldQuantity && movement.WarehouseLocationId is Guid locationId)
        {
            var delta = updatedQuantity - oldQuantity;
            var stock = await FindOrCreateWarehouseArticleAsync(
                database,
                movement.ArticleId,
                locationId,
                movement.SerialNumber,
                cancellationToken);
            stock.Quantity += delta;
            stock.UpdatedAt = DateTime.Now;
        }

        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(movement.Id, "Movimento atualizado.");
    }

    public async Task<ListingSaveResult> DeleteMovementAsync(Guid movementId, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var movement = await database.StockMovements.FirstOrDefaultAsync(item => item.Id == movementId && item.IsDeleted == false, cancellationToken);
        if (movement is null)
        {
            return ListingSaveResult.Fail("Movimento não encontrado.");
        }

        // Document-linked bulk stock stays tied to the fiscal line; unique serial outs may be undone.
        if (movement.DetailId is not null && string.IsNullOrWhiteSpace(movement.SerialNumber))
        {
            return ListingSaveResult.Fail("Este movimento está ligado a um documento e não pode ser apagado.");
        }

        if (movement.WarehouseLocationId is Guid locationId)
        {
            var stock = await FindOrCreateWarehouseArticleAsync(
                database,
                movement.ArticleId,
                locationId,
                movement.SerialNumber,
                cancellationToken);
            stock.Quantity -= movement.Quantity;
            // Reversing a stock-out must put the unique article back to Available.
            if (string.IsNullOrWhiteSpace(movement.SerialNumber) == false && movement.Quantity < 0)
            {
                stock.Status = ArticleSerialNumberStatus.Available;
                if (stock.Quantity < 1)
                {
                    stock.Quantity = 1;
                }
            }

            stock.UpdatedAt = DateTime.Now;
        }

        movement.IsDeleted = true;
        movement.UpdatedAt = DateTime.Now;
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(movementId, "Movimento apagado.");
    }

    public async Task<string?> SaveExternalDocumentAsync(Guid movementId, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var movement = await database.StockMovements.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == movementId && item.IsDeleted == false, cancellationToken);
        if (movement?.ExternalDocument is not { Length: > 0 })
        {
            return null;
        }

        var path = Path.Combine(Path.GetTempPath(), "logicpos-stock-" + movementId.ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(path, movement.ExternalDocument, cancellationToken);
        return path;
    }

    public async Task<string?> SaveSaleDocumentPdfAsync(string documentNumber, CancellationToken cancellationToken = default)
    {
        if (_documents is null || string.IsNullOrWhiteSpace(documentNumber))
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var document = await database.Documents.AsNoTracking()
            .FirstOrDefaultAsync(item => item.IsDeleted == false && item.Number == documentNumber, cancellationToken);
        return document is null ? null : await _documents.CreateA4FileAsync(document.Id, cancellationToken);
    }

    public async Task<Guid?> ResolveSaleDocumentIdAsync(string documentNumber, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(documentNumber))
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var id = await database.Documents.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Number == documentNumber)
            .Select(item => item.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return id == Guid.Empty ? null : id;
    }

    public async Task<StockPageResult<StockHistoryRow>> GetHistoryAsync(StockPageRequest request, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var query = database.WarehouseArticles.AsNoTracking()
            .Include(item => item.Article)
            .Include(item => item.WarehouseLocation)!.ThenInclude(location => location!.Warehouse)
            .Where(item => item.IsDeleted == false && string.IsNullOrEmpty(item.SerialNumber) == false);

        if (request.ArticleId is Guid articleId)
        {
            query = query.Where(item => item.ArticleId == articleId);
        }

        if (string.IsNullOrWhiteSpace(request.Status) == false &&
            Enum.TryParse<ArticleSerialNumberStatus>(request.Status, true, out var status))
        {
            query = query.Where(item => item.Status == status);
        }

        var pageSize = Math.Max(1, request.PageSize);
        var page = Math.Max(1, request.Page);
        List<WarehouseArticle> items;
        int totalCount;
        if (string.IsNullOrWhiteSpace(request.Search))
        {
            totalCount = await query.CountAsync(cancellationToken);
            items = await query
                .OrderByDescending(item => item.UpdatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);
        }
        else
        {
            var search = request.Search.Trim();
            var matched = (await query
                .OrderByDescending(item => item.UpdatedAt)
                .ToListAsync(cancellationToken))
                .Where(item => TextSearch.ContainsAny(search, item.SerialNumber, item.Article?.Designation))
                .ToList();
            totalCount = matched.Count;
            items = matched
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();
        }

        var serials = items.Select(item => item.SerialNumber!).ToList();
        var movements = await database.StockMovements.AsNoTracking()
            .Include(item => item.Customer)
            .Include(item => item.Detail)!.ThenInclude(detail => detail!.Document)
            .Where(item => item.IsDeleted == false && item.SerialNumber != null && serials.Contains(item.SerialNumber))
            .ToListAsync(cancellationToken);

        return new StockPageResult<StockHistoryRow>
        {
            Page = page,
            TotalCount = totalCount,
            TotalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize)),
            Items = items.Select(item =>
            {
                var related = movements.Where(move => move.SerialNumber == item.SerialNumber && move.ArticleId == item.ArticleId).ToList();
                var inbound = related.Where(move => move.Quantity > 0).OrderByDescending(move => move.Date).FirstOrDefault();
                var outbound = related.Where(move => move.Quantity < 0).OrderByDescending(move => move.Date).FirstOrDefault();
                return new StockHistoryRow
                {
                    Id = item.Id,
                    ArticleId = item.ArticleId,
                    Article = item.Article?.Designation ?? string.Empty,
                    SerialNumber = item.SerialNumber ?? string.Empty,
                    Status = StatusLabel(item.Status),
                    IsComposed = item.Article?.IsComposed == true,
                    IsSold = item.Status == ArticleSerialNumberStatus.Sold || outbound is not null,
                    Warehouse = item.WarehouseLocation?.Warehouse?.Designation ?? string.Empty,
                    Location = item.WarehouseLocation?.Designation ?? string.Empty,
                    WarehouseLocationId = item.WarehouseLocationId,
                    WarehouseArticleId = item.Id,
                    Supplier = inbound?.Customer?.Name ?? string.Empty,
                    PurchasePrice = inbound?.Price ?? 0m,
                    ArticlePrice = item.Article?.Price1?.Value ?? 0m,
                    PurchaseDate = inbound?.Date,
                    SaleDate = outbound?.Date,
                    // Doc. origem opens the attached PDF only — show a number only when one is attached.
                    OriginDocument = inbound?.ExternalDocument is { Length: > 0 } ? inbound.DocumentNumber : null,
                    SaleDocument = outbound?.Detail?.Document?.Number ?? outbound?.DocumentNumber,
                    InMovementId = inbound?.Id ?? Guid.Empty,
                    OutMovementId = outbound?.Id,
                    HasExternalDocument = inbound?.ExternalDocument is { Length: > 0 }
                };
            }).ToList()
        };
    }

    public async Task<BarcodeLabelPrintResult?> GenerateBarcodeLabelsAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var rows = await database.WarehouseArticles.AsNoTracking()
            .Where(item => ids.Contains(item.Id) && item.SerialNumber != null && item.SerialNumber != "")
            .Select(item => new
            {
                Serial = item.SerialNumber!,
                ArticleId = item.ArticleId,
                Code = item.Article != null ? item.Article.Code : null,
                Designation = item.Article != null ? item.Article.Designation : null,
                PrintModel = item.Article != null ? item.Article.BarcodeLabelPrintModel : null
            })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return null;
        }

        var labels = rows.Select(item => new BarcodeLabelLine(
            item.Serial,
            item.Code ?? string.Empty,
            item.Designation ?? string.Empty,
            item.PrintModel)).ToList();
        var printer = await ResolveLabelPrinterAsync(database, rows.Select(item => item.ArticleId).Distinct().ToList(), cancellationToken);
        var template = BarcodeLabelPdf.NormalizeModel(labels.FirstOrDefault()?.PrintModel);
        return new BarcodeLabelPrintResult
        {
            Path = BarcodeLabelPdf.Write(labels, template),
            PreferredPrinter = printer,
            PreferredTemplate = template,
            Labels = labels
        };
    }

    public async Task<BarcodeLabelPrintResult?> GenerateBarcodeLabelsBySerialAsync(IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken = default)
    {
        var serials = serialNumbers.Where(item => string.IsNullOrWhiteSpace(item) == false).Distinct().ToList();
        if (serials.Count == 0)
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var rows = await database.WarehouseArticles.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.SerialNumber != null && serials.Contains(item.SerialNumber))
            .Select(item => new
            {
                Serial = item.SerialNumber!,
                ArticleId = item.ArticleId,
                Code = item.Article != null ? item.Article.Code : null,
                Designation = item.Article != null ? item.Article.Designation : null,
                PrintModel = item.Article != null ? item.Article.BarcodeLabelPrintModel : null
            })
            .ToListAsync(cancellationToken);
        var bySerial = rows.GroupBy(item => item.Serial, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var labels = serials.Select(serial =>
        {
            if (bySerial.TryGetValue(serial, out var row))
            {
                return new BarcodeLabelLine(
                    row.Serial,
                    row.Code ?? string.Empty,
                    row.Designation ?? string.Empty,
                    row.PrintModel);
            }

            return new BarcodeLabelLine(serial);
        }).ToList();
        var articleIds = rows.Select(item => item.ArticleId).Distinct().ToList();
        var printer = await ResolveLabelPrinterAsync(database, articleIds, cancellationToken);
        var template = BarcodeLabelPdf.NormalizeModel(labels.FirstOrDefault()?.PrintModel);
        return new BarcodeLabelPrintResult
        {
            Path = BarcodeLabelPdf.Write(labels, template),
            PreferredPrinter = printer,
            PreferredTemplate = template,
            Labels = labels
        };
    }

    private static async Task<string?> ResolveLabelPrinterAsync(
        LogicPOSDbContext database,
        IReadOnlyList<Guid> articleIds,
        CancellationToken cancellationToken)
    {
        if (articleIds.Count == 0)
        {
            return null;
        }

        var association = await database.PrinterAssociations.AsNoTracking()
            .Where(item => item.IsDeleted == false && articleIds.Contains(item.EntityId))
            .Select(item => new { item.EntityId, item.PrinterId, Network = item.Printer != null ? item.Printer.NetworkName : null, Name = item.Printer != null ? item.Printer.Designation : null })
            .ToListAsync(cancellationToken);
        if (association.Count == 0)
        {
            return null;
        }

        // Prefer the printer of the first selected article when several differ.
        var preferred = association.FirstOrDefault(item => item.EntityId == articleIds[0]) ?? association[0];
        return string.IsNullOrWhiteSpace(preferred.Network) == false
            ? preferred.Network!.Trim()
            : (string.IsNullOrWhiteSpace(preferred.Name) ? null : preferred.Name!.Trim());
    }

    public async Task<StockDashboardSnapshot> LoadDashboardAsync(int year, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var from = new DateTime(year, 1, 1);
        var to = from.AddYears(1);
        var totals = await database.StockMovements.AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .GroupBy(item => item.ArticleId)
            .Select(group => new { ArticleId = group.Key, Quantity = group.Sum(item => item.Quantity) })
            .ToListAsync(cancellationToken);
        var byArticle = totals.ToDictionary(item => item.ArticleId, item => item.Quantity);
        var minimums = await database.Articles.AsNoTracking()
            .Include(item => item.Subfamily)!.ThenInclude(sub => sub!.Family)
            .Where(item => item.IsDeleted == false && item.MinimumStock > 0)
            .Select(item => new
            {
                item.Id,
                item.Designation,
                item.MinimumStock,
                Family = item.Subfamily != null && item.Subfamily.Family != null
                    ? item.Subfamily.Family.Designation
                    : string.Empty
            })
            .ToListAsync(cancellationToken);
        var serials = await database.WarehouseArticles.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.SerialNumber != null && item.SerialNumber != "")
            .Select(item => new
            {
                item.SerialNumber,
                item.Status,
                Composed = item.Article != null && item.Article.IsComposed
            })
            .ToListAsync(cancellationToken);
        var soldSerials = (await database.StockMovements.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Quantity < 0 && item.SerialNumber != null && item.SerialNumber != "")
            .Select(item => item.SerialNumber!)
            .Distinct()
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inStock = serials
            .Where(item => item.Status != ArticleSerialNumberStatus.Sold && soldSerials.Contains(item.SerialNumber!) == false)
            .ToList();
        var soldInYear = await database.StockMovements.AsNoTracking()
            .Where(item => item.IsDeleted == false
                && item.Quantity < 0
                && item.SerialNumber != null
                && item.SerialNumber != ""
                && item.Date >= from
                && item.Date < to)
            .Select(item => item.SerialNumber!)
            .Distinct()
            .CountAsync(cancellationToken);
        var keys = inStock.Select(item => item.SerialNumber!).Distinct().ToList();
        var stockValue = 0m;
        if (keys.Count > 0)
        {
            var inbound = await database.StockMovements.AsNoTracking()
                .Where(item => item.IsDeleted == false && item.Quantity > 0 && item.SerialNumber != null && keys.Contains(item.SerialNumber))
                .Select(item => new { item.SerialNumber, item.Price, item.Date })
                .ToListAsync(cancellationToken);
            stockValue = inbound
                .GroupBy(item => item.SerialNumber, StringComparer.OrdinalIgnoreCase)
                .Sum(group => group.OrderByDescending(item => item.Date).First().Price);
        }

        var positions = await database.WarehouseArticles.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Quantity != 0)
            .Select(item => new
            {
                item.ArticleId,
                Warehouse = item.WarehouseLocation != null && item.WarehouseLocation.Warehouse != null
                    ? item.WarehouseLocation.Warehouse.Designation
                    : string.Empty,
                item.Quantity
            })
            .ToListAsync(cancellationToken);
        var sales = await database.StockMovements.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Quantity < 0 && item.Date >= from && item.Date < to)
            .Select(item => new
            {
                Article = item.Article != null ? item.Article.Designation : string.Empty,
                Quantity = -item.Quantity
            })
            .ToListAsync(cancellationToken);
        var yearMovementRows = await database.StockMovements.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Date >= from && item.Date < to)
            .Select(item => new
            {
                item.Date,
                item.Quantity,
                Article = item.Article != null ? item.Article.Designation ?? string.Empty : string.Empty
            })
            .ToListAsync(cancellationToken);
        var yearMovements = yearMovementRows
            .Select(item => new StockMovementRow
            {
                Date = item.Date,
                Quantity = item.Quantity,
                Article = item.Article
            })
            .ToList();

        var warehouseRows = StockDashboard.Rank(positions.Select(item => (Label: item.Warehouse, Value: item.Quantity)), int.MaxValue);
        var warehouseByArticle = positions
            .GroupBy(item => item.ArticleId)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(item => item.Quantity).Select(item => item.Warehouse).FirstOrDefault(w => !string.IsNullOrWhiteSpace(w)) ?? "—");

        var belowRows = minimums
            .Where(item => byArticle.GetValueOrDefault(item.Id) < item.MinimumStock)
            .OrderBy(item => byArticle.GetValueOrDefault(item.Id) - item.MinimumStock)
            .Take(8)
            .Select(item => new StockDashboardBelowMinimumRow
            {
                Article = item.Designation ?? string.Empty,
                CurrentStock = byArticle.GetValueOrDefault(item.Id),
                MinimumStock = item.MinimumStock,
                Warehouse = warehouseByArticle.GetValueOrDefault(item.Id, "—")
            })
            .ToList();

        var articleMeta = await database.Articles.AsNoTracking()
            .Include(item => item.Subfamily)!.ThenInclude(sub => sub!.Family)
            .Where(item => item.IsDeleted == false)
            .Select(item => new
            {
                item.Id,
                Family = item.Subfamily != null && item.Subfamily.Family != null
                    ? item.Subfamily.Family.Designation ?? string.Empty
                    : string.Empty,
                Price = item.Price1 != null ? item.Price1.Value : 0m
            })
            .ToListAsync(cancellationToken);
        var familyById = articleMeta.ToDictionary(item => item.Id, item => item.Family);
        var priceById = articleMeta.ToDictionary(item => item.Id, item => item.Price);
        var familyValues = StockDashboard.Rank(
            positions.Select(item =>
            {
                var family = familyById.GetValueOrDefault(item.ArticleId);
                if (string.IsNullOrWhiteSpace(family))
                    family = "—";
                return (Label: family!, Value: item.Quantity * priceById.GetValueOrDefault(item.ArticleId));
            }),
            8,
            includeCountSuffix: false);

        var entries = yearMovements.Where(item => item.Quantity > 0).Sum(item => item.Quantity);

        return new StockDashboardSnapshot
        {
            Year = year,
            BelowMinimum = belowRows.Count == 0
                ? minimums.Count(item => byArticle.GetValueOrDefault(item.Id) < item.MinimumStock)
                : minimums.Count(item => byArticle.GetValueOrDefault(item.Id) < item.MinimumStock),
            UniqueInStock = inStock.Count,
            UniqueSoldInYear = soldInYear,
            UniqueComposedInStock = inStock.Count(item => item.Composed),
            StockValue = stockValue,
            StockEntriesInYear = entries,
            RotationLabel = StockDashboard.RotationLabel(inStock.Count, soldInYear),
            WarehouseTotalQuantity = (decimal)warehouseRows.Sum(item => item.Value),
            FamilyTotalValue = (decimal)familyValues.Sum(item => item.Value),
            Warehouses = warehouseRows,
            TopSold = StockDashboard.Rank(sales.Select(item => (Label: item.Article, Value: item.Quantity)), 8),
            MonthlyMovements = StockDashboard.BuildMonthly(yearMovements),
            BelowMinimumRows = belowRows,
            FamilyValues = familyValues
        };
    }

    public Task<StockModuleAccess> GetModuleAccessAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new StockModuleAccess { HasModule = true });

    public async Task<IReadOnlyList<StockCompositionSlot>> GetCompositionSlotsAsync(Guid warehouseArticleId, Guid articleId, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var links = await database.UniqueArticleCompositions.AsNoTracking()
            .Include(item => item.Child)!.ThenInclude(child => child!.Article)
            .Where(item => item.ParentId == warehouseArticleId && item.ChildId != null)
            .ToListAsync(cancellationToken);
        if (links.Count > 0)
        {
            return links
                .Where(item => item.Child is not null)
                .Select(item => new StockCompositionSlot
                {
                    ArticleId = item.Child!.ArticleId,
                    Article = item.Child.Article?.Designation ?? item.Child.SerialNumber ?? string.Empty,
                    ChildId = item.ChildId,
                    SerialNumber = item.Child.SerialNumber ?? string.Empty
                })
                .ToList();
        }

        var recipe = await database.ArticleCompositions.AsNoTracking()
            .Include(item => item.Child)
            .Where(item => item.ParentId == articleId)
            .ToListAsync(cancellationToken);
        return recipe
            .Select(item => new StockCompositionSlot
            {
                ArticleId = item.ChildId,
                Article = item.Child?.Designation ?? string.Empty
            })
            .ToList();
    }

    public async Task<IReadOnlyList<StockSaleDocumentOption>> LookupSaleDocumentsAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var documents = await database.Documents.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Number != string.Empty)
            .OrderByDescending(item => item.CreatedAt)
            .Take(100)
            .ToListAsync(cancellationToken);
        return documents
            .Select(item => new StockSaleDocumentOption
            {
                CustomerId = item.CustomerId,
                Number = item.Number,
                Label = string.IsNullOrWhiteSpace(item.Customer?.Name) ? item.Number : $"{item.Number} · {item.Customer.Name}"
            })
            .ToList();
    }

    public readonly record struct BulkLocationPlan(bool DeleteSourceWhenEmpty, ArticleSerialNumberStatus DestinationStatus);

    /// <summary>A bulk move keeps the source status and leaves a zero-quantity row in place.</summary>
    public static BulkLocationPlan PlanBulkLocation(ArticleSerialNumberStatus sourceStatus)
        => new(DeleteSourceWhenEmpty: false, sourceStatus);

    public async Task<ListingSaveResult> ChangeLocationAsync(Guid warehouseArticleId, Guid locationId, decimal quantity, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var source = await database.WarehouseArticles.FirstOrDefaultAsync(item => item.Id == warehouseArticleId && item.IsDeleted == false, cancellationToken);
        if (source is null)
        {
            return ListingSaveResult.Fail("Posição de stock não encontrada.");
        }

        if (quantity <= 0)
        {
            return ListingSaveResult.Fail("A quantidade a transferir é inválida.");
        }

        if (source.WarehouseLocationId == locationId)
        {
            return ListingSaveResult.Ok(warehouseArticleId, "Localização sem alterações.");
        }

        // A serial number is one row. FindOrCreate would return this same row (the database
        // still has the old location) and the move would be undone.
        if (string.IsNullOrWhiteSpace(source.SerialNumber) == false)
        {
            var duplicate = await database.WarehouseArticles.AnyAsync(
                item => item.Id != source.Id
                    && item.IsDeleted == false
                    && item.SerialNumber == source.SerialNumber,
                cancellationToken);
            if (duplicate)
            {
                return ListingSaveResult.Fail("Já existe outro artigo com este número de série.");
            }

            source.WarehouseLocationId = locationId;
            source.UpdatedAt = DateTime.Now;
            await database.SaveChangesAsync(cancellationToken);
            return ListingSaveResult.Ok(source.Id, "Localização atualizada.");
        }

        if (quantity > source.Quantity)
        {
            return ListingSaveResult.Fail("A quantidade a transferir é inválida.");
        }

        var destination = await database.WarehouseArticles.FirstOrDefaultAsync(
            item => item.Id != source.Id
                && item.IsDeleted == false
                && item.ArticleId == source.ArticleId
                && item.WarehouseLocationId == locationId
                && (item.SerialNumber == null || item.SerialNumber == string.Empty),
            cancellationToken);
        if (quantity == source.Quantity && destination is null)
        {
            source.WarehouseLocationId = locationId;
            source.UpdatedAt = DateTime.Now;
            await database.SaveChangesAsync(cancellationToken);
            return ListingSaveResult.Ok(source.Id, "Localização atualizada.");
        }

        source.Quantity -= quantity;
        source.UpdatedAt = DateTime.Now;
        var plan = PlanBulkLocation(source.Status);
        if (source.Quantity <= 0 && plan.DeleteSourceWhenEmpty)
        {
            source.IsDeleted = true;
        }

        if (destination is null)
        {
            destination = new WarehouseArticle
            {
                ArticleId = source.ArticleId,
                WarehouseLocationId = locationId,
                Quantity = 0,
                Status = plan.DestinationStatus
            };
            database.WarehouseArticles.Add(destination);
        }

        destination.Quantity += quantity;
        destination.UpdatedAt = DateTime.Now;
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(destination.Id, "Localização atualizada.");
    }

    public async Task<ListingSaveResult> UpdateUniqueArticleAsync(Guid warehouseArticleId, string? serialNumber, IReadOnlyList<Guid>? children, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var item = await database.WarehouseArticles.FirstOrDefaultAsync(row => row.Id == warehouseArticleId && row.IsDeleted == false, cancellationToken);
        if (item is null)
        {
            return ListingSaveResult.Fail("Número de série não encontrado.");
        }

        if (string.IsNullOrWhiteSpace(serialNumber) == false)
        {
            item.SerialNumber = serialNumber.Trim();
        }

        if (children is not null)
        {
            var existing = await database.UniqueArticleCompositions
                .Where(row => row.ParentId == warehouseArticleId)
                .ToListAsync(cancellationToken);
            database.UniqueArticleCompositions.RemoveRange(existing);
            foreach (var childId in children.Distinct())
            {
                database.UniqueArticleCompositions.Add(new UniqueArticleComposition
                {
                    ParentId = warehouseArticleId,
                    ChildId = childId
                });
            }
        }

        item.UpdatedAt = DateTime.Now;
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(warehouseArticleId, "Artigo único atualizado.");
    }

    public async Task<ListingSaveResult> ExchangeUniqueArticleAsync(Guid returnedId, Guid exchangeId, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var returned = await database.WarehouseArticles.FirstOrDefaultAsync(item => item.Id == returnedId && item.IsDeleted == false, cancellationToken);
        var exchange = await database.WarehouseArticles.FirstOrDefaultAsync(item => item.Id == exchangeId && item.IsDeleted == false, cancellationToken);
        if (returned is null || exchange is null)
        {
            return ListingSaveResult.Fail("Artigos da troca não encontrados.");
        }

        if (exchange.Status != ArticleSerialNumberStatus.Available)
        {
            return ListingSaveResult.Fail("O artigo de troca tem de estar disponível.");
        }

        returned.Status = ArticleSerialNumberStatus.Returned;
        returned.UpdatedAt = DateTime.Now;
        exchange.Status = ArticleSerialNumberStatus.Sold;
        exchange.UpdatedAt = DateTime.Now;
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(exchangeId, "Troca registada.");
    }

    public async Task<ListingSaveResult> DeleteSerialAsync(Guid warehouseArticleId, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var item = await database.WarehouseArticles.FirstOrDefaultAsync(row => row.Id == warehouseArticleId && row.IsDeleted == false, cancellationToken);
        if (item is null)
        {
            return ListingSaveResult.Fail("Número de série não encontrado.");
        }

        if (item.Status == ArticleSerialNumberStatus.Sold)
        {
            return ListingSaveResult.Fail("Não é possível apagar um número de série vendido.");
        }

        if (item.Quantity != 0)
        {
            database.StockMovements.Add(new StockMovement
            {
                ArticleId = item.ArticleId,
                WarehouseLocationId = item.WarehouseLocationId,
                SerialNumber = item.SerialNumber,
                Quantity = -item.Quantity,
                Date = DateTime.Now,
                DocumentNumber = $"ST{DateTime.Now:yyyyMMddHHmmss}",
                Notes = "Anulação de número de série"
            });
            item.Quantity = 0;
        }

        item.IsDeleted = true;
        item.UpdatedAt = DateTime.Now;
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(warehouseArticleId, "Número de série removido.");
    }

    public async Task<IReadOnlyList<StockSerialChoice>> SearchAvailableSerialsAsync(string? search, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var term = search?.Trim();
        var query = database.WarehouseArticles.AsNoTracking()
            .Where(item => item.IsDeleted == false
                && item.Status == ArticleSerialNumberStatus.Available
                && item.SerialNumber != null
                && item.SerialNumber != "");
        var rows = await query
            .Include(item => item.Article)
            .OrderBy(item => item.SerialNumber)
            .Select(item => new StockSerialChoice
            {
                ArticleId = item.ArticleId,
                Code = item.Article != null ? item.Article.Code : string.Empty,
                Designation = item.Article != null ? item.Article.Designation ?? string.Empty : string.Empty,
                SerialNumber = item.SerialNumber ?? string.Empty
            })
            .ToListAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(term) == false)
        {
            rows = rows
                .Where(item => TextSearch.ContainsAny(term, item.SerialNumber, item.Code, item.Designation))
                .ToList();
        }

        return rows.Take(80).ToList();
    }

    public async Task<IReadOnlyList<LookupOption>> GetAvailableSerialsAsync(Guid articleId, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.WarehouseArticles.AsNoTracking()
            .Where(item => item.IsDeleted == false &&
                           item.ArticleId == articleId &&
                           item.Status == ArticleSerialNumberStatus.Available &&
                           string.IsNullOrEmpty(item.SerialNumber) == false)
            .OrderBy(item => item.SerialNumber)
            .Select(item => new LookupOption
            {
                Id = item.Id,
                Label = item.SerialNumber!,
                Meta = item.WarehouseLocationId.ToString()
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<StockPageResult<StockWarehouseRow>> GetWarehouseArticlesAsync(StockPageRequest request, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var query = database.WarehouseArticles.AsNoTracking()
            .Include(item => item.Article)
            .Include(item => item.WarehouseLocation)!.ThenInclude(location => location!.Warehouse)
            .Where(item => item.IsDeleted == false && item.Quantity != 0);

        if (request.ArticleId is Guid articleId)
        {
            query = query.Where(item => item.ArticleId == articleId);
        }

        var pageSize = Math.Max(1, request.PageSize);
        var page = Math.Max(1, request.Page);
        List<WarehouseArticle> items;
        int totalCount;
        if (string.IsNullOrWhiteSpace(request.Search))
        {
            totalCount = await query.CountAsync(cancellationToken);
            items = await query
                .OrderBy(item => item.Article!.Designation)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);
        }
        else
        {
            var search = request.Search.Trim();
            var matched = (await query
                .OrderBy(item => item.Article!.Designation)
                .ToListAsync(cancellationToken))
                .Where(item => TextSearch.ContainsAny(
                    search,
                    item.Article?.Designation,
                    item.SerialNumber,
                    item.WarehouseLocation?.Designation))
                .ToList();
            totalCount = matched.Count;
            items = matched
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();
        }

        return new StockPageResult<StockWarehouseRow>
        {
            Page = page,
            TotalCount = totalCount,
            TotalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize)),
            Items = items.Select(item => new StockWarehouseRow
            {
                Id = item.Id,
                ArticleId = item.ArticleId,
                Article = item.Article?.Designation ?? string.Empty,
                SerialNumber = item.SerialNumber ?? string.Empty,
                WarehouseId = item.WarehouseLocation?.WarehouseId ?? Guid.Empty,
                Warehouse = item.WarehouseLocation?.Warehouse?.Designation ?? string.Empty,
                LocationId = item.WarehouseLocationId,
                Location = item.WarehouseLocation?.Designation ?? string.Empty,
                Quantity = item.Quantity,
                Status = StatusLabel(item.Status)
            }).ToList()
        };
    }

    public async Task<IReadOnlyList<StockLocationOption>> GetLocationsAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.WarehouseLocations.AsNoTracking()
            .Include(item => item.Warehouse)
            .Where(item => item.IsDeleted == false)
            .OrderBy(item => item.Warehouse!.Designation)
            .ThenBy(item => item.Designation)
            .Select(item => new StockLocationOption
            {
                Id = item.Id,
                WarehouseId = item.WarehouseId,
                Warehouse = item.Warehouse != null ? item.Warehouse.Designation : string.Empty,
                Designation = item.Designation,
                IsDefault = item.IsDefault
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LookupOption>> LookupArticlesAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var rows = await database.Articles.AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .OrderBy(item => item.Code)
            .Select(item => new { item.Id, item.Code, item.Designation, item.Barcode, item.SubfamilyId })
            .ToListAsync(cancellationToken);
        return rows
            .Select(item => LookupOption.FromArticle(item.Id, item.Code, item.Designation, item.Barcode, item.SubfamilyId))
            .ToList();
    }

    public async Task<IReadOnlyList<LookupOption>> LookupSuppliersAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.Customers.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Supplier)
            .OrderBy(item => item.Name)
            .Select(item => new LookupOption
            {
                Id = item.Id,
                Label = item.Name ?? item.FiscalNumber ?? item.Id.ToString()
            })
            .ToListAsync(cancellationToken);
    }

    private static async Task ApplyMovementAsync(LogicPOSDbContext database, StockMovementCreateRequest request, CancellationToken cancellationToken)
    {
        var defaultLocation = await ResolveDefaultLocationAsync(database, cancellationToken);
        foreach (var line in request.Items)
        {
            var locationId = line.WarehouseLocationId ?? defaultLocation;
            if (locationId is null)
            {
                throw new BusinessException("Não há localização de armazém disponível.");
            }

            var serial = string.IsNullOrWhiteSpace(line.SerialNumber) ? null : line.SerialNumber.Trim();
            if (string.IsNullOrWhiteSpace(serial) == false && line.Quantity > 0)
            {
                var exists = await database.WarehouseArticles.AsNoTracking()
                    .AnyAsync(item => item.IsDeleted == false && item.SerialNumber == serial, cancellationToken);
                if (exists)
                {
                    throw new BusinessException($"O número de série {serial} já existe.");
                }
            }

            database.StockMovements.Add(new StockMovement
            {
                CustomerId = request.SupplierId == Guid.Empty ? null : request.SupplierId,
                ArticleId = line.ArticleId,
                SerialNumber = serial,
                WarehouseLocationId = locationId,
                DocumentNumber = request.DocumentNumber,
                Quantity = line.Quantity,
                Price = line.Price,
                Date = request.Date,
                Notes = request.Notes,
                ExternalDocument = request.ExternalDocument
            });

            var stock = await FindOrCreateWarehouseArticleAsync(database, line.ArticleId, locationId.Value, serial, cancellationToken);
            stock.Quantity += line.Quantity;
            if (string.IsNullOrWhiteSpace(serial) == false)
            {
                stock.Status = line.Quantity < 0 ? ArticleSerialNumberStatus.Sold : ArticleSerialNumberStatus.Available;
                stock.Quantity = line.Quantity < 0 ? 0 : 1;
            }

            stock.UpdatedAt = DateTime.Now;
        }

        await database.SaveChangesAsync(cancellationToken);
    }

    private static async Task<WarehouseArticle> FindOrCreateWarehouseArticleAsync(
        LogicPOSDbContext database,
        Guid articleId,
        Guid locationId,
        string? serialNumber,
        CancellationToken cancellationToken)
    {
        WarehouseArticle? stock;
        if (string.IsNullOrWhiteSpace(serialNumber) == false)
        {
            stock = await database.WarehouseArticles
                .FirstOrDefaultAsync(item =>
                    item.IsDeleted == false &&
                    item.ArticleId == articleId &&
                    item.SerialNumber == serialNumber, cancellationToken);
        }
        else
        {
            stock = await database.WarehouseArticles
                .FirstOrDefaultAsync(item =>
                    item.IsDeleted == false &&
                    item.ArticleId == articleId &&
                    item.WarehouseLocationId == locationId &&
                    (item.SerialNumber == null || item.SerialNumber == string.Empty), cancellationToken);
        }

        if (stock is not null)
        {
            return stock;
        }

        stock = new WarehouseArticle
        {
            ArticleId = articleId,
            WarehouseLocationId = locationId,
            SerialNumber = serialNumber,
            Quantity = 0,
            Status = string.IsNullOrWhiteSpace(serialNumber)
                ? ArticleSerialNumberStatus.None
                : ArticleSerialNumberStatus.Available
        };
        database.WarehouseArticles.Add(stock);
        return stock;
    }

    private static async Task<Guid?> ResolveDefaultLocationAsync(LogicPOSDbContext database, CancellationToken cancellationToken)
    {
        var location = await database.WarehouseLocations.AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .OrderByDescending(item => item.IsDefault)
            .ThenBy(item => item.Designation)
            .FirstOrDefaultAsync(cancellationToken);
        return location?.Id;
    }

    private static async Task<Guid> ResolveSupplierAsync(LogicPOSDbContext database, CancellationToken cancellationToken)
    {
        var supplier = await database.Customers.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Supplier)
            .OrderBy(item => item.Name)
            .FirstOrDefaultAsync(cancellationToken);
        return supplier?.Id ?? Guid.Empty;
    }

    private static string StatusLabel(ArticleSerialNumberStatus status) => status switch
    {
        ArticleSerialNumberStatus.Available => "Disponível",
        ArticleSerialNumberStatus.Sold => "Vendido",
        ArticleSerialNumberStatus.Exchanged => "Trocado",
        ArticleSerialNumberStatus.Returned => "Devolvido",
        _ => "Nenhum"
    };

}
