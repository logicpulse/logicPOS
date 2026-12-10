namespace LogicPOS.Application.Features.Reports.Export;

/// <summary>Cell kind of an exportable report column. Excel writes a matching cell type.</summary>
public enum ReportValueKind
{
    Text,
    Number,
    Currency,
    Date
}

/// <summary>File format of a report download. Pdf is the default and is omitted from query strings.</summary>
public enum ReportExportFormat
{
    Pdf,
    Xlsx
}

public sealed record ReportColumn(string Header, ReportValueKind Kind);

public readonly record struct ReportCell(ReportValueKind Kind, string? TextValue, decimal? NumberValue, DateTime? When)
{
    public static ReportCell Text(string? value) => new(ReportValueKind.Text, value ?? string.Empty, null, null);

    public static ReportCell Number(decimal value) => new(ReportValueKind.Number, null, value, null);

    public static ReportCell Currency(decimal value) => new(ReportValueKind.Currency, null, value, null);

    public static ReportCell Date(DateTime value) => new(ReportValueKind.Date, null, null, value);
}

/// <summary>
/// Tabular report shared by PDF and spreadsheet writers: company header, title, filters, typed columns, rows and totals.
/// </summary>
public sealed class ExportableReport
{
    public string Title { get; init; } = string.Empty;

    public IReadOnlyList<string> CompanyLines { get; init; } = [];

    public IReadOnlyList<string> Filters { get; init; } = [];

    public IReadOnlyList<ReportColumn> Columns { get; init; } = [];

    public IReadOnlyList<IReadOnlyList<ReportCell>> Rows { get; init; } = [];

    public IReadOnlyList<IReadOnlyList<ReportCell>> Totals { get; init; } = [];
}

public static class ReportExportFormats
{
    public const string PdfContentType = "application/pdf";

    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static bool IsExcel(string? format) =>
        string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase);

    public static bool IsExcel(ReportExportFormat format) => format == ReportExportFormat.Xlsx;

    /// <summary>Query value sent to the API. Null for PDF so the parameter is omitted.</summary>
    public static string? QueryValue(ReportExportFormat format) =>
        format == ReportExportFormat.Xlsx ? "xlsx" : null;

    public static string ContentType(string? format) =>
        IsExcel(format) ? XlsxContentType : PdfContentType;

    public static string Extension(string? format) => IsExcel(format) ? ".xlsx" : ".pdf";

    public static string Extension(ReportExportFormat format) =>
        Extension(QueryValue(format));

    public static string FileName(string? reportName, string? format)
    {
        var name = string.IsNullOrWhiteSpace(reportName) ? "Relatorio" : reportName.Trim();
        foreach (var character in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(character, '_');
        }

        var extension = Extension(format);
        if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            return name;
        }

        if (name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            name = Path.GetFileNameWithoutExtension(name);
        }

        return name + extension;
    }

    public static string FileName(string? reportName, ReportExportFormat format) =>
        FileName(reportName, QueryValue(format) ?? "pdf");
}
