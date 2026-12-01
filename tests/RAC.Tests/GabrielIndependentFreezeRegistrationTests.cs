using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class GabrielIndependentFreezeRegistrationTests
{
    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void FreezeRegistrationRequiresExplicitOptIn(bool memory,bool freeze)
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Specialists:Gabriel:DynamicHistoricalEnabled"]="true",
            ["Specialists:Gabriel:QuantitativeMemoryEnabled"]=memory.ToString(),
            ["Specialists:Gabriel:IndependentFreezeEnabled"]=freeze.ToString()
        }).Build();
        var services=new ServiceCollection();
        services.AddGabrielDynamicHistoricalSource(config);
        Assert.Equal(freeze,services.Any(x=>x.ServiceType==typeof(IndependentResearchFreezeStore)));
    }
    [Fact]
    public void FreezeWithoutMemoryIsRejected()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Specialists:Gabriel:DynamicHistoricalEnabled"]="true",
            ["Specialists:Gabriel:IndependentFreezeEnabled"]="true"
        }).Build();
        Assert.Throws<InvalidOperationException>(()=>new ServiceCollection().AddGabrielDynamicHistoricalSource(config));
    }
    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    [InlineData(false,true)]
    public void CollectionRequiresExplicitOptIn(bool freeze,bool collect)
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Specialists:Gabriel:DynamicHistoricalEnabled"]="true",
            ["Specialists:Gabriel:QuantitativeMemoryEnabled"]="true",
            ["Specialists:Gabriel:IndependentFreezeEnabled"]=freeze.ToString(),
            ["Specialists:Gabriel:IndependentCollectionEnabled"]=collect.ToString(),
            ["Specialists:Gabriel:IndependentWindowVersion"]="V2"
        }).Build();
        var services=new ServiceCollection();
        if(collect && !freeze){Assert.Throws<InvalidOperationException>(()=>services.AddGabrielDynamicHistoricalSource(config));return;}
        services.AddGabrielDynamicHistoricalSource(config);
        Assert.Equal(collect,services.Any(x=>x.ServiceType==typeof(IndependentResearchCollector)));
        Assert.Equal(collect,services.Any(x=>x.ImplementationType==typeof(IndependentResearchCollectorWorker)));
    }
}
