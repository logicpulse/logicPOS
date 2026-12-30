using System.Data;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace LogicPOS.Persistence.DataFixes;

/// <summary>
/// Some databases recorded the Add_AgtDocumentInfo_SyncFields migration with an earlier timestamp.
/// EF then sees it as pending and fails adding columns that already exist. Points the history row to the
/// current id, only when every column is present. Must run before pending migrations are read or applied.
/// </summary>
public static class RenamedAgtSyncFieldsMigration
{
    public const string MigrationId = "20261112160000_Add_AgtDocumentInfo_SyncFields";

    private const string NameSuffix = "_Add_AgtDocumentInfo_SyncFields";

    private static readonly string[] Tables = ["Documents", "Receipts"];

    private static readonly string[] Columns =
    [
        "Agt_LastSyncAt",
        "Agt_SubmissionAttempts",
        "Agt_SubmissionPending",
        "Agt_ValidationSyncPending"
    ];

    /// <summary>Returns the id that was replaced, or null when there was nothing to correct.</summary>
    public static string? Apply(LogicPOSDbContext database)
    {
        ArgumentNullException.ThrowIfNull(database);

        // Empty when the database or its history table does not exist yet.
        var applied = database.Database.GetAppliedMigrations().ToArray();
        if (applied.Contains(MigrationId))
        {
            return null;
        }

        var previousId = applied.FirstOrDefault(id => id.EndsWith(NameSuffix, StringComparison.Ordinal));
        if (previousId is null || Tables.All(table => HasEveryColumn(database, table)) == false)
        {
            return null;
        }

        var sql = database.GetService<ISqlGenerationHelper>();
        var history = sql.DelimitIdentifier(HistoryRepository.DefaultTableName);
        var idColumn = sql.DelimitIdentifier(nameof(HistoryRow.MigrationId));
        var update = "UPDATE " + history + " SET " + idColumn + " = {0} WHERE " + idColumn + " = {1}";

        return database.Database.ExecuteSqlRaw(update, MigrationId, previousId) > 0 ? previousId : null;
    }

    private static bool HasEveryColumn(LogicPOSDbContext database, string table)
    {
        var sql = database.GetService<ISqlGenerationHelper>();
        database.Database.OpenConnection();
        try
        {
            // Reads the result shape only, which works the same way for every provider.
            using var command = database.Database.GetDbConnection().CreateCommand();
            command.CommandText = "SELECT * FROM " + sql.DelimitIdentifier(table) + " WHERE 1 = 0";
            using var reader = command.ExecuteReader(CommandBehavior.SingleResult);
            var existing = Enumerable.Range(0, reader.FieldCount)
                .Select(reader.GetName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Columns.All(existing.Contains);
        }
        finally
        {
            database.Database.CloseConnection();
        }
    }
}
