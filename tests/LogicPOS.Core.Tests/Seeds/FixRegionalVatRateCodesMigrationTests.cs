using LogicPOS.Core;
using LogicPOS.Persistence.DataFixes;
using LogicPOS.Persistence.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.Seeds;

[Collection(LogicPOS.Core.Tests.AppCompositionCollection.Name)]
public sealed class FixRegionalVatRateCodesMigrationTests
{
    [Fact]
    public async Task Old_regional_codes_are_fixed_and_edited_rates_are_left_alone()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-fix-regional-vat-");
        try
        {
            ConfigureApp(root, module: "cafe");
            await using var scope = AppComposition.Services!.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();

            // Put the legacy codes back on every regional rate.
            foreach (var fix in FixRegionalVatRateCodesStatements.Fixes)
            {
                var rate = await database.VatRates.SingleAsync(item => item.Id == fix.Id);
                rate.TaxCode = fix.OldTaxCode;
            }

            // A rate the user already re-coded by hand must not be touched.
            var edited = FixRegionalVatRateCodesStatements.Fixes[0];
            var editedRate = await database.VatRates.SingleAsync(item => item.Id == edited.Id);
            editedRate.TaxCode = "NOR";
            await database.SaveChangesAsync();

            foreach (var sql in FixRegionalVatRateCodesStatements.ForSqlite())
            {
                await database.Database.ExecuteSqlRawAsync(sql);
            }

            foreach (var fix in FixRegionalVatRateCodesStatements.Fixes)
            {
                var rate = await database.VatRates.AsNoTracking().SingleAsync(item => item.Id == fix.Id);
                Assert.Equal(fix.CountryRegion, rate.CountryRegion);
                Assert.Equal(fix == edited ? "NOR" : fix.NewTaxCode, rate.TaxCode);
            }

            var continentExempt = await database.VatRates.AsNoTracking()
                .Where(item => item.CountryRegion == "PT" && item.TaxCode == "ISE")
                .ToListAsync();
            Assert.NotEmpty(continentExempt);
            Assert.All(continentExempt, item => Assert.Equal(0m, item.Value));
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public async Task Old_regional_values_are_updated_and_edited_values_are_left_alone()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-fix-regional-vat-values-");
        try
        {
            ConfigureApp(root, module: "cafe");
            await using var scope = AppComposition.Services!.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();

            // Put the outdated values back on every rate.
            foreach (var fix in FixRegionalVatRateValuesStatements.Fixes)
            {
                var rate = await database.VatRates.SingleAsync(item => item.Id == fix.Id);
                rate.Value = fix.OldValue;
            }

            // A rate the user already changed by hand must not be touched.
            var edited = FixRegionalVatRateValuesStatements.Fixes[0];
            var editedRate = await database.VatRates.SingleAsync(item => item.Id == edited.Id);
            editedRate.Value = 17m;
            await database.SaveChangesAsync();

            foreach (var sql in FixRegionalVatRateValuesStatements.ForSqlite())
            {
                await database.Database.ExecuteSqlRawAsync(sql);
            }

            foreach (var fix in FixRegionalVatRateValuesStatements.Fixes)
            {
                var rate = await database.VatRates.AsNoTracking().SingleAsync(item => item.Id == fix.Id);
                Assert.Equal(fix == edited ? 17m : fix.NewValue, rate.Value);
            }
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Theory]
    [InlineData("PT", "RED", 6)]
    [InlineData("PT", "INT", 13)]
    [InlineData("PT", "NOR", 23)]
    [InlineData("PT-AC", "RED", 4)]
    [InlineData("PT-AC", "INT", 9)]
    [InlineData("PT-AC", "NOR", 16)]
    [InlineData("PT-MA", "RED", 4)]
    [InlineData("PT-MA", "INT", 12)]
    [InlineData("PT-MA", "NOR", 22)]
    public async Task Fresh_seed_has_current_rates(string region, string code, int expected)
    {
        var root = Directory.CreateTempSubdirectory("logicpos-fix-regional-vat-rates-");
        try
        {
            ConfigureApp(root, module: "cafe");
            await using var scope = AppComposition.Services!.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();

            var rate = await database.VatRates.AsNoTracking()
                .SingleAsync(item => item.CountryRegion == region && item.TaxCode == code);
            Assert.Equal(expected, rate.Value);
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public async Task Fresh_seed_has_one_code_per_region_and_no_taxed_exempt_rate()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-fix-regional-vat-seed-");
        try
        {
            ConfigureApp(root, module: "cafe");
            await using var scope = AppComposition.Services!.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();

            var rates = await database.VatRates.AsNoTracking().ToListAsync();

            Assert.DoesNotContain(rates, item => item.TaxCode == "ISE" && item.Value != 0m);
            Assert.All(
                rates.GroupBy(item => (item.CountryRegion, item.TaxCode)),
                group => Assert.Single(group));
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void ConfigureApp(DirectoryInfo root, string module)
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
                "Module": "{{module}}"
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
