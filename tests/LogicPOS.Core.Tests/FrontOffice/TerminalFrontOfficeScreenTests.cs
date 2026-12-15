using System.Reflection;
using LogicPOS.Core.Authentication;
using LogicPOS.Core.BackOffice;
using LogicPOS.Domain.Entities;
using LogicPOS.Domain.Enums;
using LogicPOS.Persistence.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.FrontOffice;

[Collection(AppCompositionCollection.Name)]
public sealed class TerminalFrontOfficeScreenTests
{
    private const string MigrationName = "_Add_Field_FrontOfficeScreen_To_Terminals";

    [Fact]
    public async Task Existing_terminal_keeps_tiles_after_the_migration()
    {
        await WithAppAsync(async services =>
        {
            await using var scope = services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            var id = await database.Terminals.Select(terminal => terminal.Id).SingleAsync();

            // Back to a database from before the field existed
            await database.Database.ExecuteSqlRawAsync("ALTER TABLE Terminals DROP COLUMN FrontOfficeScreen");
            Assert.Equal(1, await database.Database.ExecuteSqlRawAsync(
                "DELETE FROM __EFMigrationsHistory WHERE MigrationId LIKE {0}", "%" + MigrationName));
            await database.Database.MigrateAsync();

            var migrated = await database.Terminals.AsNoTracking().SingleAsync();
            Assert.Equal(id, migrated.Id);
            Assert.Equal(FrontOfficeScreen.Tiles, migrated.FrontOfficeScreen);
        });
    }

    [Theory]
    [InlineData("SQLite")]
    [InlineData("MySQL")]
    [InlineData("SQLServer")]
    [InlineData("PostgreSQL")]
    public void Every_provider_adds_the_column_with_tiles_as_default(string provider)
    {
        var assembly = Assembly.Load("LogicPOS.Persistence.Migrators." + provider);
        var type = Assert.Single(
            assembly.GetTypes(),
            item => item.GetCustomAttribute<MigrationAttribute>()?.Id.EndsWith(MigrationName, StringComparison.Ordinal) == true);
        var migration = (Migration)Activator.CreateInstance(type)!;

        var column = Assert.IsType<AddColumnOperation>(Assert.Single(migration.UpOperations));
        Assert.Equal("Terminals", column.Table);
        Assert.Equal("FrontOfficeScreen", column.Name);
        Assert.False(column.IsNullable);
        Assert.Equal(0, column.DefaultValue);

        var snapshotType = Assert.Single(assembly.GetTypes(), item => typeof(ModelSnapshot).IsAssignableFrom(item));
        var snapshot = (ModelSnapshot)Activator.CreateInstance(snapshotType)!;
        Assert.NotNull(snapshot.Model.FindEntityType(typeof(Terminal).FullName!)?.FindProperty("FrontOfficeScreen"));
    }

    [Fact]
    public async Task New_terminal_starts_with_tiles()
    {
        await WithAppAsync(async services =>
        {
            var listing = services.GetRequiredService<IBackOfficeListingService>();

            var field = (await listing.LoadFieldsAsync("Terminais", null)).Single(item => item.Key == "FrontOfficeScreen");

            Assert.Equal(nameof(FrontOfficeScreen.Tiles), field.Value);
            Assert.Equal("Ecrã de venda", field.Label);
            Assert.Equal(
                [("Tiles", "Mosaicos"), ("Lines", "Linhas")],
                field.Choices!.Select(choice => (choice.Value, choice.Label)));
        });
    }

    [Fact]
    public async Task Screen_chosen_on_the_terminal_form_is_the_one_the_front_office_opens()
    {
        await WithAppAsync(async services =>
        {
            var listing = services.GetRequiredService<IBackOfficeListingService>();
            var login = services.GetRequiredService<ILoginService>();
            Assert.Equal(FrontOfficeScreen.Tiles, await login.GetFrontOfficeScreenAsync());

            var id = await login.GetFirstTerminalIdAsync();
            var values = (await listing.LoadFieldsAsync("Terminais", id)).ToDictionary(field => field.Key, field => field.Value);
            values["FrontOfficeScreen"] = nameof(FrontOfficeScreen.Lines);
            var saved = await listing.SaveAsync("Terminais", id, values);

            Assert.True(saved.Succeeded, saved.Error);
            Assert.Equal(FrontOfficeScreen.Lines, await login.GetFrontOfficeScreenAsync());
        });
    }

    private static async Task WithAppAsync(Func<IServiceProvider, Task> test)
    {
        var root = Directory.CreateTempSubdirectory("logicpos-fo-screen-");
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
            await DatabaseStartup.EnsureMachineTerminalAsync(AppComposition.Services!);
            await test(AppComposition.Services!);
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
