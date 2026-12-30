using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Executive = RAC.Application.RacSyntheticExecutiveReport;
using Series = RAC.Application.RacSyntheticExecutiveReportSeries;

namespace RAC.Application;

/// <summary>Portable, macro-free XLSX export of the existing fictional report series.
/// All data must be complete; no storage, external libraries, connections or delivery.</summary>
public static class RacSyntheticExecutiveReportWorkbook
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace T = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly DateTimeOffset ZipTime = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public sealed record Export(string Status, byte[]? Xlsx, string EvidenceSha256,
        IReadOnlyList<Series.PeriodSummary> Periods)
    {
        public bool RealDataVerified => false;
        public bool ReportDelivered => false;
        public bool TradingAuthorized => false;
    }

    public static Export Build(Series.Request request, IReadOnlyList<Executive.Observation> observations)
    {
        var report = Series.Build(request, observations);
        if (report.Csv is null)
            return new("EVIDENCE_INCOMPLETE", null, report.EvidenceSha256, report.Periods);

        var data = new XElement(S + "sheetData");
        var lines = report.Csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            var fields = lines[i].Split(',');
            if (fields.Length != 9) throw new InvalidOperationException("Unexpected fictional report schema.");
            // Column J always retains the exact CSV representation. Column H uses a numeric
            // cell only within Excel's 15 significant decimal digits; otherwise keep text.
            var values = fields.Append(i == 0 ? "value_exact" : fields[7]).ToArray();
            data.Add(Row(i + 1, values, i > 0 ? 7 : -1));
        }

        var scope = new XElement(S + "sheetData",
            Row(1, ["Dados ficticios", "SOMENTE LEITURA"]),
            Row(2, ["Ambiente", request.Environment]),
            Row(3, ["Carteira", request.Portfolio]),
            Row(4, ["Cadencia", request.Frequency.ToString()]),
            Row(5, ["Recorte exclusivo", request.AsOfExclusive.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)]),
            Row(6, ["Evidencia documental", report.EvidenceSha256]),
            Row(7, ["Precisao", "value_exact preserva o CSV; value usa texto acima de 15 digitos significativos."]),
            Row(8, ["Limite", "Dados declarados, sem conciliacao real, homologacao ou autorizacao."]));

        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", new XElement(T + "Types",
                new XElement(T + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(T + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                Override("/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"),
                Override("/xl/worksheets/sheet1.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"),
                Override("/xl/worksheets/sheet2.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
            Add(zip, "_rels/.rels", new XElement(P + "Relationships",
                Relationship("rId1", "officeDocument", "xl/workbook.xml")));
            Add(zip, "xl/workbook.xml", new XElement(S + "workbook",
                new XAttribute(XNamespace.Xmlns + "r", R),
                new XElement(S + "sheets",
                    Sheet("Relatorios", 1, "rId1"),
                    Sheet("Escopo", 2, "rId2"))));
            Add(zip, "xl/_rels/workbook.xml.rels", new XElement(P + "Relationships",
                Relationship("rId1", "worksheet", "worksheets/sheet1.xml"),
                Relationship("rId2", "worksheet", "worksheets/sheet2.xml")));
            Add(zip, "xl/worksheets/sheet1.xml", new XElement(S + "worksheet", data));
            Add(zip, "xl/worksheets/sheet2.xml", new XElement(S + "worksheet", scope));
        }
        return new("DECLARED_WORKBOOK_ONLY", bytes.ToArray(), report.EvidenceSha256, report.Periods);
    }

    private static XElement Override(string part, string type) =>
        new(T + "Override", new XAttribute("PartName", part), new XAttribute("ContentType", type));

    private static XElement Relationship(string id, string type, string target) =>
        new(P + "Relationship", new XAttribute("Id", id),
            new XAttribute("Type", R.NamespaceName + "/" + type), new XAttribute("Target", target));

    private static XElement Sheet(string name, int id, string relation) =>
        new(S + "sheet", new XAttribute("name", name), new XAttribute("sheetId", id), new XAttribute(R + "id", relation));

    private static XElement Row(int number, string[] values, int numericColumn = -1)
    {
        var row = new XElement(S + "row", new XAttribute("r", number));
        for (int i = 0; i < values.Length; i++)
        {
            string address = (char)('A' + i) + number.ToString(CultureInfo.InvariantCulture);
            var cell = new XElement(S + "c", new XAttribute("r", address));
            if (i == numericColumn && FitsExcelPrecision(values[i]))
                cell.Add(new XElement(S + "v", values[i]));
            else
                cell.Add(new XAttribute("t", "inlineStr"), new XElement(S + "is",
                    new XElement(S + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), values[i])));
            row.Add(cell);
        }
        return row;
    }

    private static bool FitsExcelPrecision(string value)
    {
        if (!decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return false;
        int exponent = value.IndexOfAny(['E', 'e']);
        string mantissa = exponent < 0 ? value : value[..exponent];
        string digits = mantissa.Replace(".", "", StringComparison.Ordinal).TrimStart('-', '+').Trim('0');
        return digits.Length <= 15;
    }

    private static void Add(ZipArchive zip, string name, XElement xml)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = ZipTime;
        using var stream = entry.Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false), Indent = false, NewLineHandling = NewLineHandling.None
        });
        new XDocument(new XDeclaration("1.0", "UTF-8", null), xml).Save(writer);
    }
}
