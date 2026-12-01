using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Application;
using RAC.Domain;
namespace RAC.Tests;
public sealed class IndependentResearchReviewerTests
{
    [Theory]
    [InlineData(true,true,true,true)]
    [InlineData(false,true,true,false)]
    [InlineData(true,false,true,false)]
    [InlineData(true,true,false,false)]
    public async Task RequiresAuthenticatedReviewerAndActualPolicy(bool authenticated,bool allowed,bool matching,bool expected)
    {
        var services=new ServiceCollection();
        services.AddLogging();
        services.AddRacAuthentication(true);
        using var provider=services.BuildServiceProvider();
        var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.Name,matching?"reviewer":"other"),new Claim(ClaimTypes.Role,allowed?RacRoles.RiskReviewer:RacRoles.Operator)},authenticated?RacAuthentication.Scheme:null));
        var approval=new IndependentResearchHumanApproval.Evidence(Guid.NewGuid(),"reviewer",new string('A',64),DateTimeOffset.UtcNow);
        var adapter=new IndependentResearchReviewer(provider.GetRequiredService<IAuthorizationService>());
        if(expected)Assert.Equal("reviewer",await adapter.ValidateIdentityAsync(principal,approval));
        else await Assert.ThrowsAsync<InvalidOperationException>(()=>adapter.ValidateIdentityAsync(principal,approval));
    }
}
