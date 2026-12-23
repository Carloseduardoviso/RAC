using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using RAC.Api;
using RAC.Infrastructure;
using Xunit;
namespace RAC.Tests;
public sealed class RacAnaAdvisoryEndpointsTests
{
    [Fact]
    public async Task AdvisoryEndpointsRequireRiskReviewerAndUseReadAndExplicitPublishMethods()
    {
        var builder=WebApplication.CreateBuilder();
        builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=Unused;Integrated Security=True"));
        await using var app=builder.Build();
        app.MapRacAnaAdvisories();
        var endpoints=((IEndpointRouteBuilder)app).DataSources.SelectMany(x=>x.Endpoints).Cast<RouteEndpoint>().ToArray();

        // Keep this list explicit: new routes, duplicate routes, verb changes,
        // extra authorization metadata and anonymous access must fail the guard.
        // Stage13 added owner-only readiness (b55cb76) and registry (a88bf2a).
        var expected = new (string Path, string Policy, string Method)[]
        {
            ("/api/ana/research/freeze-audit/{configurationId}", "RacRiskReviewer", "GET"),
            ("/api/ana/advisories", "RacRiskReviewer", "GET"),
            ("/api/ana/rebeca/market-review", "RacRiskReviewer", "POST"),
            ("/api/ana/local-checklist/rehearsal", "RacWalletOwner", "POST"),
            ("/api/ana/local-checklist/readiness", "RacWalletOwner", "GET"),
            ("/api/ana/local-checklist/registry", "RacWalletOwner", "GET")
        };

        Assert.Equal(expected.Length, endpoints.Length);
        foreach (var route in expected)
        {
            var endpoint=Assert.Single(endpoints,x=>x.RoutePattern.RawText==route.Path);
            var authorization=Assert.Single(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
            Assert.Equal(route.Policy,authorization.Policy);
            Assert.Equal(new[]{route.Method},endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
        }
    }
}
