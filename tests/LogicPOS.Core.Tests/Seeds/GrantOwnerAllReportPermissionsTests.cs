using LogicPOS.Core;
using LogicPOS.Domain.Entities;
using LogicPOS.Persistence.DataFixes;
using LogicPOS.Persistence.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.Seeds;

/// <summary>
/// The one-off data fix grants every report permission to the Owner profile on existing databases:
/// missing, revoked and soft-deleted links become granted; nothing else changes.
/// </summary>
[Collection(LogicPOS.Core.Tests.AppCompositionCollection.Name)]
public sealed class GrantOwnerAllReportPermissionsTests
{
    private static readonly Guid OwnerProfileId = Guid.Parse("1626e21f-75e6-429e-b0ac-edb755e733c2");

    [Fact]
    public async Task Missing_revoked_and_soft_deleted_report_links_become_granted_and_nothing_else_changes()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-owner-reports-");
        try
        {
            ConfigureApp(root);
            await using var scope = AppComposition.Services!.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();

            var ownerReportLinks = await database.PermissionProfiles
                .Where(link => link.UserProfileId == OwnerProfileId && link.PermissionItem!.Token.StartsWith("REPORT_"))
                .Include(link => link.PermissionItem)
                .OrderBy(link => link.PermissionItem!.Token)
                .Take(3)
                .ToListAsync();
            Assert.Equal(3, ownerReportLinks.Count);
            var missingToken = ownerReportLinks[0].PermissionItem!.Token;
            var revokedToken = ownerReportLinks[1].PermissionItem!.Token;
            var softDeletedToken = ownerReportLinks[2].PermissionItem!.Token;

            database.PermissionProfiles.Remove(ownerReportLinks[0]);
            ownerReportLinks[1].Granted = false;
            ownerReportLinks[2].IsDeleted = true;

            var ownerNonReport = await database.PermissionProfiles
                .Include(link => link.PermissionItem)
                .FirstAsync(link => link.UserProfileId == OwnerProfileId
                                    && link.Granted
                                    && !link.PermissionItem!.Token.StartsWith("REPORT_"));
            ownerNonReport.Granted = false;
            var nonReportToken = ownerNonReport.PermissionItem!.Token;

            var otherProfile = new UserProfile { Id = Guid.NewGuid(), Code = "UT-OTHER", Designation = "UT-OTHER", Order = 9901 };
            database.UserProfiles.Add(otherProfile);
            var reportItemId = await database.PermissionItems.Where(item => item.Token == revokedToken).Select(item => item.Id).SingleAsync();
            database.PermissionProfiles.Add(new PermissionProfile
            {
                Id = Guid.NewGuid(),
                UserProfileId = otherProfile.Id,
                PermissionItemId = reportItemId,
                Granted = false
            });
            await database.SaveChangesAsync();
            database.ChangeTracker.Clear();

            Assert.Equal(3, GrantOwnerAllReportPermissions.Apply(database));
            database.ChangeTracker.Clear();

            Assert.True(await HasGrantAsync(database, OwnerProfileId, missingToken));
            Assert.True(await HasGrantAsync(database, OwnerProfileId, revokedToken));
            Assert.True(await HasGrantAsync(database, OwnerProfileId, softDeletedToken));
            Assert.False(await HasGrantAsync(database, OwnerProfileId, nonReportToken));
            Assert.False(await HasGrantAsync(database, otherProfile.Id, revokedToken));
            Assert.Equal(1, await database.PermissionProfiles.CountAsync(link => link.UserProfileId == otherProfile.Id));

            var reportTokens = await database.PermissionItems
                .Where(item => !item.IsDeleted && item.Token.StartsWith("REPORT_"))
                .Select(item => item.Token)
                .ToListAsync();
            foreach (var token in reportTokens)
            {
                Assert.True(await HasGrantAsync(database, OwnerProfileId, token), token);
            }

            // Second run: already granted, so nothing is inserted or duplicated.
            Assert.Equal(0, GrantOwnerAllReportPermissions.Apply(database));
            database.ChangeTracker.Clear();
            Assert.Equal(1, await database.PermissionProfiles.CountAsync(link =>
                link.UserProfileId == OwnerProfileId && link.PermissionItem!.Token == missingToken));
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public async Task Does_nothing_when_the_owner_profile_does_not_exist()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-owner-reports-none-");
        try
        {
            ConfigureApp(root);
            await using var scope = AppComposition.Services!.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            var before = await database.PermissionProfiles.CountAsync();

            Assert.Equal(0, GrantOwnerAllReportPermissions.Apply(database, ownerProfileId: Guid.NewGuid()));
            database.ChangeTracker.Clear();

            Assert.Equal(before, await database.PermissionProfiles.CountAsync());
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
