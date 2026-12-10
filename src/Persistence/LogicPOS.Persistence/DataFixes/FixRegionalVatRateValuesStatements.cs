using System;
using System.Collections.Generic;
using System.Globalization;

namespace LogicPOS.Persistence.DataFixes;

/// <summary>
/// Conditional SQL for FixRegionalVatRateValues (SQLite / MySQL / SQL Server / PostgreSQL).
/// Brings the legacy Azores normal rate (18% to 16%, since July 2021) and the Madeira reduced
/// rate (5% to 4%, since October 2024) up to date. Each UPDATE matches the seed Id, region and the
/// exact old value, so rates the user already changed are left alone. Issued documents keep the
/// rate they were issued with.
/// </summary>
public static class FixRegionalVatRateValuesStatements
{
    public static readonly IReadOnlyList<RegionalVatRateValueFix> Fixes =
    [
        new(Guid.Parse("389661c1-05f6-4830-bc06-176e2fdb3dc2"), "PT-AC", 18m, 16m),
        new(Guid.Parse("b57d85a5-843e-4b84-9660-9124006b9b05"), "PT-MA", 5m, 4m),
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
            yield return UpdateValue(dialect, fix);
        }
    }

    private static string UpdateValue(SqlDialect dialect, RegionalVatRateValueFix fix)
    {
        var table = Quote(dialect, "VatRates");
        var value = Quote(dialect, "Value");
        var countryRegion = Quote(dialect, "CountryRegion");
        var id = Quote(dialect, "Id");
        // SQLite keeps decimals with NUMERIC affinity (integer, real or text): compare as REAL.
        var currentValue = dialect == SqlDialect.Sqlite ? $"CAST({value} AS REAL)" : value;
        return $"UPDATE {table} SET {value} = {Number(fix.NewValue)} " +
               $"WHERE {id} = {GuidLiteral(dialect, fix.Id)} " +
               $"AND {countryRegion} = '{fix.CountryRegion}' " +
               $"AND {currentValue} = {Number(fix.OldValue)};";
    }

    private static string Number(decimal value) => value.ToString("0.0#####", CultureInfo.InvariantCulture);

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
}

public sealed record RegionalVatRateValueFix(Guid Id, string CountryRegion, decimal OldValue, decimal NewValue);
