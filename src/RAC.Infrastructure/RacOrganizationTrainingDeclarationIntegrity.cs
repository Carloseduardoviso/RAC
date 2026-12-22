using RAC.Application;
using RAC.Domain;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Infrastructure;

// Structural integrity of the existing declaration V1 format only.
// Neither SHA nor replay of a declared assessment authenticates its origin.
public static class RacOrganizationTrainingDeclarationIntegrity
{
    public const int MaxJsonChars=32000;
    private const string Schema="RAC_TRAINING_DECLARATION_V1";
    public sealed record Canonical(string AssessmentSha256,string EvidenceJson,string AssessmentStatus);
    public sealed record Inspection(string AssessmentStatus,bool DeclarationIntegrityVerified)
    {
        public bool OriginVerified=>false;
        public bool TrainingVerified=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }
    private sealed record Payload(string Schema,string MemberId,string Role,string PlanId,Guid SubmittedById,
        RacOrganizationTrainingPolicy.Observation[] Observations,string Status,int PassedModules,string[] MissingModules);

    public static Canonical Create(RacOrganizationTrainingPolicy.Plan plan,Guid actor,
        IReadOnlyList<RacOrganizationTrainingPolicy.Observation> observations,DateTimeOffset recordedUtc)
    {
        if(actor==Guid.Empty||recordedUtc==default||observations is null||observations.Count==0)
            throw new ArgumentException("Invalid training declaration.");
        var assessment=RacOrganizationTrainingPolicy.Assess(plan,observations,recordedUtc);
        if(assessment.Status is "INVALID_PLAN" or "INVALID_EVIDENCE" or "EXECUTOR_HOMOLOGATION_REQUIRED")
            throw new InvalidOperationException("Training declaration cannot be assessed.");

        // Keep the exact V1 field names, order, values and serialization used by the store.
        var canonical=observations.OrderBy(x=>x.ModuleId,StringComparer.Ordinal).Select(x=>x with
            {EvidenceSha256=x.EvidenceSha256.ToUpperInvariant(),ObservedUtc=x.ObservedUtc.ToUniversalTime()}).ToArray();
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new {Schema,MemberId=plan.MemberId,
            Role=plan.Role,plan.PlanId,SubmittedById=actor,Observations=canonical,assessment.Status,
            assessment.PassedModules,assessment.MissingModules});
        var json=Encoding.UTF8.GetString(bytes);
        if(json.Length>MaxJsonChars)throw new InvalidOperationException("Training declaration capacity exceeded.");
        return new(Convert.ToHexString(SHA256.HashData(bytes)),json,assessment.Status);
    }

    public static Inspection Inspect(RacOrganizationTrainingPolicy.Plan plan,
        RacOrganizationTrainingAssessmentRecord record,DateTimeOffset now)
    {
        static Inspection Invalid()=>new("INVALID_DECLARATION",false);
        if(plan is null||record is null||record.VerificationStatus!="DECLARED_UNVERIFIED"||
            record.MemberId!=plan.MemberId||record.PlanId!=plan.PlanId||record.SubmittedById==Guid.Empty||
            record.RecordedUtc==default||now==default||record.RecordedUtc>now||
            record.EvidenceJson is not {Length:>0 and <=MaxJsonChars}||
            record.AssessmentSha256 is not {Length:64}||
            record.AssessmentSha256.Any(c=>!(c is >= '0' and <= '9' or >= 'A' and <= 'F')))
            return Invalid();
        try
        {
            var payload=JsonSerializer.Deserialize<Payload>(record.EvidenceJson,new JsonSerializerOptions{MaxDepth=16});
            if(payload is null||payload.Schema!=Schema||payload.MemberId!=record.MemberId||
                payload.Role!=plan.Role||payload.PlanId!=record.PlanId||
                payload.SubmittedById!=record.SubmittedById||payload.Status!=record.AssessmentStatus||
                payload.Observations is null||payload.Observations.Length==0)
                return Invalid();
            var expected=Create(plan,record.SubmittedById,payload.Observations,record.RecordedUtc);
            // Exact byte representation also rejects additional, duplicate, reordered
            // or altered fields even if a new hash was calculated for that JSON.
            if(expected.AssessmentSha256!=record.AssessmentSha256||expected.EvidenceJson!=record.EvidenceJson||
                expected.AssessmentStatus!=record.AssessmentStatus)
                return Invalid();
            return new(record.AssessmentStatus,true);
        }
        catch(JsonException){return Invalid();}
        catch(ArgumentException){return Invalid();}
        catch(InvalidOperationException){return Invalid();}
    }
}
