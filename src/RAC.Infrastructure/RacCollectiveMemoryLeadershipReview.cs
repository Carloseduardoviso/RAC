using RAC.Application;

namespace RAC.Infrastructure;

// No production review is accepted until a trusted evidence verifier is integrated.
internal sealed class RacCollectiveMemoryLeadershipReview
{
    internal Task<RacCollectiveMemoryReview.Decision> RecordAnaAsync(Guid memoryId,string evidenceId,bool approved,CancellationToken ct)
        => PendingVerification();

    internal Task<RacCollectiveMemoryReview.Decision> RecordRebecaAsync(Guid memoryId,string evidenceId,bool approved,CancellationToken ct)
        => PendingVerification();

    internal Task<RacCollectiveMemoryReview.Decision> RecordCarlosAsync(Guid memoryId,string evidenceId,bool approved,CancellationToken ct)
        => PendingVerification();

    private static Task<RacCollectiveMemoryReview.Decision> PendingVerification()
        => Task.FromResult(new RacCollectiveMemoryReview.Decision("EVIDENCE_NOT_VERIFIED",false,false));
}
