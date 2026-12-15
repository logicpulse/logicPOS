using LogicPOS.Application.Features.System;
using LogicPOS.Core;
using LogicPOS.Persistence.DataFixes;
using LogicPOS.Persistence.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.Seeds;

[Collection(LogicPOS.Core.Tests.AppCompositionCollection.Name)]
public sealed class FixM09ExemptionTextMigrationTests
{
    private const string LegalText = "IVA - não confere direito à dedução";
    private const string OldSeedText = "Não confere direito à dedução";
    private const string M21Text = "Não confere direito à dedução (Artigo 72.º n.º 4)";

    [Fact]
    public async Task New_portuguese_database_has_the_legal_text_on_M09()
    {
        await WithDatabaseAsync(async (database, _) =>
        {
            Assert.Equal(LegalText, await DesignationAsync(database, "M09"));
            Assert.Equal(M21Text, await DesignationAsync(database, "M21"));
        });
    }

    [Fact]
    public async Task Existing_database_gets_the_legal_text_on_M09_only_once()
    {
        await WithDatabaseAsync(async (database, migrations) =>
        {
            var others = await OtherReasonsAsync(database);
            await SetM09Async(database, OldSeedText);
            await ForgetMigrationAsync(database);

            migrations.ApplyPendingMigrations();

            Assert.Equal(LegalText, await DesignationAsync(database, "M09"));
            Assert.Equal(others, await OtherReasonsAsync(database));

            await SetM09Async(database, OldSeedText);
            migrations.ApplyPendingMigrations();

            Assert.Equal(OldSeedText, await DesignationAsync(database, "M09"));
        });
    }

    [Theory]
    [InlineData("Texto do contabilista")]
    [InlineData("NÃO CONFERE DIREITO À DEDUÇÃO")]
    public async Task Text_changed_by_the_user_is_kept(string userText)
    {
        await WithDatabaseAsync(async (database, migrations) =>
        {
            await SetM09Async(database, userText);
            await ForgetMigrationAsync(database);

            migrations.ApplyPendingMigrations();

            Assert.Equal(userText, await DesignationAsync(database, "M09"));
        });
    }

    [Fact]
    public void Every_provider_matches_the_seed_row_and_the_exact_old_text()
    {
        Assert.Equal(
            "UPDATE VatExemptionReasons SET Designation = 'IVA - não confere direito à dedução' WHERE Id = 'D357D68B-4480-4E14-9169-032798AAE31E' AND Designation = 'Não confere direito à dedução';",
            Assert.Single(FixM09ExemptionTextStatements.ForSqlite()));
        Assert.Equal(
            "UPDATE VatExemptionReasons SET Designation = 'IVA - não confere direito à dedução' WHERE Id = 'd357d68b-4480-4e14-9169-032798aae31e' AND Designation = 'Não confere direito à dedução' COLLATE utf8mb4_bin;",
            Assert.Single(FixM09ExemptionTextStatements.ForMySql()));
        Assert.Equal(
            "UPDATE VatExemptionReasons SET Designation = N'IVA - não confere direito à dedução' WHERE Id = 'd357d68b-4480-4e14-9169-032798aae31e' AND Designation = N'Não confere direito à dedução' COLLATE Latin1_General_100_BIN2;",
            Assert.Single(FixM09ExemptionTextStatements.ForSqlServer()));
        Assert.Equal(
            "UPDATE \"VatExemptionReasons\" SET \"Designation\" = 'IVA - não confere direito à dedução' WHERE \"Id\" = 'd357d68b-4480-4e14-9169-032798aae31e'::uuid AND \"Designation\" = 'Não confere direito à dedução';",
            Assert.Single(FixM09ExemptionTextStatements.ForPostgreSql()));
    }

    private static async Task SetM09Async(LogicPOSDbContext database, string text) =>
        Assert.Equal(1, await database.VatExemptionReasons
            .Where(reason => reason.Acronym == "M09")
            .ExecuteUpdateAsync(update => update.SetProperty(reason => reason.Designation, text)));

    private static async Task ForgetMigrationAsync(LogicPOSDbContext database) =>
        Assert.Equal(1, await database.Database.ExecuteSqlRawAsync(
            "DELETE FROM __EFMigrationsHistory WHERE MigrationId LIKE '%_FixM09ExemptionText'"));

    private static Task<List<string>> OtherReasonsAsync(LogicPOSDbContext database) =>
        database.VatExemptionReasons
            .AsNoTracking()
            .Where(reason => reason.Acronym != "M09")
            .OrderBy(reason => reason.Id)
            .Select(reason => reason.Acronym + "|" + reason.Designation)
            .ToListAsync();

    private static Task<string> DesignationAsync(LogicPOSDbContext database, string acronym) =>
        database.VatExemptionReasons
            .AsNoTracking()
            .Where(reason => reason.Acronym == acronym)
            .Select(reason => reason.Designation)
            .SingleAsync();

    private static async Task WithDatabaseAsync(Func<LogicPOSDbContext, IDatabaseMigrationsService, Task> test)
    {
        var root = Directory.CreateTempSubdirectory("logicpos-m09-");
        try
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
                    "UseCloud": false
                  }
                }
                """);
            AppComposition.Configure(root.FullName);
            Assert.Null(AppComposition.StartupError);

            await using var scope = AppComposition.Services!.CreateAsyncScope();
            await test(
                scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>(),
                scope.ServiceProvider.GetRequiredService<IDatabaseMigrationsService>());
        }
        finally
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
}
