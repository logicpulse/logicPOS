using LogicPOS.Core;
using LogicPOS.Domain.Entities;
using LogicPOS.Persistence.Database;
using LogicPOS.Persistence.Entities.System.Users.Permissions.Items;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogicPOS.Core.Tests.Seeds;

/// <summary>
/// A permission item added to an existing database is granted to the profiles that already hold
/// the permissions it inherits from (declared in the seed), so upgrades do not remove access.
/// </summary>
[Collection(LogicPOS.Core.Tests.AppCompositionCollection.Name)]
public sealed class PermissionItemsSeederGrantTests
{
    private const string NewToken = "REPORT_RECEIPTS_LIST";
    private const string SummaryToken = "REPORT_CUSTOMER_BALANCE_SUMMARY";
    private const string DetailsToken = "REPORT_CUSTOMER_BALANCE_DETAILS";
    private const string AdminProfileId = "1626e21f-75e6-429e-b0ac-edb755e733c2";

    [Fact]
    public async Task Fresh_database_grants_receipts_list_to_the_seeded_administrator_profile()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-perm-grant-fresh-");
        try
        {
            ConfigureApp(root);
            await using var scope = AppComposition.Services!.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();

            Assert.True(await HasGrantAsync(database, Guid.Parse(AdminProfileId), NewToken));
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public async Task Upgrade_grants_receipts_list_only_to_profiles_with_customer_balance_and_is_idempotent()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-perm-grant-upgrade-");
        try
        {
            ConfigureApp(root);
            await using var scope = AppComposition.Services!.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();

            await RemovePermissionItemAsync(database, NewToken);
            var withDetails = await AddProfileAsync(database, "UT-DETAILS", DetailsToken);
            var withRevokedSummary = await AddProfileAsync(database, "UT-REVOKED", SummaryToken, granted: false);
            var without = await AddProfileAsync(database, "UT-NONE", "REPORT_ACCESS");

            var settings = new DatabaseSettings { SeedPath = Path.Combine(SeedTestPaths.FindRepoRoot(), "db_seeds") };
            Assert.True(PermissionItemsSeeder.SeedNewData(database, settings, NullLogger.Instance));
            database.ChangeTracker.Clear();

            Assert.True(await HasGrantAsync(database, Guid.Parse(AdminProfileId), NewToken));
            Assert.True(await HasGrantAsync(database, withDetails, NewToken));
            Assert.False(await HasGrantAsync(database, withRevokedSummary, NewToken));
            Assert.False(await HasGrantAsync(database, without, NewToken));

            // Revoke, then run again: the item already exists, so nothing is granted back or duplicated.
            var revoked = await database.PermissionProfiles
                .Where(link => link.UserProfileId == withDetails && link.PermissionItem!.Token == NewToken)
                .ToListAsync();
            database.PermissionProfiles.RemoveRange(revoked);
            await database.SaveChangesAsync();

            Assert.True(PermissionItemsSeeder.SeedNewData(database, settings, NullLogger.Instance));
            database.ChangeTracker.Clear();

            Assert.False(await HasGrantAsync(database, withDetails, NewToken));
            Assert.Equal(1, await database.PermissionProfiles.CountAsync(link =>
                link.UserProfileId == Guid.Parse(AdminProfileId) && link.PermissionItem!.Token == NewToken));
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public async Task Upgrade_grants_receipts_list_to_the_profiles_listed_in_the_seed_once()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-perm-grant-explicit-");
        try
        {
            ConfigureApp(root);
            await using var scope = AppComposition.Services!.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();

            await RemovePermissionItemAsync(database, NewToken);
            // Without the inherited permissions, only GrantToProfiles can grant the new item to the owner.
            var inherited = await database.PermissionProfiles
                .Where(link => link.UserProfileId == Guid.Parse(AdminProfileId)
                               && (link.PermissionItem!.Token == SummaryToken || link.PermissionItem!.Token == DetailsToken))
                .ToListAsync();
            database.PermissionProfiles.RemoveRange(inherited);
            await database.SaveChangesAsync();
            database.ChangeTracker.Clear();

            var settings = new DatabaseSettings { SeedPath = Path.Combine(SeedTestPaths.FindRepoRoot(), "db_seeds") };
            Assert.True(PermissionItemsSeeder.SeedNewData(database, settings, NullLogger.Instance));
            database.ChangeTracker.Clear();

            Assert.True(await HasGrantAsync(database, Guid.Parse(AdminProfileId), NewToken));
            Assert.Equal(1, await database.PermissionProfiles.CountAsync(link =>
                link.UserProfileId == Guid.Parse(AdminProfileId) && link.PermissionItem!.Token == NewToken));
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static Task<bool> HasGrantAsync(LogicPOSDbContext database, Guid profileId, string token) =>
        database.PermissionProfiles.AnyAsync(link =>
            link.UserProfileId == profileId
            && link.Granted
            && link.IsDeleted == false
            && link.PermissionItem!.Token == token);

    private static async Task RemovePermissionItemAsync(LogicPOSDbContext database, string token)
    {
        var item = await database.PermissionItems.SingleAsync(entry => entry.Token == token);
        var links = await database.PermissionProfiles.Where(link => link.PermissionItemId == item.Id).ToListAsync();
        database.PermissionProfiles.RemoveRange(links);
        database.PermissionItems.Remove(item);
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();
    }

    private static async Task<Guid> AddProfileAsync(LogicPOSDbContext database, string code, string token, bool granted = true)
    {
        var profile = new UserProfile
        {
            Id = Guid.NewGuid(),
            Code = code,
            Designation = code,
            Order = 9000 + (uint)Math.Abs(code.GetHashCode() % 900)
        };
        database.UserProfiles.Add(profile);
        var itemId = await database.PermissionItems.Where(item => item.Token == token).Select(item => item.Id).SingleAsync();
        database.PermissionProfiles.Add(new PermissionProfile
        {
            Id = Guid.NewGuid(),
            UserProfileId = profile.Id,
            PermissionItemId = itemId,
            Granted = granted
        });
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();
        return profile.Id;
    }

    private static void ConfigureApp(DirectoryInfo root)
    {
        var databasePath = Path.Combine(root.FullName, "logicpos.db");
        File.WriteAllText(
            Path.Combine(root.FullName, "appsettings.json"),
            $$"""
            {
              "Culture": "pt-PT",
              "DatabaseSettings": {
                "DatabaseType": "Sqlite",
                "ConnectionString": "Data Source={{databasePath.Replace("\\", "\\\\")}}",
                "UseCloud": false,
                "Module": "retail"
              }
            }
            """);

        AppComposition.Configure(root.FullName);
        Assert.Null(AppComposition.StartupError);
        Assert.NotNull(AppComposition.Services);
    }

    private static void Cleanup(DirectoryInfo root)
    {
        SqliteConnection.ClearAllPools();
        AppLogging.CloseAndFlush();
        if (root.Exists)
        {
            try
            {
                root.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
