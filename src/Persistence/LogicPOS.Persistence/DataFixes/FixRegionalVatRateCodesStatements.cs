using System;
using System.Collections.Generic;

namespace LogicPOS.Persistence.DataFixes;

/// <summary>
/// Conditional SQL for FixRegionalVatRateCodes (SQLite / MySQL / SQL Server / PostgreSQL).
/// The legacy seed stored the Azores and Madeira rates one tax code too low: the intermediate
/// rates as RED and the reduced rates as ISE (exempt). Each UPDATE matches the seed Id plus the
/// current wrong code and region, so rates the user already fixed or changed are left alone.
/// Document lines keep the code they were issued with.
/// </summary>
public static class FixRegionalVatRateCodesStatements
{
    public static readonly IReadOnlyList<RegionalVatRateCodeFix> Fixes =
    [
        new(Guid.Parse("52c6ce3c-9246-4b8b-a143-b84733a074d4"), "PT-AC", "RED", "INT"),
        new(Guid.Parse("e4478dea-9272-4090-a71a-df775b96c4b3"), "PT-AC", "ISE", "RED"),
        new(Guid.Parse("f0281b91-83d7-482f-bfd8-e52461983136"), "PT-MA", "RED", "INT"),
        new(Guid.Parse("b57d85a5-843e-4b84-9660-9124006b9b05"), "PT-MA", "ISE", "RED"),
    ];

    public static IEnumerable<string> ForSqlite() => Build(SqlDialect.Sqlite);

    public static IEnumerable<string> ForMySql() => Build(SqlDialect.MySql);

    public static IEnumerable<string> ForSqlServer() => Build(SqlDialect.SqlServer);

    public static IEnumerable<string> ForPostgreSql() => Build(SqlDialect.PostgreSql);

    private enum SqlDialect
    {
        Sqlite,
        MySql,
        SqlServer,
        PostgreSql
    }

    private static IEnumerable<string> Build(SqlDialect dialect)
    {
        foreach (var fix in Fixes)
        {
            yield return UpdateTaxCode(dialect, fix);
        }
    }

    private static string UpdateTaxCode(SqlDialect dialect, RegionalVatRateCodeFix fix)
    {
        var table = Quote(dialect, "VatRates");
        var taxCode = Quote(dialect, "TaxCode");
        var countryRegion = Quote(dialect, "CountryRegion");
        var id = Quote(dialect, "Id");
        return $"UPDATE {table} SET {taxCode} = {Literal(dialect, fix.NewTaxCode)} " +
               $"WHERE {id} = {GuidLiteral(dialect, fix.Id)} " +
               $"AND {taxCode} = {Literal(dialect, fix.OldTaxCode)} " +
               $"AND {countryRegion} = {Literal(dialect, fix.CountryRegion)};";
    }

    private static string GuidLiteral(SqlDialect dialect, Guid id) =>
        dialect switch
        {
            // EF Core SQLite stores GUIDs as uppercase TEXT (8-4-4-4-12).
            SqlDialect.Sqlite => $"'{id.ToString().ToUpperInvariant()}'",
            SqlDialect.PostgreSql => $"'{id}'::uuid",
            _ => $"'{id}'"
        };

    private static string Quote(SqlDialect dialect, string identifier) =>
        dialect == SqlDialect.PostgreSql ? $"\"{identifier}\"" : identifier;

    private static string Literal(SqlDialect dialect, string value)
    {
        var escaped = value.Replace("'", "''");
        return dialect == SqlDialect.SqlServer ? $"N'{escaped}'" : $"'{escaped}'";
    }
}

public sealed record RegionalVatRateCodeFix(Guid Id, string CountryRegion, string OldTaxCode, string NewTaxCode);
