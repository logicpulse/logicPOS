using System.Globalization;
using System.IO.Compression;
using System.Text;
using LogicPOS.Application.Features.Reports.Export;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace LogicPOS.Core.BackOffice;

public static class ListingTableExport
{
    public static byte[] ToExcel(string title, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            Write(zip, "[Content_Types].xml", ContentTypes());
            Write(zip, "_rels/.rels", PackageRels());
            Write(zip, "xl/workbook.xml", Workbook(title));
            Write(zip, "xl/_rels/workbook.xml.rels", WorkbookRels());
            Write(zip, "xl/styles.xml", Styles());
            Write(zip, "xl/worksheets/sheet1.xml", Sheet(headers, rows));
        }

        return stream.ToArray();
    }

    public static byte[] ToExcel(ExportableReport report)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            Write(zip, "[Content_Types].xml", ContentTypes());
            Write(zip, "_rels/.rels", PackageRels());
            Write(zip, "xl/workbook.xml", Workbook(report.Title));
            Write(zip, "xl/_rels/workbook.xml.rels", WorkbookRels());
            Write(zip, "xl/styles.xml", ReportStyles());
            Write(zip, "xl/worksheets/sheet1.xml", ReportSheet(report));
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Table only: header row and one row per record. Semicolon separator, decimal comma, UTF-8 with BOM.
    /// Company header, filters and totals are omitted.
    /// </summary>
    public static byte[] ToCsv(ExportableReport report)
    {
        var culture = CultureInfo.GetCultureInfo("pt-PT");
        var builder = new StringBuilder();
        var width = report.Columns.Count;
        AppendCsvLine(builder, report.Columns.Select(column => column.Header).ToArray());
        foreach (var row in report.Rows)
        {
            var values = new string[width];
            for (var index = 0; index < width; index++)
            {
                values[index] = index < row.Count ? FormatCsv(row[index], culture) : string.Empty;
            }

            AppendCsvLine(builder, values);
        }

        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        var body = encoding.GetBytes(builder.ToString());
        var preamble = encoding.GetPreamble();
        var bytes = new byte[preamble.Length + body.Length];
        preamble.CopyTo(bytes, 0);
        body.CopyTo(bytes, preamble.Length);
        return bytes;
    }

    public static byte[] ToPdf(string title, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var fontSize = headers.Count > 8 ? 8 : 10;
        return Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(24);
                page.DefaultTextStyle(style => style.FontSize(fontSize).FontFamily("Arial"));
                page.Header().PaddingBottom(8).Text(title).FontSize(14).SemiBold();
                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        foreach (var _ in headers)
                        {
                            columns.RelativeColumn();
                        }
                    });
                    table.Header(header =>
                    {
                        foreach (var name in headers)
                        {
                            header.Cell().Background("#F7F7F7").Padding(4).Text(name).SemiBold();
                        }
                    });
                    foreach (var row in rows)
                    {
                        for (var index = 0; index < headers.Count; index++)
                        {
                            var value = index < row.Count ? row[index] : string.Empty;
                            table.Cell().BorderBottom(0.4f).BorderColor("#EEEEEE").Padding(3).Text(value);
                        }
                    }
                });
            });
        }).GeneratePdf();
    }

    private static void Write(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    private static string ContentTypes() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
          <Default Extension="xml" ContentType="application/xml"/>
          <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
          <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
          <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
        </Types>
        """;

    private static string PackageRels() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
        </Relationships>
        """;

    private static string WorkbookRels() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
        </Relationships>
        """;

    private static string Styles() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <fonts count="1"><font><sz val="11"/><name val="Calibri"/></font></fonts>
          <fills count="1"><fill><patternFill patternType="none"/></fill></fills>
          <borders count="1"><border/></borders>
          <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
          <cellXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/></cellXfs>
        </styleSheet>
        """;

    private static string Workbook(string title) =>
        $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <sheets><sheet name="{Xml(SheetName(title))}" sheetId="1" r:id="rId1"/></sheets>
        </workbook>
        """;

    private static string Sheet(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var builder = new StringBuilder();
        builder.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        builder.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");
        AppendRow(builder, 1, headers);
        for (var index = 0; index < rows.Count; index++)
        {
            var values = new string[headers.Count];
            for (var column = 0; column < headers.Count; column++)
            {
                values[column] = column < rows[index].Count ? rows[index][column] : string.Empty;
            }

            AppendRow(builder, index + 2, values);
        }

        builder.Append("</sheetData></worksheet>");
        return builder.ToString();
    }

    private static void AppendRow(StringBuilder builder, int rowNumber, IReadOnlyList<string> values)
    {
        builder.Append("<row r=\"").Append(rowNumber).Append("\">");
        for (var index = 0; index < values.Count; index++)
        {
            builder.Append("<c r=\"").Append(ColumnName(index)).Append(rowNumber).Append("\" t=\"inlineStr\"><is><t>");
            builder.Append(Xml(values[index]));
            builder.Append("</t></is></c>");
        }

        builder.Append("</row>");
    }

    private static string ReportStyles() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <numFmts count="4">
            <numFmt numFmtId="164" formatCode="#,##0.00 &quot;€&quot;"/>
            <numFmt numFmtId="165" formatCode="#,##0.##"/>
            <numFmt numFmtId="166" formatCode="dd/mm/yyyy"/>
            <numFmt numFmtId="167" formatCode="dd/mm/yyyy hh:mm"/>
          </numFmts>
          <fonts count="2">
            <font><sz val="11"/><name val="Calibri"/></font>
            <font><b/><sz val="11"/><name val="Calibri"/></font>
          </fonts>
          <fills count="2">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
          </fills>
          <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
          <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
          <cellXfs count="10">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
            <xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>
            <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="166" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="164" fontId="1" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1"/>
            <xf numFmtId="165" fontId="1" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1"/>
            <xf numFmtId="166" fontId="1" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1"/>
            <xf numFmtId="167" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="167" fontId="1" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1"/>
          </cellXfs>
        </styleSheet>
        """;

    private static string ReportSheet(ExportableReport report)
    {
        var builder = new StringBuilder();
        builder.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        builder.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        AppendColumns(builder, report);
        builder.Append("<sheetData>");
        var rowNumber = 1;
        foreach (var line in report.CompanyLines)
        {
            AppendCells(builder, rowNumber++, [ReportCell.Text(line)], bold: false);
        }

        AppendCells(builder, rowNumber++, [ReportCell.Text(report.Title)], bold: true);
        foreach (var filter in report.Filters)
        {
            AppendCells(builder, rowNumber++, [ReportCell.Text(filter)], bold: false);
        }

        rowNumber++;
        AppendCells(builder, rowNumber++, report.Columns.Select(column => ReportCell.Text(column.Header)).ToList(), bold: true);
        foreach (var row in report.Rows)
        {
            AppendCells(builder, rowNumber++, row, bold: false);
        }

        foreach (var total in report.Totals)
        {
            AppendCells(builder, rowNumber++, total, bold: true);
        }

        builder.Append("</sheetData></worksheet>");
        return builder.ToString();
    }

    private static void AppendColumns(StringBuilder builder, ExportableReport report)
    {
        var count = Math.Max(1, report.Columns.Count);
        foreach (var row in report.Rows)
        {
            count = Math.Max(count, row.Count);
        }

        foreach (var total in report.Totals)
        {
            count = Math.Max(count, total.Count);
        }

        builder.Append("<cols>");
        for (var index = 0; index < count; index++)
        {
            var width = ColumnWidth(report, index).ToString("0.0", CultureInfo.InvariantCulture);
            builder.Append("<col min=\"").Append(index + 1).Append("\" max=\"").Append(index + 1)
                .Append("\" width=\"").Append(width).Append("\" customWidth=\"1\"/>");
        }

        builder.Append("</cols>");
    }

    private static double ColumnWidth(ExportableReport report, int index)
    {
        var longest = index < report.Columns.Count ? report.Columns[index].Header.Length : 0;
        if (index == 0)
        {
            longest = Math.Max(longest, report.Title.Length);
            foreach (var line in report.CompanyLines)
            {
                longest = Math.Max(longest, line.Length);
            }

            foreach (var filter in report.Filters)
            {
                longest = Math.Max(longest, filter.Length);
            }
        }

        foreach (var row in report.Rows.Concat(report.Totals))
        {
            if (index < row.Count)
            {
                longest = Math.Max(longest, DisplayLength(row[index]));
            }
        }

        return Math.Clamp(longest + 2, 12, 42);
    }

    private static int DisplayLength(ReportCell cell) => cell.Kind switch
    {
        ReportValueKind.Date => 16,
        ReportValueKind.Currency => Math.Max(12, NumberText(cell.NumberValue ?? 0).Length + 2),
        ReportValueKind.Number => NumberText(cell.NumberValue ?? 0).Length,
        _ => cell.TextValue?.Length ?? 0
    };

    private static void AppendCells(StringBuilder builder, int rowNumber, IReadOnlyList<ReportCell> cells, bool bold)
    {
        builder.Append("<row r=\"").Append(rowNumber).Append("\">");
        for (var index = 0; index < cells.Count; index++)
        {
            var cell = cells[index];
            var reference = ColumnName(index) + rowNumber.ToString(CultureInfo.InvariantCulture);
            var style = CellStyle(cell, bold);
            builder.Append("<c r=\"").Append(reference).Append("\" s=\"").Append(style).Append('"');
            if (cell.Kind is ReportValueKind.Text || cell.NumberValue is null && cell.When is null)
            {
                builder.Append(" t=\"inlineStr\"><is><t>");
                builder.Append(Xml(cell.TextValue));
                builder.Append("</t></is></c>");
                continue;
            }

            builder.Append("><v>");
            builder.Append(cell.Kind == ReportValueKind.Date ? DateSerial(cell.When!.Value) : NumberText(cell.NumberValue!.Value));
            builder.Append("</v></c>");
        }

        builder.Append("</row>");
    }

    private static int CellStyle(ReportCell cell, bool bold)
    {
        var timed = cell.Kind == ReportValueKind.Date && cell.When?.TimeOfDay != TimeSpan.Zero;
        return (cell.Kind, bold, timed) switch
        {
            (ReportValueKind.Currency, false, _) => 2,
            (ReportValueKind.Number, false, _) => 3,
            (ReportValueKind.Date, false, false) => 4,
            (ReportValueKind.Currency, true, _) => 5,
            (ReportValueKind.Number, true, _) => 6,
            (ReportValueKind.Date, true, false) => 7,
            (ReportValueKind.Date, false, true) => 8,
            (ReportValueKind.Date, true, true) => 9,
            (_, true, _) => 1,
            _ => 0
        };
    }

    private static string NumberText(decimal value) =>
        value.ToString("0.#############################", CultureInfo.InvariantCulture);

    private static string DateSerial(DateTime value)
    {
        var serial = value.ToOADate();
        return serial % 1 == 0
            ? ((long)serial).ToString(CultureInfo.InvariantCulture)
            : serial.ToString("0.##########", CultureInfo.InvariantCulture);
    }

    private static string ColumnName(int index)
    {
        var name = string.Empty;
        index++;
        while (index > 0)
        {
            index--;
            name = (char)('A' + (index % 26)) + name;
            index /= 26;
        }

        return name;
    }

    private static string SheetName(string title)
    {
        var name = string.IsNullOrWhiteSpace(title) ? "Listagem" : title;
        foreach (var invalid in new[] { '\\', '/', '*', '?', ':', '[', ']' })
        {
            name = name.Replace(invalid, ' ');
        }

        return name.Length <= 31 ? name : name[..31];
    }

    private static void AppendCsvLine(StringBuilder builder, IReadOnlyList<string> values)
    {
        for (var index = 0; index < values.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(';');
            }

            builder.Append(CsvField(values[index]));
        }

        builder.Append("\r\n");
    }

    private static string FormatCsv(ReportCell cell, CultureInfo culture) => cell.Kind switch
    {
        ReportValueKind.Date when cell.When is DateTime when =>
            when.TimeOfDay == TimeSpan.Zero
                ? when.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)
                : when.ToString("dd'/'MM'/'yyyy HH:mm", CultureInfo.InvariantCulture),
        ReportValueKind.Currency when cell.NumberValue is decimal money =>
            money.ToString("0.00", culture),
        ReportValueKind.Number when cell.NumberValue is decimal number =>
            number.ToString("0.#############################", culture),
        _ => cell.TextValue ?? string.Empty
    };

    private static string CsvField(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Contains(';') || text.Contains('"') || text.Contains('\n') || text.Contains('\r'))
        {
            return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        return text;
    }

    private static string Xml(string? value) => System.Security.SecurityElement.Escape(value ?? string.Empty) ?? string.Empty;
}
