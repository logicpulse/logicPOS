using System.Text.Json;
using LogicPOS.Domain.Entities;
using LogicPOS.Persistence.Database;
using Microsoft.Extensions.Logging;

namespace LogicPOS.Persistence.Entities.System.Users.Permissions.Items;

public static class PermissionItemsSeeder
{
    public static bool SeedData(LogicPOSDbContext database, DatabaseSettings dbSettings, ILogger logger)
    {
        logger.LogInformation("Seeding permission items");
        string seedFilePath = Path.Combine(dbSettings.SeedPath!, "permissionitems.json");
        if (File.Exists(seedFilePath) == false)
        {
            logger.LogError("Permission items seed file not found.");
            return false;
        }

        try
        {
            List<PermissionItem>? permissionItems = JsonSerializer.Deserialize<List<PermissionItem>>(File.ReadAllText(seedFilePath));
            if (permissionItems is null)
            {
                logger.LogError("Permission items seed file is empty.");
                return false;
            }
            database.PermissionItems.AddRange(permissionItems);
            database.SaveChanges();
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error while seeding permission items");
            return false;
        }

        logger.LogInformation("Permission items seeded successfully");
        return true;
    }
    
    public static bool SeedNewData(LogicPOSDbContext database, DatabaseSettings dbSettings, ILogger logger)
    {
        logger.LogInformation("Seeding new permission items");
        string seedFilePath = Path.Combine(dbSettings.SeedPath!, "permissionitems.json");
        if (File.Exists(seedFilePath) == false)
        {
            logger.LogError("Permission items seed file not found.");
            return false;
        }

        try
        {
            var seedFileContent = File.ReadAllText(seedFilePath);
            List<PermissionItem>? seedPermissionItems = JsonSerializer.Deserialize<List<PermissionItem>>(seedFileContent);
            if (seedPermissionItems is null)
            {
                logger.LogError("Permission items seed file is empty.");
                return false;
            }
            
            string[] existentTokens = database.PermissionItems.Select(x => x.Token).ToArray();

            var newPermissionItems = seedPermissionItems.Where(x => !existentTokens.Contains(x.Token)).ToList();

            if (newPermissionItems.Count == 0)
            {
                logger.LogInformation("No new permission items detected");
                return true;
            }

            logger.LogInformation("Detected {NewPermissionItemsCount} new permission items: {Items}",
                newPermissionItems.Count, newPermissionItems.Select(x => x.Token).ToArray());
            
            database.PermissionItems.AddRange(newPermissionItems);

            var newTokens = newPermissionItems.Select(x => x.Token).ToHashSet(StringComparer.Ordinal);
            var grantRules = JsonSerializer.Deserialize<List<PermissionItemSeedGrant>>(seedFileContent)?
                .Where(x => newTokens.Contains(x.Token)
                            && (x.InheritGrantFrom is { Length: > 0 } || x.GrantToProfiles is { Length: > 0 }))
                .ToList() ?? [];
            GrantNewPermissions(database, newPermissionItems, grantRules, logger);

            database.SaveChanges();
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error while seeding new permission items");
            return false;
        }

        logger.LogInformation("New permission items seeded successfully");
        return true;
    }

    /// <summary>
    /// A new item declaring <c>InheritGrantFrom</c> in the seed is granted to every profile that already
    /// holds one of those permissions, so existing profiles keep access after an upgrade.
    /// A new item declaring <c>GrantToProfiles</c> is also granted to those profiles, when they exist.
    /// Runs only when the item is first inserted, so a later revoke is never undone.
    /// </summary>
    private static void GrantNewPermissions(
        LogicPOSDbContext database,
        IReadOnlyList<PermissionItem> newPermissionItems,
        IReadOnlyList<PermissionItemSeedGrant> grantRules,
        ILogger logger)
    {
        foreach (var rule in grantRules)
        {
            var item = newPermissionItems.First(x => x.Token == rule.Token);
            var sourceTokens = rule.InheritGrantFrom ?? [];
            var profileIds = sourceTokens.Length == 0
                ? new List<Guid>()
                : database.PermissionProfiles
                    .Where(link => link.Granted
                        && link.IsDeleted == false
                        && link.PermissionItem != null
                        && link.PermissionItem.IsDeleted == false
                        && sourceTokens.Contains(link.PermissionItem.Token))
                    .Select(link => link.UserProfileId)
                    .Distinct()
                    .ToList();

            var explicitProfileIds = rule.GrantToProfiles ?? [];
            if (explicitProfileIds.Length > 0)
            {
                // Only profiles that exist; the union below keeps one grant per profile.
                profileIds.AddRange(database.UserProfiles
                    .Where(profile => explicitProfileIds.Contains(profile.Id))
                    .Select(profile => profile.Id)
                    .ToList());
            }

            var alreadyLinked = database.PermissionProfiles
                .Where(link => link.PermissionItemId == item.Id)
                .Select(link => link.UserProfileId)
                .ToHashSet();

            var grants = profileIds
                .Distinct()
                .Where(profileId => alreadyLinked.Contains(profileId) == false)
                .Select(profileId => new PermissionProfile
                {
                    Id = Guid.NewGuid(),
                    Granted = true,
                    UserProfileId = profileId,
                    PermissionItemId = item.Id
                })
                .ToList();

            if (grants.Count == 0)
            {
                continue;
            }

            database.PermissionProfiles.AddRange(grants);
            logger.LogInformation("Granted new permission item {Token} to {ProfilesCount} profiles holding {SourceTokens} or listed in {GrantToProfiles}",
                rule.Token, grants.Count, sourceTokens, explicitProfileIds);
        }
    }

    private sealed class PermissionItemSeedGrant
    {
        public string Token { get; set; } = null!;

        public string[]? InheritGrantFrom { get; set; }

        public Guid[]? GrantToProfiles { get; set; }
    }
}
