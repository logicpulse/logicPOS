using LogicPOS.Application.Features.Company;
using LogicPOS.Application.Features.Finance.Customers;
using LogicPOS.Application.Features.Finance.Documents;
using LogicPOS.Application.Features.Reports.Customers.CurrentAccount;
using LogicPOS.Persistence.Database;
using LogicPOS.Shared.Features.Company;
using Microsoft.EntityFrameworkCore;
using RptCustomers = LogicPOS.Application.Features.Reports.Customers;

namespace LogicPOS.Persistence.Features.Reports.Customers.CurrentAccount;

/// <summary>Single source of the detailed current-account statement for the API and the local report service.</summary>
public class CurrentAccountReportDataBuilder : ICurrentAccountReportDataBuilder
{
    private readonly LogicPOSDbContext _database;
    private readonly ICompanyInformationService _companyInfoService;
    private readonly ICustomerOutstandingBalanceService _balanceService;

    public CurrentAccountReportDataBuilder(
        LogicPOSDbContext database,
        ICompanyInformationService? companyInfoService,
        ICustomerOutstandingBalanceService balanceService)
    {
        _database = database;
        _companyInfoService = companyInfoService ?? EmptyCompany.Instance;
        _balanceService = balanceService;
    }

    public async Task<CurrentAccountReportData?> BuildAsync(
        DateTime start,
        DateTime end,
        Guid? customerId,
        CancellationToken ct = default,
        bool includeInvoiceReceipts = false,
        bool includeCancelled = false)
    {
        var selectedId = customerId is Guid id && id != Guid.Empty ? id : (Guid?)null;
        var customer = selectedId is Guid customerKey
            ? await _database.Customers!.Where(item => item.Id == customerKey)
                .Select(item => new RptCustomers.Customer
                {
                    CreatedAt = item.CreatedAt,
                    Code = item.Code,
                    Name = item.Name,
                    FiscalNumber = item.FiscalNumber,
                    Discount = item.Discount,
                    Telephone = item.Phone,
                    Type = item.CustomerType!.Designation,
                    TypeCode = item.CustomerType!.Code
                })
                .FirstOrDefaultAsync(ct)
            : null;

        if (selectedId is not null && customer is null)
        {
            return null;
        }

        var data = new CurrentAccountReportData
        {
            Company = await _companyInfoService.GetCompanyInformationAsync(ct),
            StartDate = DateOnly.FromDateTime(start),
            EndDate = DateOnly.FromDateTime(end),
            ListsAllCustomers = selectedId is null,
            Customer = customer ?? new RptCustomers.Customer
            {
                Code = string.Empty,
                Name = string.Empty,
                FiscalNumber = string.Empty,
                Type = string.Empty,
                TypeCode = string.Empty
            }
        };

        if (selectedId is Guid balanceId)
        {
            // The balance service returns credit minus debit; the statement prints debit minus credit.
            data.CustomerBalance = -(await _balanceService.GetLifetimeBalanceAsync(balanceId, ct)).Balance;
        }

        var documents = _database.Documents!.AsQueryable();
        if (selectedId is Guid documentCustomerId)
        {
            documents = documents.Where(item => item.CustomerId == documentCustomerId);
        }

        var periodDocuments = documents
            .ApplyDateFilter(start, end)
            .ApplySalesInvoicesFilter();
        if (includeCancelled == false)
        {
            periodDocuments = periodDocuments.Where(item => item.Status != "A");
        }

        var periodDocumentTransactions = await periodDocuments
            .Where(item => item.Type == "NC" || item.Type == "FT" || item.Type == "ND"
                || (includeInvoiceReceipts && (item.Type == "FR" || item.Type == "FS")))
            .Select(item => new Transaction
            {
                DocumentType = item.Type,
                DocumentId = item.Id,
                Date = item.CreatedAt,
                DocumentNumber = item.Number,
                Designation = item.Series!.DocumentType!.Designation,
                References = item.Notes,
                CustomerId = item.CustomerId,
                CustomerName = item.Customer.Name,
                IsCancelled = item.Status == "A",
                Debit = (item.Type == "FT" || item.Type == "ND" || item.Type == "FR" || item.Type == "FS") ? item.TotalFinal : 0,
                Credit = (item.Type == "NC" || item.Type == "FR" || item.Type == "FS") ? item.TotalFinal : 0
            })
            .ToListAsync(ct);

        var periodStart = start.Date;
        var periodEnd = end.Date.AddDays(1).AddTicks(-1);
        var payments = _database.Payments!
            .AsNoTracking()
            .Where(item => includeCancelled || item.Receipt!.Status != "A")
            .Where(item => item.Receipt!.CreatedAt >= periodStart && item.Receipt!.CreatedAt <= periodEnd);
        if (selectedId is Guid paymentCustomerId)
        {
            payments = payments.Where(item => item.Document!.CustomerId == paymentCustomerId);
        }

        var periodPaymentLineTransactions = await payments
            .Select(item => new Transaction
            {
                Date = item.Receipt!.CreatedAt,
                DocumentNumber = item.Receipt.RefNo,
                Designation = "Recibo",
                References = item.Document!.Number,
                RelatedDocuments = item.Document!.Number,
                CustomerId = item.Document.CustomerId,
                CustomerName = item.Document.Customer.Name,
                IsCancelled = item.Receipt!.Status == "A",
                Credit = item.CreditAmount,
                Debit = item.DebitAmount,
                DocumentType = "RC"
            })
            .ToListAsync(ct);

        periodDocumentTransactions.AddRange(periodPaymentLineTransactions);
        var transactions = data.ListsAllCustomers
            ? periodDocumentTransactions
                .OrderBy(item => item.CustomerName)
                .ThenBy(item => item.Date)
                .ThenBy(item => item.DocumentNumber)
                .ToList()
            : periodDocumentTransactions.OrderBy(item => item.Date).ThenBy(item => item.DocumentNumber).ToList();

        data.Transactions = transactions;
        await AppendDocumentReferencesAsync(transactions, ct);

        var openings = await OpeningByCustomerAsync(selectedId, start, includeInvoiceReceipts, ct);
        data.OpeningBalance = selectedId is null
            ? 0m
            : openings.Values.Sum(item => item.Balance);
        data.Sections = BuildSections(transactions, openings);

        var counted = data.Transactions.Where(item => item.IsCancelled == false).ToList();
        data.PeriodTotalCredit = counted.Sum(item => item.Credit);
        data.PeriodTotalDebit = counted.Sum(item => item.Debit);
        data.PeriodTotalBalance = data.PeriodTotalDebit - data.PeriodTotalCredit;
        return data;
    }

    private async Task<Dictionary<Guid, (string Name, decimal Balance)>> OpeningByCustomerAsync(
        Guid? customerId, DateTime start, bool includeInvoiceReceipts, CancellationToken ct)
    {
        var periodStart = start.Date;
        var documents = _database.Documents!.AsQueryable();
        if (customerId is Guid documentCustomerId)
        {
            documents = documents.Where(item => item.CustomerId == documentCustomerId);
        }

        var documentRows = await documents
            .Where(item => item.CreatedAt < periodStart)
            .ApplyActiveSalesInvoicesFilter()
            .Where(item => item.Type == "FT" || item.Type == "ND" || item.Type == "NC"
                || (includeInvoiceReceipts && (item.Type == "FS" || item.Type == "FR")))
            .Select(item => new
            {
                item.CustomerId,
                Name = item.Customer.Name,
                item.Type,
                item.TotalFinal
            })
            .ToListAsync(ct);

        var payments = _database.Payments!
            .AsNoTracking()
            .Where(item => item.Receipt!.Status != "A")
            .Where(item => item.Receipt!.CreatedAt < periodStart);
        if (customerId is Guid paymentCustomerId)
        {
            payments = payments.Where(item => item.Document!.CustomerId == paymentCustomerId);
        }

        var paymentRows = await payments
            .Select(item => new
            {
                CustomerId = item.Document!.CustomerId,
                Name = item.Document.Customer.Name,
                item.CreditAmount,
                item.DebitAmount
            })
            .ToListAsync(ct);

        var totals = new Dictionary<Guid, (string Name, decimal Debit, decimal Credit)>();
        foreach (var row in documentRows)
        {
            var debit = row.Type is "FT" or "ND" or "FS" or "FR" ? row.TotalFinal : 0m;
            var credit = row.Type is "NC" or "FS" or "FR" ? row.TotalFinal : 0m;
            AddOpening(totals, row.CustomerId, row.Name, debit, credit);
        }

        foreach (var row in paymentRows)
        {
            AddOpening(totals, row.CustomerId, row.Name, row.DebitAmount, row.CreditAmount);
        }

        return totals.ToDictionary(
            item => item.Key,
            item => (item.Value.Name, item.Value.Debit - item.Value.Credit));
    }

    private static void AddOpening(
        Dictionary<Guid, (string Name, decimal Debit, decimal Credit)> totals,
        Guid customerId,
        string? name,
        decimal debit,
        decimal credit)
    {
        if (totals.TryGetValue(customerId, out var current))
        {
            totals[customerId] = (
                string.IsNullOrEmpty(current.Name) ? name ?? string.Empty : current.Name,
                current.Debit + debit,
                current.Credit + credit);
            return;
        }

        totals[customerId] = (name ?? string.Empty, debit, credit);
    }

    private static List<CurrentAccountCustomerSection> BuildSections(
        List<Transaction> transactions,
        Dictionary<Guid, (string Name, decimal Balance)> openings)
    {
        var sections = new Dictionary<Guid, CurrentAccountCustomerSection>();
        foreach (var opening in openings)
        {
            sections[opening.Key] = new CurrentAccountCustomerSection
            {
                CustomerId = opening.Key,
                CustomerName = opening.Value.Name,
                OpeningBalance = opening.Value.Balance
            };
        }

        foreach (var transaction in transactions)
        {
            if (sections.TryGetValue(transaction.CustomerId, out var section) == false)
            {
                section = new CurrentAccountCustomerSection
                {
                    CustomerId = transaction.CustomerId,
                    CustomerName = transaction.CustomerName
                };
                sections[transaction.CustomerId] = section;
            }

            if (string.IsNullOrEmpty(section.CustomerName))
            {
                section.CustomerName = transaction.CustomerName;
            }

            section.Transactions.Add(transaction);
        }

        foreach (var section in sections.Values)
        {
            var running = section.OpeningBalance;
            foreach (var transaction in section.Transactions)
            {
                if (transaction.IsCancelled == false)
                {
                    running += transaction.Debit - transaction.Credit;
                }

                transaction.Balance = running;
            }

            section.TotalDebit = section.Transactions.Where(item => item.IsCancelled == false).Sum(item => item.Debit);
            section.TotalCredit = section.Transactions.Where(item => item.IsCancelled == false).Sum(item => item.Credit);
            section.FinalBalance = running;
        }

        return sections.Values
            .OrderBy(item => item.CustomerName)
            .ThenBy(item => item.CustomerId)
            .ToList();
    }

    private async Task AppendDocumentReferencesAsync(List<Transaction> transactions, CancellationToken ct)
    {
        List<Guid> documentIds = transactions
            .Where(item => item.DocumentId.HasValue)
            .Select(item => item.DocumentId!.Value)
            .ToList();
        if (documentIds.Count == 0)
        {
            return;
        }

        var relationDict = await GetDocumentsRelationsAsync(documentIds, ct);
        foreach (var transaction in transactions.Where(item => item.DocumentId.HasValue))
        {
            if (relationDict.TryGetValue(transaction.DocumentId!.Value, out var relatedDocs) && relatedDocs is { Count: > 0 })
            {
                transaction.RelatedDocuments = string.Join(", ", relatedDocs.Distinct());
                transaction.References = $"{transaction.References} {string.Join(", ", relatedDocs)}".Trim();
            }
        }
    }

    private async Task<Dictionary<Guid, List<string>>> GetDocumentsRelationsAsync(
        IEnumerable<Guid> documentIds,
        CancellationToken ct)
    {
        var ids = documentIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var children = await _database.Documents!
            .AsNoTracking()
            .Where(doc => doc.ParentId != null && ids.Contains(doc.ParentId.Value))
            .Select(doc => new { ParentId = doc.ParentId!.Value, doc.Number })
            .ToListAsync(ct);

        var origins = await _database.Documents!
            .AsNoTracking()
            .Where(doc => ids.Contains(doc.Id) && doc.ParentId != null)
            .Select(doc => new { doc.Id, ParentId = doc.ParentId!.Value })
            .ToListAsync(ct);

        var parentIds = origins.Select(item => item.ParentId).Distinct().ToList();
        var parentNumbers = parentIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _database.Documents!
                .AsNoTracking()
                .Where(doc => parentIds.Contains(doc.Id))
                .Select(doc => new { doc.Id, doc.Number })
                .ToDictionaryAsync(doc => doc.Id, doc => doc.Number, ct);

        var payments = await _database.Payments!
            .AsNoTracking()
            .Where(payment => ids.Contains(payment.DocumentId))
            .Select(payment => new { payment.DocumentId, RefNo = payment.Receipt!.RefNo })
            .ToListAsync(ct);

        var childrenByParent = children
            .GroupBy(item => item.ParentId)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Number).ToList());
        var paymentsByDocument = payments
            .GroupBy(item => item.DocumentId)
            .ToDictionary(group => group.Key, group => group.Select(item => item.RefNo).ToList());
        var originByDocument = origins.ToDictionary(item => item.Id, item => item.ParentId);

        var result = new Dictionary<Guid, List<string>>();
        foreach (var id in ids)
        {
            var related = new List<string>();
            if (childrenByParent.TryGetValue(id, out var childNumbers))
            {
                related.AddRange(childNumbers.Where(number => string.IsNullOrWhiteSpace(number) == false));
            }

            if (originByDocument.TryGetValue(id, out var parentId) &&
                parentNumbers.TryGetValue(parentId, out var originNumber))
            {
                related.Add(originNumber);
            }

            if (paymentsByDocument.TryGetValue(id, out var receiptNumbers))
            {
                related.AddRange(receiptNumbers.Where(number => string.IsNullOrWhiteSpace(number) == false));
            }

            result[id] = related;
        }

        return result;
    }

    private sealed class EmptyCompany : ICompanyInformationService
    {
        public static readonly EmptyCompany Instance = new();

        public Task<CompanyInformation> GetCompanyInformationAsync(CancellationToken ct = default) =>
            Task.FromResult(new CompanyInformation());
    }
}
