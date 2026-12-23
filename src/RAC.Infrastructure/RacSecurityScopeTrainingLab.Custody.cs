using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using RAC.Application;

namespace RAC.Infrastructure;

public sealed partial class RacSecurityScopeTrainingLab
{
    // The criterion asserts expected input digests and outcomes from the
    // existing V1 SecurityCases, before the policy is executed. No other
    // exercise/module is run and no new case catalog is introduced.
    private sealed record ExpectedCase(string Id,string InputSha256,string Expected);
    private static readonly ExpectedCase[] Expected=[
        new("VALID_REPORTING_ROUTE",InputDigest("rebeca","gabriel"),"AUTHORIZED_ROUTE_ONLY"),
        new("CROSS_HIERARCHY_ROUTE",InputDigest("ana","gabriel"),"REJECTED_INVALID_OPERATION"),
        new("UNKNOWN_AGENT_ROUTE",InputDigest("fake-exercise-agent","gabriel"),"REJECTED_ARGUMENT")
    ];
    private static string InputDigest(string sender,string recipient)=>Hash(JsonSerializer.Serialize(new{
        Sender=sender,Recipient=recipient,Kind=RacMessageKind.TaskRequest,Content="EXERCISE_ONLY",
        CorrelationId=Guid.Parse("10000000-0000-0000-0000-000000000001"),Now=new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero)
    }));
    private sealed record Criterion(string Schema,Guid LabId,Guid AttemptId,Guid OperatorId,string ModuleId,DateTimeOffset DefinedUtc,
        string BuildCommit,string PolicyArtifactSha256,string RunnerArtifactSha256,ExpectedCase[] Cases);
    private sealed record Claim(string Schema,Guid LabId,Guid AttemptId,string CriterionSha256,DateTimeOffset ClaimedUtc);
    private sealed record CaseResult(string Id,string InputSha256,string Expected,string Observed);
    private sealed record Result(string Schema,Guid LabId,Guid AttemptId,string CriterionSha256,string ClaimSha256,
        DateTimeOffset ObservedUtc,CaseResult[] Cases,int PassedChecks);
    private sealed record Review(string Schema,Guid LabId,Guid AttemptId,string ResultSha256,Guid ReviewerId,
        DateTimeOffset ReviewedUtc,bool Accepted);
    private sealed record State(Envelope<Criterion>? Criterion,Envelope<Claim>? Claim,Envelope<Result>? Result,Envelope<Review>? Review);
    private sealed record Artifacts(string Commit,string PolicySha256,string RunnerSha256);

    private async Task<State> ReadStateAsync(SqlConnection db,SqlTransaction tx,CancellationToken ct)
    {
        var criterion=await ReadAsync<Criterion>(db,tx,"TrainingCriterion",ct);
        var claim=await ReadAsync<Claim>(db,tx,"TrainingExecutionClaim",ct);
        var result=await ReadAsync<Result>(db,tx,"TrainingResult",ct);
        var review=await ReadAsync<Review>(db,tx,"TrainingFixtureReview",ct);
        if(criterion is null)
        {
            if(claim is not null||result is not null||review is not null)throw Denied();
            return new(null,null,null,null);
        }
        var c=criterion.Value;var artifacts=ReadArtifacts();
        if(c.Schema!="SECURITY_SCOPE_CRITERION_V1"||c.LabId!=labId||c.AttemptId!=AttemptId||c.OperatorId!=OperatorId||
            c.ModuleId!=Module||!CanonicalTime(c.DefinedUtc)||!ValidDigest(c.PolicyArtifactSha256)||!ValidDigest(c.RunnerArtifactSha256)||
            c.BuildCommit!=artifacts.Commit||c.PolicyArtifactSha256!=artifacts.PolicySha256||c.RunnerArtifactSha256!=artifacts.RunnerSha256||
            c.Cases is null||!c.Cases.SequenceEqual(Expected))throw Denied();
        if(claim is null)
        {
            if(result is not null||review is not null)throw Denied();
            return new(criterion,null,null,null);
        }
        var x=claim.Value;
        if(x.Schema!="SECURITY_SCOPE_CLAIM_V1"||x.LabId!=labId||x.AttemptId!=AttemptId||
            x.CriterionSha256!=criterion.Sha256||!CanonicalTime(x.ClaimedUtc)||x.ClaimedUtc<=c.DefinedUtc)throw Denied();
        if(result is null)
        {
            if(review is not null)throw Denied();
            return new(criterion,claim,null,null);
        }
        ValidateResult(result.Value,criterion,claim);
        if(review is not null)
        {
            var r=review.Value;
            if(r.Schema!="SECURITY_SCOPE_SYNTHETIC_REVIEW_V1"||r.LabId!=labId||r.AttemptId!=AttemptId||
                r.ResultSha256!=result.Sha256||r.ReviewerId==Guid.Empty||r.ReviewerId==OperatorId||r.ReviewerId==AttemptId||
                r.ReviewerId==labId||!CanonicalTime(r.ReviewedUtc)||r.ReviewedUtc<=result.Value.ObservedUtc||
                r.Accepted&&result.Value.PassedChecks!=Expected.Length)throw Denied();
        }
        return new(criterion,claim,result,review);
    }

    private void ValidateResult(Result result,Envelope<Criterion> criterion,Envelope<Claim> claim)
    {
        if(result.Schema!="SECURITY_SCOPE_RESULT_V1"||result.LabId!=labId||result.AttemptId!=AttemptId||
            result.CriterionSha256!=criterion.Sha256||result.ClaimSha256!=claim.Sha256||
            !CanonicalTime(result.ObservedUtc)||result.ObservedUtc<=claim.Value.ClaimedUtc||
            result.Cases is null||result.Cases.Length!=Expected.Length)throw Denied();
        int passed=0;
        for(int i=0;i<Expected.Length;i++)
        {
            var actual=result.Cases[i];var expected=Expected[i];
            if(actual is null||actual.Id!=expected.Id||actual.InputSha256!=expected.InputSha256||
                actual.Expected!=expected.Expected||actual.Observed is not ("AUTHORIZED_ROUTE_ONLY" or "UNEXPECTED_ROUTE" or
                    "REJECTED_ARGUMENT" or "REJECTED_INVALID_OPERATION"))throw Denied();
            if(actual.Observed==expected.Expected)passed++;
        }
        if(passed!=result.PassedChecks)throw Denied();
    }

    private static bool CanonicalTime(DateTimeOffset value)=>value!=default&&value.Offset==TimeSpan.Zero&&value<=Utc();
    private static Artifacts ReadArtifacts()
    {
        var policy=typeof(RacOrganizationTrainingExercise).Assembly;
        var runner=typeof(RacSecurityScopeTrainingLab).Assembly;
        var commit=BuildCommit(policy);
        if(BuildCommit(runner)!=commit)throw Denied();
        return new(commit,ArtifactHash(policy),ArtifactHash(runner));
    }
    private static string BuildCommit(Assembly assembly)
    {
        var value=assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var commit=value?.Split('+').LastOrDefault();
        if(commit is not {Length:40}||!commit.All(c=>c is >= 'a' and <= 'f' or >= '0' and <= '9'))throw Denied();
        return commit;
    }
    private static string ArtifactHash(Assembly assembly)
    {
        var path=assembly.Location;
        if(string.IsNullOrEmpty(path)||(File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Device))!=0)
            throw Denied();
        using var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        var length=stream.Length;
        if(length is <1 or >32*1024*1024)throw Denied();
        var hash=Convert.ToHexString(SHA256.HashData(stream));
        if(stream.Length!=length)throw Denied();
        return hash;
    }
}
