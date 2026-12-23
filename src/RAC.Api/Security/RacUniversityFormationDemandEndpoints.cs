using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Api.Security;

internal static partial class RacUniversityCurriculumEndpoints
{
    private const string FormationPath="/api/admin/university/formation-demand";
    private static readonly Regex CanonicalFormationTarget=new(
        @"\A/api/admin/university/formation-demand\?capacityPerSpecialist=([1-9][0-9]{0,3})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static async Task<IResult> ReadFormationDemandAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>100||http.Request.ContentLength>0||
            http.Request.Headers.TransferEncoding.Count>0)return Results.BadRequest();
        var match=CanonicalFormationTarget.Match(raw);
        if(!match.Success||!int.TryParse(match.Groups[1].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var unit)||
            unit is <1 or >1000)return Results.BadRequest();
        try
        {
            var gaps=await new RacOrganizationDemandReader(factory).ReadForOwnerAsync(http.User,unit,ct);
            // Only competencies/aggregates and curriculum templates, never
            // task/member IDs, names, descriptions, proposals or plan IDs.
            return Results.Ok(new{
                capacityPerSpecialist=unit,status="DECLARED_CAPACITY_ASSUMPTION",
                gaps=gaps.Select(x=>new{role=x.Role,pendingTasks=x.PendingTasks,plannedCapacity=x.AvailableCapacity,
                    pendingCandidates=x.PendingAgents,estimatedMissingAgents=x.MissingAgents,
                    requiredModules=RacOrganizationTrainingPolicy.DescribeSpecialistModules(x.Role)}).ToArray(),
                availabilityVerified=false,registrationAuthorized=false,trainingAuthorized=false,
                certificationAuthorized=false,activationAuthorized=false,tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException or ArgumentException)&&
            !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }
}