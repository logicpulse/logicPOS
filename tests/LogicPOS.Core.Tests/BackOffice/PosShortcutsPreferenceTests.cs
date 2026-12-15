using LogicPOS.Core.BackOffice;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Persistence.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.BackOffice;

[Collection(AppCompositionCollection.Name)]
public sealed class PosShortcutsPreferenceTests
{
    private const string Page = "Parâmetros de Sistema";

    [Theory]
    [InlineData("PT")]
    [InlineData("AO")]
    [InlineData("MZ")]
    public async Task A_database_from_before_the_shortcuts_gets_the_default_keys_and_keeps_later_changes(string country)
    {
        var root = Directory.CreateTempSubdirectory("logicpos-shortcuts-upgrade-");
        try
        {
            Configure(root, country);
            await using (var scope = AppComposition.Services!.CreateAsyncScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
                Assert.Equal(1, await database.PreferenceParameters.Where(item => item.Token == PosShortcuts.PreferenceToken).ExecuteDeleteAsync());
            }

            Assert.Null(await Listing().GetPreferenceValueAsync(PosShortcuts.PreferenceToken));

            Configure(root, country);

            var stored = await Listing().GetPreferenceValueAsync(PosShortcuts.PreferenceToken);
            Assert.Equal("Quantity=F3;Price=F4;Discount=F5;Customer=F6;Orders=F7;Drawer=F8;Payments=F9", stored);

            var saved = await SaveAsync("Quantity=F4;Price=F3;Drawer=");
            Assert.True(saved.Succeeded, saved.Error);
            Configure(root, country);

            Assert.Equal("Quantity=F4;Price=F3;Drawer=", await Listing().GetPreferenceValueAsync(PosShortcuts.PreferenceToken));
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Theory]
    [InlineData("Quantity=F4;Price=F4", "«Preço»")]
    [InlineData("Payments=Enter", "Enter")]
    [InlineData("F9", "Os atalhos")]
    public async Task Keys_that_cannot_be_used_are_not_saved(string value, string named)
    {
        var root = Directory.CreateTempSubdirectory("logicpos-shortcuts-save-");
        try
        {
            Configure(root, "PT");
            var before = await Listing().GetPreferenceValueAsync(PosShortcuts.PreferenceToken);

            var saved = await SaveAsync(value);

            Assert.False(saved.Succeeded);
            Assert.Contains(named, saved.Error);
            Assert.Equal(before, await Listing().GetPreferenceValueAsync(PosShortcuts.PreferenceToken));
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static IBackOfficeListingService Listing() => AppComposition.Services!.GetRequiredService<IBackOfficeListingService>();

    private static async Task<ListingSaveResult> SaveAsync(string value)
    {
        var row = (await Listing().QueryAsync(Page)).Rows.Single(item => item["Token"] == PosShortcuts.PreferenceToken);
        return await Listing().SaveAsync(Page, row.Id, new Dictionary<string, string>
        {
            ["Value"] = value,
            ["Notes"] = row["Notes"],
            ["Order"] = row["Order"],
            ["Code"] = row["Code"]
        });
    }

    private static void Configure(DirectoryInfo root, string country)
    {
        File.WriteAllText(
            Path.Combine(root.FullName, "appsettings.json"),
            $$"""
            {
              "Culture": "pt-PT",
              "Country": "{{country}}",
              "DatabaseSettings": {
                "DatabaseType": "Sqlite",
                "ConnectionString": "Data Source={{Path.Combine(root.FullName, "logicpos.db").Replace("\\", "\\\\")}}",
                "UseCloud": false,
                "Module": "retail"
              }
            }
            """);
        AppComposition.Configure(root.FullName);
        Assert.Null(AppComposition.StartupError);
    }

    private static void Cleanup(DirectoryInfo root)
    {
        SqliteConnection.ClearAllPools();
        AppLogging.CloseAndFlush();
        try
        {
            root.Delete(recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
