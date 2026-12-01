using RAC.Infrastructure;
using RAC.Application;
namespace RAC.Api;

public static class GabrielDynamicHistoricalRegistration
{
    public static IServiceCollection AddGabrielDynamicHistoricalSource(this IServiceCollection services,IConfiguration configuration)
    {
        if(!configuration.GetValue<bool>("Specialists:Gabriel:DynamicHistoricalEnabled",false)) return services;
        services.AddHttpClient<GabrielPublicArchiveClient>()
            .ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false});
        var persist=configuration.GetValue<bool>("Specialists:Gabriel:QuantitativeMemoryEnabled",false);
        if(persist) { services.AddSingleton<ResearchQuantitativeExecutionStore>(); services.AddSingleton<ResearchExecutionManifestStore>(); }
        var freeze=configuration.GetValue<bool>("Specialists:Gabriel:IndependentFreezeEnabled",false);
        if(freeze && !persist) throw new InvalidOperationException("Independent freeze requires quantitative memory.");
        var window=(configuration["Specialists:Gabriel:IndependentWindowVersion"] ?? "V1") switch
        {
            "V1"=>IndependentResearchWindow.V1,
            "V2"=>IndependentResearchWindow.V2,
            _=>throw new InvalidOperationException("Unknown independent research window.")
        };
        if(freeze)
            services.AddSingleton<IndependentResearchFreezeStore>(sp=>new(sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<RacDbContext>>(),TimeProvider.System,window));
        if(configuration.GetValue<bool>("Specialists:Gabriel:IndependentCollectionEnabled",false))
        {
            if(!freeze)throw new InvalidOperationException("Independent collection requires frozen research.");
            services.AddSingleton<IndependentResearchEvidenceStore>(sp=>new(sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<RacDbContext>>(),sp.GetRequiredService<IndependentResearchFreezeStore>(),TimeProvider.System));
            services.AddSingleton<IndependentResearchCollector>(sp=>new(sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<RacDbContext>>(),sp.GetRequiredService<IndependentResearchFreezeStore>(),sp.GetRequiredService<IndependentResearchEvidenceStore>(),sp.GetRequiredService<GabrielPublicArchiveClient>(),TimeProvider.System));
            services.AddHostedService<IndependentResearchCollectorWorker>();
        }
        services.AddSingleton<GabrielDynamicHistoricalSource>(sp=>new(
            sp.GetRequiredService<GabrielPublicArchiveClient>(),
            persist?sp.GetRequiredService<ResearchQuantitativeExecutionStore>():null,
            persist?sp.GetRequiredService<ResearchExecutionManifestStore>():null, freeze?sp.GetRequiredService<IndependentResearchFreezeStore>():null));
        services.AddSingleton<Func<IReadOnlyList<string>,CancellationToken,Task<string>>>(sp=>
            sp.GetRequiredService<GabrielDynamicHistoricalSource>().ReadAsync);
        return services;
    }
}
