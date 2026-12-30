using LogicPOS.Persistence.DataFixes;
using LogicPOS.Persistence.Database;
using LogicPOS.Persistence.Interceptors;
using LogicPOS.Persistence.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogicPOS.Core.Tests.Seeds;

public sealed class RenamedAgtSyncFieldsMigrationTests
{
    private const string PreviousId = "20261109134058_Add_AgtDocumentInfo_SyncFields";

    [Fact]
    public void Database_with_the_previous_id_receives_the_remaining_migrations()
    {
        WithDatabase(database =>
        {
            MigrateTo(database, RenamedAgtSyncFieldsMigration.MigrationId);
            Rename(database, RenamedAgtSyncFieldsMigration.MigrationId, PreviousId);

            Migrations(database).ApplyPendingMigrations();

            Assert.Empty(database.Database.GetPendingMigrations());
            var applied = database.Database.GetAppliedMigrations().ToArray();
            Assert.Contains(RenamedAgtSyncFieldsMigration.MigrationId, applied);
            Assert.DoesNotContain(PreviousId, applied);
        });
    }

    [Fact]
    public void History_is_untouched_when_a_table_lacks_the_columns()
    {
        WithDatabase(database =>
        {
            MigrateTo(database, RenamedAgtSyncFieldsMigration.MigrationId);
            Rename(database, RenamedAgtSyncFieldsMigration.MigrationId, PreviousId);
            database.Database.ExecuteSqlRaw("ALTER TABLE \"Receipts\" DROP COLUMN \"Agt_LastSyncAt\"");

            Assert.Null(RenamedAgtSyncFieldsMigration.Apply(database));
            Assert.Contains(PreviousId, database.Database.GetAppliedMigrations());
        });
    }

    [Fact]
    public void New_and_current_databases_have_nothing_to_correct()
    {
        WithDatabase(database =>
        {
            Assert.Null(RenamedAgtSyncFieldsMigration.Apply(database));

            Migrations(database).ApplyPendingMigrations();
            var applied = database.Database.GetAppliedMigrations().ToArray();

            Assert.Null(RenamedAgtSyncFieldsMigration.Apply(database));
            Assert.Equal(applied, database.Database.GetAppliedMigrations());
        });
    }

    [Fact]
    public void Older_database_without_the_migration_still_receives_it()
    {
        WithDatabase(database =>
        {
            var before = database.Database.GetMigrations()
                .TakeWhile(id => id != RenamedAgtSyncFieldsMigration.MigrationId)
                .Last();
            MigrateTo(database, before);

            Migrations(database).ApplyPendingMigrations();

            Assert.Empty(database.Database.GetPendingMigrations());
        });
    }

    private static DatabaseMigrationsService Migrations(LogicPOSDbContext database)
        => new(NullLogger<DatabaseMigrationsService>.Instance, database);

    private static void MigrateTo(LogicPOSDbContext database, string migrationId)
        => database.GetService<IMigrator>().Migrate(migrationId);

    private static void Rename(LogicPOSDbContext database, string from, string to)
        => Assert.Equal(1, database.Database.ExecuteSql(
            $"UPDATE __EFMigrationsHistory SET MigrationId = {to} WHERE MigrationId = {from}"));

    private static void WithDatabase(Action<LogicPOSDbContext> test)
    {
        var path = Path.Combine(Path.GetTempPath(), $"logicpos-renamed-migration-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<LogicPOSDbContext>()
            .UseSqlite($"Data Source={path};Pooling=False", sqlite =>
                sqlite.MigrationsAssembly("LogicPOS.Persistence.Migrators.SQLite"))
            .Options;
        try
        {
            using var database = new LogicPOSDbContext(options, new AuditingInterceptor(new NullAuditing()));
            test(database);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class NullAuditing : IAuditingInformationService
    {
        public Guid? GetUserId() => Guid.Empty;

        public Guid? GetTerminalId() => Guid.Empty;

        public void SetUser(Guid? userId)
        {
        }

        public void SetTerminal(Guid? terminalId)
        {
        }
    }
}
