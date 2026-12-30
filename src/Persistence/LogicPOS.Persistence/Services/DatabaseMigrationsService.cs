using LogicPOS.Application.Features.System;
using LogicPOS.Persistence.DataFixes;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Serilog;

namespace LogicPOS.Persistence.Services;

public class DatabaseMigrationsService : IDatabaseMigrationsService
{
    private readonly ILogger<DatabaseMigrationsService> _logger;
    private readonly LogicPOSDbContext _database;


    public DatabaseMigrationsService(ILogger<DatabaseMigrationsService> logger, LogicPOSDbContext database)
    {
        _logger = logger;
        _database = database;
    }

    public int ApplyPendingMigrations()
    {
        var renamed = RenamedAgtSyncFieldsMigration.Apply(_database);
        if (renamed is not null)
        {
            _logger.LogWarning(
                "Migration {PreviousId} is now {MigrationId}. Corrected the migrations history.",
                renamed,
                RenamedAgtSyncFieldsMigration.MigrationId);
        }

        var pendingMigrations = _database.Database.GetPendingMigrations().ToArray();

        if (pendingMigrations.Any() == false)
        {
            _logger.LogInformation("No pending migrations.");
        }
        else
        {
            _logger.LogInformation("Pending migrations: {PendingMigrations}", string.Join(", ", pendingMigrations));
            _logger.LogInformation("Applying pending migrations...");

            _database.Database.Migrate();

            _logger.LogInformation("Pending migrations applied successfully.");

            // One-off: runs only when its marker migration was pending in this run, so later revokes stay.
            if (pendingMigrations.Contains(GrantOwnerAllReportPermissions.MigrationId))
            {
                var granted = GrantOwnerAllReportPermissions.Apply(_database);
                _logger.LogInformation(
                    "Granted {GrantedCount} report permission(s) to the owner profile.",
                    granted);
            }
        }

        // Idempotent C# data fix (SHA-256 gated). Same path for all providers; safe when already clear.
        var cleared = FixClearAtProductionCredentialsR4.Apply(_database);
        if (cleared > 0)
        {
            _logger.LogInformation(
                "Cleared {ClearedCount} legacy AT production preference parameter value(s).",
                cleared);
        }

        var priced = DemoArticleSeedPrices.Apply(_database);
        if (priced > 0)
        {
            _logger.LogInformation(
                "Assigned a net price to {PricedCount} demo article(s) that were still at zero.",
                priced);
        }

        return pendingMigrations.Length;
    }
}