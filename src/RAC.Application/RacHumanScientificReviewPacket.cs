using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

// A review packet is a request for human inspection, never an approval.
public static class RacHumanScientificReviewPacket
{
    public sealed record Declaration(Guid Id,string SourceSha256,string State);
    public sealed record Packet(string State,string? Digest,string[] Reasons,bool ScientificValidated,bool SharingAuthorized,bool TradingAuthorized);
    public static Packet Prepare(Guid memoryId,string sourceHash,RacScientificReviewConsensus.Result consensus,IReadOnlyList<Declaration> declarations)
    {
        var reasons=new List<string>();
        if(memoryId==Guid.Empty || string.IsNullOrEmpty(sourceHash) || sourceHash.Length!=64 || !sourceHash.All(Uri.IsHexDigit)) reasons.Add("INVALID_SOURCE");
        if(consensus.State!="DOCUMENTED_CONSENSUS_UNVERIFIED" || consensus.MissingReviewers.Length!=0 || consensus.IncompleteReviewers.Length!=0) reasons.Add("CONSENSUS_PENDING");
        var current=declarations.Where(x=>x.SourceSha256==sourceHash).OrderBy(x=>x.Id).ToArray();
        if(!current.Any(x=>x.State=="DECLARED_UNVERIFIED")) reasons.Add("DECLARATION_MISSING");
        if(current.Any(x=>x.State!="DECLARED_UNVERIFIED" || x.Id==Guid.Empty) || current.Select(x=>x.Id).Distinct().Count()!=current.Length) reasons.Add("DECLARATION_CONFLICT");
        if(reasons.Count!=0) return new("BLOCKED",null,reasons.ToArray(),false,false,false);
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {Schema="RAC_HUMAN_SCIENTIFIC_REVIEW_V1",MemoryId=memoryId,SourceHash=sourceHash,Consensus=consensus.State,Declarations=current})));
        return new("HUMAN_INSPECTION_REQUIRED",digest,[],false,false,false);
    }
}
