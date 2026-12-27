using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Documentary consistency of an inert, fictional fixture rehearsal only.
/// Does not invoke, schedule, approve, or implement any remediation action.
/// Hashes and timestamps are declarations, not operational evidence.
/// </summary>
public static class RacSyntheticRemediationReceipt
{
    public enum FixtureKind
    {
        RestoreFixtureState=1,
        RevertFixtureConfiguration=2
    }

    public sealed record Plan(string FixtureId,string ActionId,FixtureKind Kind,DateTimeOffset DeclaredUtc,
        DateTimeOffset ExpiresUtc,TimeSpan Cooldown,DateTimeOffset ApprovalDeclaredUtc,string ApprovalEvidenceSha256,
        string HistoryEvidenceSha256,bool DeclaredNoPriorAttempt,DateTimeOffset? PriorAttemptCompletedUtc,
        string BeforeSha256,string ProposedSha256,string RollbackSha256,string UnaffectedFixtureId,
        string UnaffectedBeforeSha256);

    public sealed record PlanReceipt(Plan Plan,string PlanSha256);

    public sealed record Transcript(string AttemptId,string PlanSha256,string FixtureId,string ActionId,FixtureKind Kind,
        DateTimeOffset StartedUtc,DateTimeOffset CompletedUtc,string BeforeSha256,string ProposedSha256,
        string ReplayedSha256,string RolledBackSha256,string UnaffectedFixtureId,string UnaffectedBeforeSha256,
        string UnaffectedAfterSha256,bool? OutsideEffectsObserved);

    public sealed record Assessment(string Status,IReadOnlyList<string> Reasons,string? PlanSha256,string? EvidenceSha256)
    {
        public bool ApprovalAuthenticated=>false;
        public bool OperationalRollbackVerified=>false;
        public bool OperationalIdempotenceVerified=>false;
        public bool OperationalIsolationVerified=>false;
        public bool ActionAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static PlanReceipt Seal(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if(!FixtureId(plan.FixtureId)||!FixtureId(plan.ActionId)||!FixtureId(plan.UnaffectedFixtureId)||
            plan.FixtureId==plan.UnaffectedFixtureId||
            plan.Kind is not (FixtureKind.RestoreFixtureState or FixtureKind.RevertFixtureConfiguration)||
            plan.DeclaredUtc==default||plan.ExpiresUtc<=plan.DeclaredUtc||plan.Cooldown<=TimeSpan.Zero||
            plan.ApprovalDeclaredUtc<plan.DeclaredUtc||plan.ApprovalDeclaredUtc>=plan.ExpiresUtc||
            !Digest(plan.ApprovalEvidenceSha256)||!Digest(plan.HistoryEvidenceSha256)||
            plan.DeclaredNoPriorAttempt==plan.PriorAttemptCompletedUtc.HasValue||
            plan.PriorAttemptCompletedUtc is { } prior&&(prior==default||prior>plan.DeclaredUtc)||
            !Digest(plan.BeforeSha256)||!Digest(plan.ProposedSha256)||!Digest(plan.RollbackSha256)||
            plan.BeforeSha256==plan.ProposedSha256||plan.RollbackSha256!=plan.BeforeSha256||
            !Digest(plan.UnaffectedBeforeSha256))
            throw new ArgumentException("Invalid declared fixture rehearsal plan.");

        var canonical=plan with
        {
            DeclaredUtc=plan.DeclaredUtc.ToUniversalTime(),
            ExpiresUtc=plan.ExpiresUtc.ToUniversalTime(),
            ApprovalDeclaredUtc=plan.ApprovalDeclaredUtc.ToUniversalTime(),
            PriorAttemptCompletedUtc=plan.PriorAttemptCompletedUtc?.ToUniversalTime()
        };
        return new(canonical,Hash(new{Schema="RAC_SYNTHETIC_REMEDIATION_PLAN_V1",Plan=canonical}));
    }

    public static Assessment Inspect(PlanReceipt? receipt,Transcript? transcript)
    {
        static Assessment Block(string reason)=>new("DECLARED_FIXTURE_REHEARSAL_BLOCKED",
            Array.AsReadOnly(new[]{reason}),null,null);

        PlanReceipt sealedPlan;
        try
        {
            if(receipt is null)return Block("INVALID_PLAN_RECEIPT");
            sealedPlan=Seal(receipt.Plan);
            if(sealedPlan.PlanSha256!=receipt.PlanSha256)return Block("INVALID_PLAN_RECEIPT");
        }
        catch(ArgumentException){return Block("INVALID_PLAN_RECEIPT");}

        var plan=sealedPlan.Plan;
        if(transcript is null||!FixtureId(transcript.AttemptId)||transcript.PlanSha256!=sealedPlan.PlanSha256||
            transcript.FixtureId!=plan.FixtureId||transcript.ActionId!=plan.ActionId||transcript.Kind!=plan.Kind)
            return Block("TRANSCRIPT_BINDING_INVALID");

        if(transcript.StartedUtc<=plan.ApprovalDeclaredUtc||transcript.CompletedUtc<=transcript.StartedUtc||
            transcript.CompletedUtc>plan.ExpiresUtc)
            return Block("TRANSCRIPT_CHRONOLOGY_INVALID");

        // The history is only a declared prior fixture attempt, not a live log.
        if(plan.PriorAttemptCompletedUtc is { } prior&&transcript.StartedUtc-prior<plan.Cooldown)
            return Block("DECLARED_COOLDOWN_NOT_MET");

        // Compare declared fingerprints; no state change, replay, or rollback executes.
        if(transcript.BeforeSha256!=plan.BeforeSha256||transcript.ProposedSha256!=plan.ProposedSha256||
            transcript.ReplayedSha256!=plan.ProposedSha256||transcript.RolledBackSha256!=plan.RollbackSha256)
            return Block("FIXTURE_STATE_MISMATCH");

        if(transcript.UnaffectedFixtureId!=plan.UnaffectedFixtureId||
            transcript.UnaffectedBeforeSha256!=plan.UnaffectedBeforeSha256||
            transcript.UnaffectedAfterSha256!=plan.UnaffectedBeforeSha256||
            transcript.OutsideEffectsObserved is not false)
            return Block("FIXTURE_ISOLATION_MISMATCH");

        var canonical=transcript with
        {
            StartedUtc=transcript.StartedUtc.ToUniversalTime(),
            CompletedUtc=transcript.CompletedUtc.ToUniversalTime()
        };
        // Re-reading the same declaration yields the same documentary receipt,
        // which cannot establish actual execution idempotence or isolation.
        var evidence=Hash(new{Schema="RAC_SYNTHETIC_REMEDIATION_RECEIPT_V1",
            PlanSha256=sealedPlan.PlanSha256,Transcript=canonical});
        return new("DECLARED_FIXTURE_REHEARSAL_ONLY",[],sealedPlan.PlanSha256,evidence);
    }

    private static bool FixtureId(string? value)=>value is {Length:>8 and <=80}&&
        value.StartsWith("fixture-",StringComparison.Ordinal)&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool Digest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
