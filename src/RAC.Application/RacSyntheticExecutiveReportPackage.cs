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
        public string? PackageSha256 { get; init; }
        public bool VerifiedAtBuild => PackageSha256 is not null;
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
        var archive=bytes.ToArray();
        var verified=Verify(archive,request.Environment,request.Portfolio,series.EvidenceSha256);
        if(!verified.MatchesDeclaredInventory)throw new InvalidOperationException("Generated fictional package did not match its inventory.");
        return new Export("DECLARED_PACKAGE_ONLY",archive,series.EvidenceSha256){PackageSha256=verified.PackageSha256};
    }

    public sealed record Verification(string Status,int FilesVerified,string? PackageSha256)
    {
        public bool MatchesDeclaredInventory=>Status=="DECLARED_INVENTORY_MATCH";
        public bool IndependentAuthenticityVerified=>false;
        public bool RealDataVerified=>false;
    }

    /// <summary>Checks exact bytes against the manifest and separately supplied expected scope.
    /// Does not extract, open or execute any report content, certify provenance, or access external services.</summary>
    public static Verification Verify(byte[]? archive,string expectedEnvironment,string expectedPortfolio,string expectedEvidence)
    {
        const int maxArchive=32*1024*1024,maxFile=16*1024*1024,maxManifest=16*1024;
        static Verification Fail(string status)=>new(status,0,null);
        static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >='A' and <='F' or >='0' and <='9');
        static bool ExactFields(JsonElement value,params string[] names)=>value.ValueKind==JsonValueKind.Object&&
            value.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal).SequenceEqual(names.Order(StringComparer.Ordinal));
        static string? Text(JsonElement value,string key)=>value.GetProperty(key).ValueKind==JsonValueKind.String?value.GetProperty(key).GetString():null;
        if(archive is null||archive.Length==0)return Fail("PACKAGE_UNAVAILABLE");
        if(archive.Length>maxArchive||expectedEnvironment is not ("PAPER_DEMO" or "TRAINING_DEMO")||
            expectedPortfolio is not {Length:>5 and <=80}||!expectedPortfolio.StartsWith("demo-",StringComparison.Ordinal)||
            !expectedPortfolio.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-')||!Digest(expectedEvidence))
            return Fail("INVALID_DECLARED_PACKAGE");
        string[] files=["executive-series-demo.html","executive-series-demo.csv","executive-series-demo.xlsx","executive-series-demo.pdf"];
        try
        {
            using var zip=new ZipArchive(new MemoryStream(archive,writable:false),ZipArchiveMode.Read);
            var expectedNames=files.Append("manifest.json").Order(StringComparer.Ordinal);
            if(zip.Entries.Count!=5||!zip.Entries.Select(x=>x.FullName).Order(StringComparer.Ordinal).SequenceEqual(expectedNames))
                return Fail("INVALID_DECLARED_PACKAGE");
            using var doc=JsonDocument.Parse(ReadBounded(zip.GetEntry("manifest.json")!,maxManifest));
            var root=doc.RootElement;
            if(!ExactFields(root,"scope","environment","portfolio","evidenceSha256","files")||
                Text(root,"scope")!="SYNTHETIC_ONLY")return Fail("INVALID_DECLARED_PACKAGE");
            if(Text(root,"environment")!=expectedEnvironment||Text(root,"portfolio")!=expectedPortfolio||
                Text(root,"evidenceSha256")!=expectedEvidence)return Fail("DECLARED_SCOPE_MISMATCH");
            var inventory=root.GetProperty("files");
            if(inventory.ValueKind!=JsonValueKind.Array||inventory.GetArrayLength()!=4)return Fail("INVALID_DECLARED_PACKAGE");
            var observed=new HashSet<string>(StringComparer.Ordinal);
            foreach(var item in inventory.EnumerateArray())
            {
                if(!ExactFields(item,"name","bytes","sha256"))return Fail("INVALID_DECLARED_PACKAGE");
                var name=Text(item,"name");var digest=Text(item,"sha256");
                var declaredLength=item.GetProperty("bytes");
                if(name is null||!files.Contains(name,StringComparer.Ordinal)||!observed.Add(name)||!Digest(digest)||
                    declaredLength.ValueKind!=JsonValueKind.Number||!declaredLength.TryGetInt32(out int count)||count is <1 or >maxFile)
                    return Fail("INVALID_DECLARED_PACKAGE");
                var entry=zip.GetEntry(name)!;
                if(entry.Length!=count)return Fail("FILE_INVENTORY_MISMATCH");
                var content=ReadBounded(entry,maxFile);
                if(content.Length!=count||Convert.ToHexString(SHA256.HashData(content))!=digest)
                    return Fail("FILE_INVENTORY_MISMATCH");
            }
            return new("DECLARED_INVENTORY_MATCH",observed.Count,Convert.ToHexString(SHA256.HashData(archive)));
        }
        catch(Exception e) when(e is InvalidDataException or IOException or JsonException)
        {
            return Fail("INVALID_DECLARED_PACKAGE");
        }
    }

    private static byte[] ReadBounded(ZipArchiveEntry entry,int maximum)
    {
        if(entry.Length<1||entry.Length>maximum)throw new InvalidDataException("Invalid fictional file length.");
        using var stream=entry.Open();
        using var output=new MemoryStream();
        var buffer=new byte[8192];
        int count;
        while((count=stream.Read(buffer,0,buffer.Length))>0)
        {
            if(output.Length+count>maximum)throw new InvalidDataException("Fictional file exceeds limit.");
            output.Write(buffer,0,count);
        }
        if(output.Length!=entry.Length)throw new InvalidDataException("Fictional file length mismatch.");
        return output.ToArray();
    }

    private static void Add(ZipArchive zip, string name, byte[] bytes)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = new(1980,1,1,0,0,0,TimeSpan.Zero);
        using var stream = entry.Open();
        stream.Write(bytes);
    }
}