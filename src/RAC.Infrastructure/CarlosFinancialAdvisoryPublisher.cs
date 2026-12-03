using RAC.Application;
namespace RAC.Infrastructure;
public sealed class CarlosFinancialAdvisoryPublisher(CarlosFinancialEvidenceService service,RacAgentMessageStore messages,RacIndividualMemoryReader? individualMemory=null)
{
    public async Task<RacAgentMessage> PublishAsync(Guid correlationId,Guid rafaelTask,Guid samuelTask,Guid miguelTask,
        DateTimeOffset observedUtc,TimeSpan maximumAge,CancellationToken ct)
    {
        if(maximumAge<=TimeSpan.Zero || maximumAge>TimeSpan.FromDays(1)) throw new ArgumentException("Invalid evidence window.");
        if(correlationId==Guid.Empty) throw new ArgumentException("Invalid advisory correlation.");
        if(individualMemory is not null)
            await new RacIndividualExecutorMemoryAccess(new RacCollectiveExecutorBoundary(this),individualMemory).ReadAsync(this,100,ct);
        var result=await service.ReviewAsync(rafaelTask,samuelTask,miguelTask,observedUtc,maximumAge,ct);
        var message=CarlosFinancialAdvisoryReport.CreateForPublication(correlationId,result,rafaelTask,samuelTask,miguelTask,observedUtc,maximumAge);
        return await messages.SaveFinancialAdvisoryAsync(message,ct);
    }
}
