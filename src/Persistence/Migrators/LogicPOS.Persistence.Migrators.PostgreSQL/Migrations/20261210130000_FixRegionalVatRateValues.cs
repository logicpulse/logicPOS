using LogicPOS.Persistence.DataFixes;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogicPOS.Persistence.Migrations;

[DbContext(typeof(LogicPOSDbContext))]
[Migration("20261210130000_FixRegionalVatRateValues")]
public class FixRegionalVatRateValues : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var sql in FixRegionalVatRateValuesStatements.ForPostgreSql())
        {
            migrationBuilder.Sql(sql);
        }
    }

    /// <summary>
    /// Data-fix migration: Down is intentionally empty so a rollback does not restore
    /// outdated Azores and Madeira VAT rates.
    /// </summary>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}