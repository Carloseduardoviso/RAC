using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveMemoryAuthorizationInspectionTests
{
    private sealed class FakeAudit(RacCollectiveMemoryAuditReader.Snapshot? snapshot)
        :IRacCollectiveMemoryAuditQuery
    {
        internal int Calls;
        public Task<RacCollectiveMemoryAuditReader.Snapshot?> ReadAsync(Guid memoryId,CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(snapshot);
        }
    }

    [Theory]
    [InlineData("REVIEW_COMPLETE")]
    [InlineData("PENDING_REVIEW")]
    [InlineData("REJECTED")]
    [InlineData("INVALID_REVIEW")]
    public async Task RecordedReviewsCannotConferAuthorization(string state)
    {
        var id=Guid.NewGuid();
        var origin=new RacCollectiveMemoryProvenanceReader.Origin(
            id,"rebeca",DateTimeOffset.UtcNow,"KNOWLEDGE","1",DateTimeOffset.UtcNow,
            "10.1234/review",null,null);
        var reviews=new[]{
            new RacCollectiveMemoryHistoryReader.ReviewEntry("ana","unverified-a",true,DateTimeOffset.UtcNow),
            new RacCollectiveMemoryHistoryReader.ReviewEntry("rebeca","unverified-b",true,DateTimeOffset.UtcNow),
            new RacCollectiveMemoryHistoryReader.ReviewEntry("carlos","unverified-c",true,DateTimeOffset.UtcNow)
        };
        var history=new RacCollectiveMemoryHistoryReader.History(
            id,"rebeca",DateTimeOffset.UtcNow,reviews,state);
        var audit=new FakeAudit(new(origin,history));
        var inspection=await new RacCollectiveMemoryAuthorizationInspection(audit).InspectAsync(id,default);
        Assert.NotNull(inspection);
        Assert.Equal(state,inspection.RecordedState);
        Assert.Equal("AUTHENTICATED_EVIDENCE_REQUIRED",inspection.AuthorizationStatus);
        Assert.Equal(new[]{"ana","rebeca","carlos"},inspection.RecordedReviewers);
        Assert.False(inspection.EligibleForResearchSharing);
        Assert.False(inspection.TradingAuthorized);
        Assert.Equal(1,audit.Calls);
    }

    [Fact]
    public async Task MissingAndCancelledMemoryDoNotAuthorize()
    {
        var audit=new FakeAudit(null);
        var service=new RacCollectiveMemoryAuthorizationInspection(audit);
        Assert.Null(await service.InspectAsync(Guid.Empty,default));
        Assert.Equal(0,audit.Calls);
        Assert.Null(await service.InspectAsync(Guid.NewGuid(),default));
        Assert.Equal(1,audit.Calls);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            ()=>service.InspectAsync(Guid.NewGuid(),new CancellationToken(true)));
        Assert.Equal(1,audit.Calls);
    }

    [Fact]
    public async Task MissingAuditServiceIsRejected()
    {
        var service=new RacCollectiveMemoryAuthorizationInspection(null!);
        await Assert.ThrowsAsync<ArgumentNullException>(
            ()=>service.InspectAsync(Guid.NewGuid(),default));
    }
}
