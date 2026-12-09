using LogicPOS.Application.Features.System.Users;

namespace LogicPOS.Core.BackOffice;

/// <summary>
/// Report key → permission token a profile needs to see that report in the reports menu.
/// Reports without an entry are only gated by the reports menu access itself.
/// </summary>
public static class ReportAccess
{
    private static readonly Dictionary<string, string> RequiredPermissions = new(StringComparer.Ordinal)
    {
        ["receipts-list"] = UserProfilePermissions.Reports.REPORT_RECEIPTS_LIST,
    };

    public static string? RequiredPermission(string reportKey)
        => RequiredPermissions.TryGetValue(reportKey, out var token) ? token : null;

    public static IReadOnlyList<ReportDefinition> Visible(IEnumerable<ReportDefinition> catalog, Func<string, bool> allows)
        => catalog
            .Where(report => RequiredPermission(report.Key) is not { } token || allows(token))
            .ToList();
}
