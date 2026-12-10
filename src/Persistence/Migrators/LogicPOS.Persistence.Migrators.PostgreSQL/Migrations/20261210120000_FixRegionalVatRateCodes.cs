using LogicPOS.Persistence.DataFixes;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogicPOS.Persistence.Migrations;

[DbContext(typeof(LogicPOSDbContext))]
[Migration("20261210120000_FixRegionalVatRateCodes")]
public class FixRegionalVatRateCodes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var sql in FixRegionalVatRateCodesStatements.ForPostgreSql())
        {
            migrationBuilder.Sql(sql);
        }
    }

    /// <summary>
    /// Data-fix migration: Down is intentionally empty so a rollback does not restore
    /// the wrong Azores and Madeira tax codes.
    /// </summary>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}