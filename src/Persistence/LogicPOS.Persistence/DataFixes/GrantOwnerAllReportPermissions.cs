using LogicPOS.Domain.Entities;
using LogicPOS.Persistence.Database;

namespace LogicPOS.Persistence.DataFixes;

/// <summary>
/// One-off grant of every report permission (token prefix <see cref="ReportTokenPrefix"/>) to the Owner profile
/// on existing databases. Runs only when its marker migration was pending, so a later revoke is never undone.
/// PermissionProfiles has no unique index on (UserProfileId, PermissionItemId) and revokes are hard deletes,
/// so every existing row for the pair is inspected before deciding to update, restore or insert.
/// </summary>
public static class GrantOwnerAllReportPermissions
{
    public const string MigrationId = "20261209120000_GrantOwnerAllReportPermissions";

    public const string ReportTokenPrefix = "REPORT_";

    public static readonly Guid OwnerProfileId = Guid.Parse("1626e21f-75e6-429e-b0ac-edb755e733c2");

    /// <summary>No-op SQL recorded in __EFMigrationsHistory; granting runs in <see cref="Apply"/>.</summary>
    public const string HistoryMarkerSql = "SELECT 1;";

    /// <summary>
    /// Grants missing, revoked or soft-deleted report links to the Owner profile and returns how many changed.
    /// Does nothing when the profile does not exist. <paramref name="ownerProfileId"/> is for tests.
    /// </summary>
    public static int Apply(LogicPOSDbContext database, Guid? ownerProfileId = null)
    {
        ArgumentNullException.ThrowIfNull(database);

        var profileId = ownerProfileId ?? OwnerProfileId;
        if (database.UserProfiles.Any(profile => profile.Id == profileId && profile.IsDeleted == false) == false)
        {
            return 0;
        }

        // Filter in memory with an ordinal compare: LIKE treats '_' as a wildcard and collation varies by provider.
        var reportItemIds = database.PermissionItems
            .Where(item => item.IsDeleted == false)
            .Select(item => new { item.Id, item.Token })
            .AsEnumerable()
            .Where(item => item.Token != null && item.Token.StartsWith(ReportTokenPrefix, StringComparison.Ordinal))
            .Select(item => item.Id)
            .ToList();

        if (reportItemIds.Count == 0)
        {
            return 0;
        }

        var linksByItem = database.PermissionProfiles
            .Where(link => link.UserProfileId == profileId)
            .AsEnumerable()
            .Where(link => reportItemIds.Contains(link.PermissionItemId))
            .GroupBy(link => link.PermissionItemId)
            .ToDictionary(group => group.Key, group => group.ToList());

        var changed = 0;
        foreach (var itemId in reportItemIds)
        {
            if (linksByItem.TryGetValue(itemId, out var links) == false)
            {
                database.PermissionProfiles.Add(new PermissionProfile
                {
                    Id = Guid.NewGuid(),
                    Granted = true,
                    UserProfileId = profileId,
                    PermissionItemId = itemId
                });
                changed++;
                continue;
            }

            if (links.Any(link => link.IsDeleted == false && link.Granted))
            {
                continue;
            }

            var live = links.Where(link => link.IsDeleted == false).ToList();
            if (live.Count > 0)
            {
                live.ForEach(link => link.Granted = true);
                changed++;
                continue;
            }

            var restored = links[0];
            restored.IsDeleted = false;
            restored.DeletedAt = default;
            restored.Granted = true;
            changed++;
        }

        if (changed > 0)
        {
            database.SaveChanges();
        }

        return changed;
    }
}
