using System;
using System.Collections.Generic;

namespace LogicPOS.Persistence.DataFixes;

/// <summary>
/// Conditional SQL for FixM09ExemptionText (SQLite / MySQL / SQL Server / PostgreSQL).
/// Gives exemption reason M09 the wording required by article 62 of the Portuguese VAT code.
/// The UPDATE matches the seed Id and the exact old text, so a text the user already changed is
/// left alone. Issued documents keep the text stored in their lines.
/// </summary>
public static class FixM09ExemptionTextStatements
{
    private const string ReasonId = "d357d68b-4480-4e14-9169-032798aae31e";
    private const string OldText = "Não confere direito à dedução";
    private const string NewText = "IVA - não confere direito à dedução";

    // SQLite stores GUIDs as uppercase TEXT. MySQL and SQL Server need a binary collation to
    // compare case and accents exactly.
    public static IEnumerable<string> ForSqlite() =>
    [
        $"UPDATE VatExemptionReasons SET Designation = '{NewText}' "
            + $"WHERE Id = '{ReasonId.ToUpperInvariant()}' AND Designation = '{OldText}';"
    ];

    public static IEnumerable<string> ForMySql() =>
    [
        $"UPDATE VatExemptionReasons SET Designation = '{NewText}' "
            + $"WHERE Id = '{ReasonId}' AND Designation = '{OldText}' COLLATE utf8mb4_bin;"
    ];

    public static IEnumerable<string> ForSqlServer() =>
    [
        $"UPDATE VatExemptionReasons SET Designation = N'{NewText}' "
            + $"WHERE Id = '{ReasonId}' AND Designation = N'{OldText}' COLLATE Latin1_General_100_BIN2;"
    ];

    public static IEnumerable<string> ForPostgreSql() =>
    [
        $"UPDATE \"VatExemptionReasons\" SET \"Designation\" = '{NewText}' "
            + $"WHERE \"Id\" = '{ReasonId}'::uuid AND \"Designation\" = '{OldText}';"
    ];
}
