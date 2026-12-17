namespace LogicPOS.Core.BackOffice;

public interface IDashboardBillingService
{
    Task<DashboardFilterOptions> LoadFilterOptionsAsync(CancellationToken cancellationToken = default);

    Task<DashboardBillingOverview> GetOverviewAsync(
        DashboardBillingQuery query,
        CancellationToken cancellationToken = default);
}

public interface IBackOfficeListingService
{
    IReadOnlyList<string> PageTitles();

    string ResolveTitle(string title);

    bool HasPage(string title);

    Task<ListingSnapshot> QueryAsync(string title, string? search = null, string? mode = null, CancellationToken cancellationToken = default, Guid? customerId = null, DateTime? periodStart = null, DateTime? periodEnd = null);

    Task<IReadOnlyList<ListingField>> LoadFieldsAsync(string title, Guid? id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LookupOption>> LookupAsync(string typeName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Código-postal auxiliar search for address prefill (ZipCode / Locality / City text).
    /// </summary>
    Task<IReadOnlyList<PostalLocalityMatch>> SearchPostalLocalitiesAsync(
        Guid countryId,
        string search,
        int take = 25,
        Finance.Postal.PostalSearchTrigger trigger = Finance.Postal.PostalSearchTrigger.Explicit,
        CancellationToken cancellationToken = default);

    /// <summary>Same search, using the company country from the database.</summary>
    Task<IReadOnlyList<PostalLocalityMatch>> SearchCompanyPostalLocalitiesAsync(
        string search,
        int take = 25,
        Finance.Postal.PostalSearchTrigger trigger = Finance.Postal.PostalSearchTrigger.Explicit,
        CancellationToken cancellationToken = default);

    Task<ListingSaveResult> SaveAsync(string title, Guid? id, IReadOnlyDictionary<string, string> fields, CancellationToken cancellationToken = default);

    Task<ListingSaveResult> DeleteAsync(string title, Guid id, CancellationToken cancellationToken = default);

    Task<ListingSaveResult> RunActionAsync(string action, Guid? id, string? extra, CancellationToken cancellationToken = default);

    Task<ListingSaveResult> UndoReceiptAsync(Guid receiptId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Preference parameter value by token (e.g. PATH_SAFTPT). Null when missing.
    /// </summary>
    Task<string?> GetPreferenceValueAsync(string token, CancellationToken cancellationToken = default);

    /// <summary>
    /// Menu titles the signed-in user may open. Null means the menu stays fully available.
    /// </summary>
    Task<IReadOnlyCollection<string>?> AllowedMenuTitlesAsync(CancellationToken cancellationToken = default);
}
