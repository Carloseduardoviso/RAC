using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static partial class RacUniversityCurriculumWebProxy
{
    private const string RetrainingPath="/api/admin/university/retraining";
    private static readonly Regex RetrainingTarget=new(
        @"\A/api/admin/university/retraining\?memberId=([a-z0-9][a-z0-9_-]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly string[] RetrainingCounts=["recentPassedCount","recentFailedCount","stalePassedCount",
        "staleFailedCount","reusedDigestObservationCount"];

    private static bool ValidRetraining(JsonElement data,string member)
    {
        if(!Exact(data,["memberId","planId","status","reviewHorizonDays","declarationCount","declarationIntegrityVerified",
            "knownSyntheticArtifactDeclared","modules",..CompetencyFlags])||
            String(data,"memberId")!=member||
            !BoundedNumber(data,"reviewHorizonDays",90,out var days)||days!=90||
            CompetencyFlags.Any(flag=>data.GetProperty(flag).ValueKind!=JsonValueKind.False)||
            !TryCount(data,"declarationCount",out var declarations)||
            data.GetProperty("declarationIntegrityVerified").ValueKind!=(declarations>0?JsonValueKind.True:JsonValueKind.False)||
            data.GetProperty("knownSyntheticArtifactDeclared").ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return false;
        var list=data.GetProperty("modules");
        if(list.ValueKind!=JsonValueKind.Array||list.GetArrayLength()>7)return false;
        var ids=new List<string>();
        var total=0;var reused=0;var requiresReview=false;
        foreach(var module in list.EnumerateArray())
        {
            if(!Exact(module,["moduleId","status",..RetrainingCounts])||String(module,"moduleId") is not { } id||
                !TryCount(module,"recentPassedCount",out var recentPass)||!TryCount(module,"recentFailedCount",out var recentFail)||
                !TryCount(module,"stalePassedCount",out var stalePass)||!TryCount(module,"staleFailedCount",out var staleFail)||
                !TryCount(module,"reusedDigestObservationCount",out var repeated))return false;
            var count=recentPass+recentFail+stalePass+staleFail;
            if(count>declarations||repeated>count)return false;
            var status=count==0?"NO_DECLARATIONS":recentFail+staleFail>0||repeated>0?"REVIEW_AND_RETRAINING_RECOMMENDED":
                recentPass+recentFail==0?"STALE_DECLARATIONS":"RECENT_DECLARATIONS_UNVERIFIED";
            if(String(module,"status")!=status)return false;
            requiresReview|=status!="RECENT_DECLARATIONS_UNVERIFIED";total+=count;reused+=repeated;ids.Add(id);
        }

        // The API intentionally omits role, so allow only a known canonical V1
        // plan with the identical ordered modules. The browser additionally
        // binds the exact current curriculum, and the API validates its registry.
        string[] roles=[..FormationRoles,"COORDINATION","RESEARCH","RISK","PAPER_TRADING"];
        var planId=String(data,"planId");
        if(!roles.Any(role=>
        {
            var expected=ExpectedModules(member,role);
            return ids.SequenceEqual(expected,StringComparer.Ordinal)&&planId==Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes("RAC:TRAINING_PLAN:V1|"+member+"|"+role+"|"+string.Join("|",expected))));
        }))return false;
        var synthetic=data.GetProperty("knownSyntheticArtifactDeclared").GetBoolean();
        if(total<declarations||reused==1||(total==0&&synthetic))return false;
        var expectedStatus=ids.Count==0?"EXECUTOR_HOMOLOGATION_REQUIRED":total==0?"NO_DECLARATIONS":
            synthetic||requiresReview?"REVIEW_AND_RETRAINING_RECOMMENDED":"RECENT_DECLARATIONS_UNVERIFIED";
        return String(data,"status")==expectedStatus;
    }
}
