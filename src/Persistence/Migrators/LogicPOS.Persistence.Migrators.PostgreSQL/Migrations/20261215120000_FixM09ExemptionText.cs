using LogicPOS.Persistence.DataFixes;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogicPOS.Persistence.Migrations;

[DbContext(typeof(LogicPOSDbContext))]
[Migration("20261215120000_FixM09ExemptionText")]
public class FixM09ExemptionText : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var sql in FixM09ExemptionTextStatements.ForPostgreSql())
        {
            migrationBuilder.Sql(sql);
        }
    }

    /// <summary>
    /// Data-fix migration: Down is intentionally empty so a rollback does not restore the
    /// wording that does not follow article 62 of the Portuguese VAT code.
    /// </summary>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}