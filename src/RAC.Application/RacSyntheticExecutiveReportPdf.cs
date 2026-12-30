using System.Globalization;
using System.Text;
using Executive = RAC.Application.RacSyntheticExecutiveReport;
using Series = RAC.Application.RacSyntheticExecutiveReportSeries;

namespace RAC.Application;

/// <summary>Portable static PDF of the previously validated fictional series.
/// Built-in font, deterministic ASCII content, no scripts, files, network or delivery.</summary>
public static class RacSyntheticExecutiveReportPdf
{
    private const int BodyLines = 45;
    private const int MaxColumns = 90;

    public sealed record Export(string Status, byte[]? Pdf, int PageCount, string EvidenceSha256,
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
            return new("EVIDENCE_INCOMPLETE", null, 0, report.EvidenceSha256, report.Periods);

        var body = new List<string>();
        string? previousPeriod = null;
        foreach (var line in report.Csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            // The composed exporter uses a fixed schema and validated ASCII tokens.
            var fields = line.Split(',');
            if (fields.Length != 9) throw new InvalidOperationException("Unexpected fictional report schema.");
            string period = fields[2] + " a " + fields[3] + " (fim exclusivo)";
            if (period != previousPeriod)
            {
                if (previousPeriod is not null) body.Add("");
                body.Add("Periodo: " + period);
                previousPeriod = period;
            }
            AddWrapped(body, fields[4] + " | " + fields[5] + " | " + fields[6] + " | " + fields[7]);
            body.Add("Evidencia: " + fields[8]);
        }

        var pages = body.Chunk(BodyLines).ToArray();
        if (pages.Length == 0) throw new InvalidOperationException("Empty complete fictional report.");
        int fontId = 3 + pages.Length * 2;
        var objects = new List<string>(fontId)
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Count {N(pages.Length)} /Kids [{string.Join(" ", Enumerable.Range(0,pages.Length).Select(i => N(3+2*i)+" 0 R"))}] >>"
        };

        for (int i = 0; i < pages.Length; i++)
        {
            int contentId = 4 + 2 * i;
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 {N(fontId)} 0 R >> >> /Contents {N(contentId)} 0 R >>");
            var content = new StringBuilder("BT\n");
            Draw(content, 36, 752, 14, "RAC | Relatorios executivos");
            Draw(content, 36, 732, 10, "Dados ficticios - SOMENTE LEITURA");
            Draw(content, 36, 718, 10, "Ambiente: " + request.Environment + " | Cadencia: " + request.Frequency);
            Draw(content, 36, 704, 10, "Carteira: " + request.Portfolio);
            Draw(content, 36, 690, 10, "Recorte exclusivo: " + request.AsOfExclusive.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            int y = 667;
            foreach (var line in pages[i])
            {
                Draw(content, 36, y, 10, line);
                y -= 13;
            }
            Draw(content, 36, 52, 10, "Digest: " + report.EvidenceSha256);
            Draw(content, 36, 36, 10, "Pagina " + N(i + 1) + "/" + N(pages.Length) + " | Sem homologacao ou autorizacao.");
            content.Append("ET\n");
            string stream = content.ToString();
            objects.Add("<< /Length " + N(Encoding.ASCII.GetByteCount(stream)) + " >>\nstream\n" + stream + "endstream");
        }
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>");

        using var bytes = new MemoryStream();
        void Write(string value) => bytes.Write(Encoding.ASCII.GetBytes(value));
        Write("%PDF-1.4\n");
        var offsets = new List<long> { 0 };
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(bytes.Position);
            Write(N(i + 1) + " 0 obj\n" + objects[i] + "\nendobj\n");
        }
        long xref = bytes.Position;
        Write("xref\n0 " + N(offsets.Count) + "\n0000000000 65535 f \n");
        foreach (long position in offsets.Skip(1))
            Write(position.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        Write("trailer\n<< /Size " + N(offsets.Count) + " /Root 1 0 R >>\nstartxref\n" + N(xref) + "\n%%EOF\n");
        return new("DECLARED_PDF_ONLY", bytes.ToArray(), pages.Length, report.EvidenceSha256, report.Periods);
    }

    private static void Draw(StringBuilder content, int x, int y, int size, string text)
    {
        if (text.Any(c => c is < ' ' or > '~')) throw new InvalidOperationException("Non-ASCII fictional report text.");
        string escaped = text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal);
        content.Append("/F1 ").Append(N(size)).Append(" Tf\n1 0 0 1 ").Append(N(x)).Append(' ')
            .Append(N(y)).Append(" Tm\n(").Append(escaped).Append(") Tj\n");
    }

    private static void AddWrapped(List<string> lines, string text)
    {
        while (text.Length > MaxColumns)
        {
            int split = text.LastIndexOf(' ', MaxColumns);
            if (split <= 0) split = MaxColumns;
            lines.Add(text[..split]);
            text = text[split..].TrimStart(' ');
        }
        lines.Add(text);
    }

    private static string N(long number) => number.ToString(CultureInfo.InvariantCulture);
}
