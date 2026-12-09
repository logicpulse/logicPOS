using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogicPOS.Persistence.Migrations;

[DbContext(typeof(LogicPOSDbContext))]
[Migration("20261209120000_GrantOwnerAllReportPermissions")]
public class GrantOwnerAllReportPermissions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Granting runs in C# via DataFixes.GrantOwnerAllReportPermissions.Apply, only when this
        // marker was pending, so a later revoke is never undone. Marker keeps history.
        migrationBuilder.Sql(LogicPOS.Persistence.DataFixes.GrantOwnerAllReportPermissions.HistoryMarkerSql);
    }

    /// <summary>
    /// Permission grant only: Down is intentionally empty so a rollback does not revoke access
    /// that users may have relied on or adjusted since.
    /// </summary>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
