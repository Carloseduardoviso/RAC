using System.Text.Json;
using System.Text.RegularExpressions;

internal static partial class RacUniversityCurriculumWebProxy
{
    private const string TransferPreviewPath="/api/admin/organization/transfer-preview";
    private static readonly Regex TransferPreviewTarget=new(
        @"\A/api/admin/organization/transfer-preview\?memberId=([a-z0-9][a-z0-9_-]{0,79})&expectedSupervisorId=([a-z0-9][a-z0-9_-]{0,79})&supervisorId=([a-z0-9][a-z0-9_-]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly string[] TransferPreviewFlags=["independentReviewVerified","transferAuthorized",
        "permissionChangeAuthorized","activationAuthorized","tradingAuthorized"];

    private static bool ValidTransferPreview(JsonElement data,string member,string expected,string proposed)
    {
        if(!Exact(data,["memberId","currentSupervisorId","proposedSupervisorId","status","pendingTasks","openPositions",
            "directReports","evidenceSha256",..TransferPreviewFlags])||
            String(data,"memberId")!=member||String(data,"currentSupervisorId")!=expected||
            String(data,"proposedSupervisorId")!=proposed||
            TransferPreviewFlags.Any(flag=>data.GetProperty(flag).ValueKind!=JsonValueKind.False)||
            !BoundedNumber(data,"pendingTasks",int.MaxValue,out var pending)||
            !BoundedNumber(data,"directReports",10000,out var direct)||
            String(data,"evidenceSha256") is not {Length:64} digest||!digest.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F'))
            return false;
        long? open=null;
        if(data.GetProperty("openPositions").ValueKind!=JsonValueKind.Null)
        {
            if(!BoundedNumber(data,"openPositions",int.MaxValue,out var count))return false;
            open=count;
        }
        var status=String(data,"status");
        if(member is "ana" or "rebeca" or "carlos")return status=="ESSENTIAL_REVIEW_REQUIRED";
        if(status=="ESSENTIAL_REVIEW_REQUIRED")return true; // persisted essential marker not exposed
        if(expected==proposed)return status=="NO_CHANGE";
        // Do not infer a valid graph from counts. Only validate that the
        // declared result is consistent with its public metadata.
        return status switch
        {
            "NO_CHANGE"=>false,
            "MEMBER_STATE_NOT_ELIGIBLE" or "SUPERVISOR_STATE_NOT_ELIGIBLE" or "INVALID_TRANSFER_GRAPH"=>true,
            "FOUNDING_SCOPE_MISMATCH"=>member!=proposed,
            "EVIDENCE_REQUIRED"=>member!=proposed&&open is null,
            "OPEN_POSITIONS"=>member!=proposed&&open>0,
            "DRAIN_REQUIRED"=>member!=proposed&&open==0&&pending>0,
            "DIRECT_REPORTS_REVIEW_REQUIRED"=>member!=proposed&&open==0&&pending==0&&direct>0,
            "STRUCTURAL_PREVIEW_REVIEW_REQUIRED"=>member!=proposed&&open==0&&pending==0&&direct==0,
            _=>false
        };
    }
}
