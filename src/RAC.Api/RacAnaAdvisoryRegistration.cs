using Microsoft.Extensions.DependencyInjection.Extensions;
using RAC.Infrastructure;
using RAC.Application;

namespace RAC.Api;

public static class RacAnaAdvisoryRegistration
{
    public static IServiceCollection AddRacAnaAdvisory(this IServiceCollection services,IConfiguration configuration)
    {
        RacAnaLocalChecklistEndpoints.AddRacAnaLocalChecklist(services,configuration);
        if(!configuration.GetValue<bool>("Specialists:AnaAdvisory:Enabled",false)) return services;
        services.TryAddSingleton<RacAgentHeartbeatMonitor>();
        services.AddSingleton<RacAgentMessageStore>();
        services.AddSingleton<IRacNewsCalendar>(sp=>sp.GetRequiredService<RebecaNewsCalendar>());
        services.AddSingleton<RebecaMarketEvidenceReader>();
        services.AddSingleton<RebecaMarketAdvisory>();
        services.AddSingleton<RebecaMarketAdvisoryPublisher>(sp=>new(
            sp.GetRequiredService<RebecaMarketAdvisory>(),
            sp.GetRequiredService<RacAgentMessageStore>(),
            configuration.GetValue<bool>("Specialists:Rebeca:IndividualMemoryEnabled",false)
                ?new RacIndividualMemoryReader(sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<RacDbContext>>())
                :null));
        if(configuration.GetValue<bool>("ResearchCustody:AdvisoryEnabled",false))
        {
            bool Enabled()=>configuration.GetValue<bool>("ResearchCustody:AdvisoryEnabled",false) &&
                configuration.GetValue<bool>("ResearchCustody:StatusEnabled",false) &&
                configuration.GetValue<bool>("ResearchCustody:MonitorEnabled",false) &&
                configuration.GetValue<bool>("ResearchCustody:HistoryEnabled",false) &&
                configuration.GetValue<bool>("ResearchCustody:AlertsEnabled",false) &&
                configuration.GetValue<bool>("ResearchCustody:ReceiptsEnabled",false);
            if(!Enabled() || !Guid.TryParse(configuration["ResearchCustody:AlertStreamId"],out var id) || id==Guid.Empty)
                throw new InvalidOperationException("Custody advisory requires the complete monitoring and delivery chain.");
            services.AddSingleton(sp=>new RacAnaCustodyEvidenceReview(
                sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<RacDbContext>>(),id,()=>
                {
                    if(!Enabled())return null;
                    var monitor=sp.GetRequiredService<RacResearchCustodyMonitor>().ReadSnapshot();
                    var latest=sp.GetRequiredService<RacResearchCustodyHistory>().Read(1).Events.SingleOrDefault();
                    if(latest is null || monitor.CheckedUtc is not DateTimeOffset checkedUtc || monitor.State!=latest.State)return null;
                    return new RacAnaCustodyEvidenceReview.Anchor(latest.Sequence,latest.ObservedUtc,latest.State,checkedUtc);
                },sp.GetService<RacResearchCustodyIncidentInventory>()));
        }
        services.AddSingleton<RacAnaRecentReview>();
        services.AddSingleton<RacAnaAdvisoryStore>();
        if(configuration.GetValue<bool>("Specialists:AnaAdvisory:ReviewRequestsEnabled",false))
            services.AddSingleton<RacAnaReviewRequestStore>();
        // Separate opt-in; never enables trading or request generation.
        if(configuration.GetValue<bool>("Specialists:AnaAdvisory:CarlosBatchEnabled",false))
        {
            services.AddSingleton<CarlosRafaelEvidenceReader>();
            services.AddSingleton<CarlosSamuelEvidenceReader>();
            services.AddSingleton<CarlosMiguelEvidenceReader>();
            services.AddSingleton<CarlosFinancialEvidenceService>();
            services.AddSingleton<CarlosFinancialAdvisoryPublisher>(sp=>new(
                sp.GetRequiredService<CarlosFinancialEvidenceService>(),
                sp.GetRequiredService<RacAgentMessageStore>(),
                configuration.GetValue<bool>("Specialists:Carlos:IndividualMemoryEnabled",false)
                    ?new RacIndividualMemoryReader(sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<RacDbContext>>())
                    :null));
            services.AddSingleton<CarlosReviewRequestPublisher>();
            services.AddSingleton<CarlosReviewRequestBatch>(sp=>new(
                sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<RacDbContext>>(),
                sp.GetRequiredService<CarlosReviewRequestPublisher>(),
                (run,ct)=>RacAgentHeartbeatExecution.RunAsync(
                    sp.GetRequiredService<RacAgentHeartbeatMonitor>(),"carlos",run,ct)));
        }
        // Separate opt-in: add read-only SQL capital provenance to Ana's automatic advisory.
        if(configuration.GetValue<bool>("Specialists:AnaAdvisory:PersistedCapitalReviewEnabled",false))
        {
            services.AddSingleton<RafaelCapitalReader>();
            services.AddSingleton<RacAnaPersistedCapitalReview>();
        }
        services.AddSingleton<RacAnaAdvisoryCycle>(sp=>new RacAnaAdvisoryCycle(
            sp.GetRequiredService<RacAnaRecentReview>(),
            sp.GetRequiredService<RacAnaAdvisoryStore>(),
            sp.GetService<RacAnaReviewRequestStore>(),
            sp.GetService<CarlosReviewRequestBatch>(),
            sp.GetService<RacAnaPersistedCapitalReview>()));
        if(configuration.GetValue<bool>("Specialists:AnaAdvisory:IndividualMemoryEnabled",false))
            services.AddSingleton<RacAnaMemoryAwareAdvisoryCycle>(sp=>new(
                sp.GetRequiredService<RacAnaAdvisoryCycle>(),
                sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<RacDbContext>>(),
                (messages,tasks)=>sp.GetRequiredService<ILogger<RacAnaAdvisoryWorker>>()
                    .LogInformation("Ana individual memory read: {Messages} messages; {Tasks} tasks.",messages,tasks)));
        services.AddHostedService<RacAnaAdvisoryWorker>(sp=>
        {
            var original=sp.GetRequiredService<RacAnaAdvisoryCycle>();
            var memory=sp.GetService<RacAnaMemoryAwareAdvisoryCycle>();
            Func<DateTimeOffset,TimeSpan,CancellationToken,Task<RacAnaAdvisoryResult>> run=
                memory is null?original.RunAsync:memory.RunAsync;
            return new RacAnaAdvisoryWorker(run,
                sp.GetRequiredService<ILogger<RacAnaAdvisoryWorker>>(),
                heartbeat: sp.GetRequiredService<RacAgentHeartbeatMonitor>());
        });
        return services;
    }
}
