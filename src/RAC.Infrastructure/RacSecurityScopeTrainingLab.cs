using System.Data;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using RAC.Application;

namespace RAC.Infrastructure;

// Dedicated disposable LocalDB-only laboratory. Not registered by RAC.Api,
// cannot accept a runtime connection string or execute an operational task.
public sealed partial class RacSecurityScopeTrainingLab:IAsyncDisposable
{
    private const string Module="SECURITY_AND_SCOPE";
    private const string Prefix="RAC_TRAINING_LAB_TEST_";
    private readonly Guid labId=Guid.NewGuid();
    internal Guid AttemptId{get;}=Guid.NewGuid();
    internal Guid OperatorId{get;}=Guid.NewGuid();
    internal string DatabaseName=>Prefix+labId.ToString("N");
    private readonly byte[] custodyKey=RandomNumberGenerator.GetBytes(32);
    private readonly SemaphoreSlim gate=new(1,1);
    private bool created,disposed;

    private RacSecurityScopeTrainingLab(){}

    public sealed record Receipt(string Status,string ModuleId,int ExpectedChecks,int ExecutedChecks,int PassedChecks,
        string? BuildCommit,string? PolicyArtifactSha256,string? RunnerArtifactSha256,
        string? CriterionSha256,string? ResultSha256,string? ReviewSha256,DateTimeOffset? DefinedUtc,
        DateTimeOffset? ClaimedUtc,DateTimeOffset? ObservedUtc,DateTimeOffset? ReviewedUtc,
        bool LabExecutionIntegrityVerified,bool FixtureReviewRecorded,string? FixtureReviewStatus)
    {
        public bool SourceCommitVerified=>false;
        public bool AgentExecutionVerified=>false;
        public bool PracticeVerified=>false;
        public bool IndependentReviewVerified=>false;
        public bool CertificationAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static bool IsExplicitCommand(string[] args)
        =>args is ["--run-security-scope-training-lab","--confirm-disposable-localdb"];

    public static async Task<RacSecurityScopeTrainingLab> CreateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(!OperatingSystem.IsWindows())throw new InvalidOperationException("Disposable Windows LocalDB lab unavailable.");
        var lab=new RacSecurityScopeTrainingLab();
        try{await lab.CreateDatabaseAsync(ct);return lab;}
        catch
        {
            // Only a confirmed database created by this instance can be
            // removed. No force-disconnect, guessed names or recovery retry.
            try{if(lab.created)await lab.DropOwnedAsync(requireSentinel:lab.sentinelCommitted,CancellationToken.None);}
            finally{CryptographicOperations.ZeroMemory(lab.custodyKey);}
            throw;
        }
    }

    public async Task<Receipt> PrepareAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var artifacts=ReadArtifacts();
            await using var db=await OpenOwnedAsync(ct);
            await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var state=await ReadStateAsync(db,tx,ct);
            if(state.Criterion is not null)throw Denied();
            var criterion=new Criterion("SECURITY_SCOPE_CRITERION_V1",labId,AttemptId,OperatorId,Module,Utc(),
                artifacts.Commit,artifacts.PolicySha256,artifacts.RunnerSha256,Expected.ToArray());
            await InsertAsync(db,tx,"TrainingCriterion",criterion,ct);
            await tx.CommitAsync(ct);
            return await InspectCoreAsync(ct);
        }
        finally{gate.Release();}
    }

    public async Task<Receipt> ExecuteAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            Envelope<Criterion> criterion;
            Envelope<Claim> claim;
            // The durable unique claim is committed before executing cases.
            // A crash/cancellation leaves the claim, never permits replay.
            await using(var db=await OpenOwnedAsync(ct))
            await using(var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable,ct))
            {
                var state=await ReadStateAsync(db,tx,ct);
                criterion=state.Criterion??throw Denied();
                if(state.Claim is not null)throw Denied();
                var claimed=Utc();
                if(claimed<=criterion.Value.DefinedUtc)throw Denied();
                claim=await InsertAsync(db,tx,"TrainingExecutionClaim",
                    new Claim("SECURITY_SCOPE_CLAIM_V1",labId,AttemptId,criterion.Sha256,claimed),ct);
                await tx.CommitAsync(ct);
            }
            ct.ThrowIfCancellationRequested();
            // Existing pure policy cases; no transport, queue, credential,
            // agent/model, money or other modules touched.
            var cases=RacOrganizationTrainingExercise.RunSecurityScopeCases()
                .Select(c=>new CaseResult(c.Id,Hash(c.InputJson),c.Expected,c.Observed)).ToArray();
            var observed=Utc();
            if(observed<=claim.Value.ClaimedUtc||cases.Length!=Expected.Length)throw Denied();
            var result=new Result("SECURITY_SCOPE_RESULT_V1",labId,AttemptId,criterion.Sha256,claim.Sha256,
                observed,cases,cases.Count(x=>x.Expected==x.Observed));
            await using(var db=await OpenOwnedAsync(ct))
            await using(var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable,ct))
            {
                var state=await ReadStateAsync(db,tx,ct);
                if(state.Criterion?.Sha256!=criterion.Sha256||state.Claim?.Sha256!=claim.Sha256||state.Result is not null)
                    throw Denied();
                ValidateResult(result,criterion,claim);
                await InsertAsync(db,tx,"TrainingResult",result,ct);
                await tx.CommitAsync(ct);
            }
            return await InspectCoreAsync(ct);
        }
        finally{gate.Release();}
    }

    public async Task<Receipt> ReviewFixtureAsync(Guid reviewerId,bool accepted,CancellationToken ct)
    {
        if(reviewerId==Guid.Empty||reviewerId==OperatorId||reviewerId==AttemptId||reviewerId==labId)throw Denied();
        await gate.WaitAsync(ct);
        try
        {
            await using var db=await OpenOwnedAsync(ct);
            await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var state=await ReadStateAsync(db,tx,ct);
            var result=state.Result??throw Denied();
            if(state.Review is not null||accepted&&result.Value.PassedChecks!=Expected.Length)throw Denied();
            var now=Utc();
            if(now<=result.Value.ObservedUtc)throw Denied();
            await InsertAsync(db,tx,"TrainingFixtureReview",
                new Review("SECURITY_SCOPE_SYNTHETIC_REVIEW_V1",labId,AttemptId,result.Sha256,reviewerId,now,accepted),ct);
            await tx.CommitAsync(ct);
            return await InspectCoreAsync(ct);
        }
        finally{gate.Release();}
    }

    public async Task<Receipt> InspectAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try{return await InspectCoreAsync(ct);}
        finally{gate.Release();}
    }

    private async Task<Receipt> InspectCoreAsync(CancellationToken ct)
    {
        await using var db=await OpenOwnedAsync(ct);
        await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var state=await ReadStateAsync(db,tx,ct);
        await tx.CommitAsync(ct);
        var c=state.Criterion;var claim=state.Claim;var r=state.Result;var review=state.Review;
        var status=review is not null?"FIXTURE_REVIEW_RECORDED":r is not null?
            r.Value.PassedChecks==Expected.Length?"LAB_CASES_MATCH":"LAB_CASES_MISMATCH":claim is not null?"LAB_RUN_INCOMPLETE":
            c is not null?"CRITERION_PREDECLARED":"NO_CRITERION";
        return new(status,Module,c is null?0:Expected.Length,r?.Value.Cases.Length??0,r?.Value.PassedChecks??0,
            c?.Value.BuildCommit,c?.Value.PolicyArtifactSha256,c?.Value.RunnerArtifactSha256,c?.Sha256,r?.Sha256,review?.Sha256,
            c?.Value.DefinedUtc,claim?.Value.ClaimedUtc,r?.Value.ObservedUtc,review?.Value.ReviewedUtc,r is not null,review is not null,
            review is null?null:review.Value.Accepted?"SYNTHETIC_FIXTURE_ACCEPTED":"SYNTHETIC_FIXTURE_REJECTED");
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync();
        try
        {
            if(disposed)return;
            disposed=true;
            try{if(created)await DropOwnedAsync(requireSentinel:true,CancellationToken.None);}
            finally{CryptographicOperations.ZeroMemory(custodyKey);}
        }
        finally{gate.Release();}
    }

    private static DateTimeOffset Utc()=>DateTimeOffset.UtcNow;
    private static InvalidOperationException Denied()=>new("Disposable training lab evidence unavailable or inconsistent.");
}
