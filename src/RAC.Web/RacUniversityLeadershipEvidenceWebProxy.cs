using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static partial class RacUniversityCurriculumWebProxy
{
    private const string LeadershipEvidencePath="/api/admin/university/leadership-task-evidence";
    private static readonly Regex LeadershipEvidenceTarget=new(
        @"\A/api/admin/university/leadership-task-evidence\?leaderId=([a-z0-9][a-z0-9_-]{0,79})&from=([0-9]{4}-[0-9]{2}-[0-9]{2})&until=([0-9]{4}-[0-9]{2}-[0-9]{2})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly string[] LeadershipEvidenceFlags=["independentReviewVerified","promotionAuthorized","activationAuthorized","tradingAuthorized"];

    private static bool ValidLeadershipPeriod(string first,string last)=>
        DateOnly.TryParseExact(first,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var from)&&
        DateOnly.TryParseExact(last,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var until)&&
        from<until&&until.DayNumber-from.DayNumber<=366&&until<=DateOnly.FromDateTime(DateTime.UtcNow);

    private static bool ValidLeadershipEvidence(JsonElement data,string leader,string from,string until)
    {
        if(!Exact(data,["leaderId","from","until","status","taskCount","completed","completedWithReport",
                "failed","open","acceptedDeliveries","actualComputeCost",..LeadershipEvidenceFlags])||
            String(data,"leaderId")!=leader||String(data,"from")!=from||String(data,"until")!=until||
            String(data,"status")!="CURRENT_TASK_STATE_SNAPSHOT_NOT_INDEPENDENT_REVIEW"||
            LeadershipEvidenceFlags.Any(flag=>data.GetProperty(flag).ValueKind!=JsonValueKind.False)||
            data.GetProperty("acceptedDeliveries").ValueKind!=JsonValueKind.Null||
            data.GetProperty("actualComputeCost").ValueKind!=JsonValueKind.Null||
            !BoundedNumber(data,"taskCount",10000,out var total)||
            !BoundedNumber(data,"completed",10000,out var completed)||
            !BoundedNumber(data,"completedWithReport",10000,out var reports)||
            !BoundedNumber(data,"failed",10000,out var failed)||
            !BoundedNumber(data,"open",10000,out var open))return false;
        return completed+failed+open==total&&reports<=completed;
    }
}
