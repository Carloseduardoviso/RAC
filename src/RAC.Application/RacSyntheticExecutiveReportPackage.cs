using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Executive = RAC.Application.RacSyntheticExecutiveReport;
using Series = RAC.Application.RacSyntheticExecutiveReportSeries;

namespace RAC.Application;

/// <summary>Portable fictional reports bundled together with exact-byte inventory.
/// No runtime access, external data, persistence or delivery.</summary>
public static class RacSyntheticExecutiveReportPackage
{
    public sealed record Export(string Status, byte[]? Zip, string EvidenceSha256)
    {
        public bool RealDataVerified => false;
        public bool TradingAuthorized => false;
        public bool ReportDelivered => false;
    }

    public static Export Build(Series.Request request, IReadOnlyList<Executive.Observation> observations)
    {
        var series = Series.Build(request, observations);
        if (series.Csv is null)
            return new("EVIDENCE_INCOMPLETE", null, series.EvidenceSha256);
        var panel = RacSyntheticExecutiveReportPanel.Build(request, observations);
        var workbook = RacSyntheticExecutiveReportWorkbook.Build(request, observations);
        var pdf = RacSyntheticExecutiveReportPdf.Build(request, observations);
        if (panel.Csv != series.Csv || workbook.Xlsx is null || pdf.Pdf is null ||
            panel.EvidenceSha256 != series.EvidenceSha256 ||
            workbook.EvidenceSha256 != series.EvidenceSha256 ||
            pdf.EvidenceSha256 != series.EvidenceSha256)
            throw new InvalidOperationException("Inconsistent fictional report exports.");
        const string marker = "</p></section>";
        const string csvLink = "<a href=\"executive-series-demo.csv\" download>Baixar CSV ficticio</a>";
        if (!panel.Html.Contains(csvLink + marker, StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected fictional panel link.");
        var html = panel.Html.Replace(csvLink + marker,
            csvLink + " | <a href=\"executive-series-demo.xlsx\" download>Baixar XLSX ficticio</a> | " +
            "<a href=\"executive-series-demo.pdf\" download>Baixar PDF ficticio</a>" + marker,
            StringComparison.Ordinal);
        var files = new (string Name, byte[] Bytes)[]
        {
            ("executive-series-demo.html", Encoding.UTF8.GetBytes(html)),
            ("executive-series-demo.csv", Encoding.UTF8.GetBytes(series.Csv)),
            ("executive-series-demo.xlsx", workbook.Xlsx),
            ("executive-series-demo.pdf", pdf.Pdf)
        };
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            scope = "SYNTHETIC_ONLY",
            environment = request.Environment,
            portfolio = request.Portfolio,
            evidenceSha256 = series.EvidenceSha256,
            files = files.Select(f => new { name = f.Name, bytes = f.Bytes.Length,
                sha256 = Convert.ToHexString(SHA256.HashData(f.Bytes)) }).ToArray()
        });
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in files)
                Add(zip, file.Name, file.Bytes);
            Add(zip, "manifest.json", manifest);
        }
        return new("DECLARED_PACKAGE_ONLY", bytes.ToArray(), series.EvidenceSha256);
    }

    private static void Add(ZipArchive zip, string name, byte[] bytes)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = new(1980,1,1,0,0,0,TimeSpan.Zero);
        using var stream = entry.Open();
        stream.Write(bytes);
    }
}