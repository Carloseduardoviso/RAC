using RAC.Application;
using RAC.Infrastructure;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

public static class ResearchAbstentionCustodyCli
{
    // Manual, offline commands. No implicit initialization or recovery.
    public static int Run(string[] args, TextWriter output, TextWriter error, DateTimeOffset now)
    {
        bool recover=args.Length>0 && args[0]=="--forecast-custody-recover";
        bool record=args.Length>0 && args[0]=="--forecast-custody-record";
        if ((!recover && !record) || args.Length!=(recover?10:16) ||
            !int.TryParse(args[5],NumberStyles.None,CultureInfo.InvariantCulture,out var count) ||
            !long.TryParse(args[7],NumberStyles.None,CultureInfo.InvariantCulture,out var version) ||
            !DateTimeOffset.TryParseExact(args[9],"O",CultureInfo.InvariantCulture,DateTimeStyles.None,out var issued))
        {
            error.WriteLine("Usage: --forecast-custody-recover journal-dir journal-key-file checkpoint-dir checkpoint-key-file head-count head-sha256 checkpoint-version checkpoint-sha256 checkpoint-issued-utc");
            error.WriteLine("Or: --forecast-custody-record (same arguments) input.json report.json envelope.json signature.bin source-id trusted-envelope-sha256");
            return 2;
        }
        byte[]? journalKey=null, checkpointKey=null;
        try
        {
            journalKey=Read(args[2],32);
            checkpointKey=Read(args[4],32);
            if (journalKey.Length!=32 || checkpointKey.Length!=32)
                throw new InvalidDataException();
            var head=new ResearchAbstentionCustodyJournal.Head(count,args[6]);
            var floor=new ResearchAbstentionRegistryVersion.Checkpoint(version,args[8],issued);
            if(recover)
            {
                var receipt=ResearchAbstentionCustodyJournal.RecoverPending(args[1],journalKey,head,args[3],checkpointKey,floor,now);
                if(receipt is null)
                {
                    ResearchAbstentionCheckpointStore.Read(args[3],checkpointKey,floor,now);
                    output.WriteLine(JsonSerializer.Serialize(new {Status="NO_PENDING_INTENT",TradingAuthorized=false}));
                }
                else
                    output.WriteLine(JsonSerializer.Serialize(new {Status="RECOVERED",Receipt=receipt,TradingAuthorized=false}));
                return 0;
            }
            var result=ResearchAbstentionCustodyJournal.VerifyAndRecord(args[1],journalKey,head,args[3],checkpointKey,floor,
                Read(args[10],ResearchAbstentionAudit.MaximumBytes),
                Read(args[11],ResearchAbstentionAuditVerification.MaximumReportBytes),
                Read(args[12],ResearchAbstentionRegistryVersion.MaximumEnvelopeBytes),
                Read(args[13],ResearchAbstentionAuditAttestation.MaximumSignatureBytes),args[14],args[15],now);
            output.WriteLine(JsonSerializer.Serialize(new {Status="RECORDED",Receipt=result,TradingAuthorized=false}));
            var entry=result.Entry;
            return entry.VersionVerified && entry.RegistryVerified && entry.SignatureVerified && entry.ReplayConsistent ? 0 : 3;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or JsonException or FormatException or CryptographicException)
        {
            error.WriteLine("CUSTODY_FAILED: "+ex.GetType().Name);
            return 3;
        }
        finally
        {
            if(journalKey is not null) CryptographicOperations.ZeroMemory(journalKey);
            if(checkpointKey is not null) CryptographicOperations.ZeroMemory(checkpointKey);
        }
    }

    private static byte[] Read(string path,int maximum)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length<1 || stream.Length>maximum)throw new InvalidDataException();
        var data=new byte[(int)stream.Length];
        stream.ReadExactly(data);
        if(stream.ReadByte()!=-1)throw new InvalidDataException();
        return data;
    }
}