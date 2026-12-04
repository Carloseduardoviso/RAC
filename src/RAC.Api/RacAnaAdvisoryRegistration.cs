using Microsoft.Extensions.DependencyInjection.Extensions;
using RAC.Infrastructure;
using RAC.Application;

namespace RAC.Api;

public static class RacAnaAdvisoryRegistration
{
    public static IServiceCollection AddRacAnaAdvisory(this IServiceCollection services,IConfiguration configuration)
    {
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
