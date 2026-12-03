namespace RAC.Application;

// Policy only: caller must establish human identity and authorization on the server.
public static class RacHumanScientificDecision
{
    public sealed record Request(string PacketDigest,string Decision,string Justification);
    public sealed record Result(string State,string? ReviewerId,string? PacketDigest,bool ScientificValidated,bool SharingAuthorized,bool TradingAuthorized);
    public static Result Inspect(Request request,RacHumanScientificReviewPacket.Packet current,string? authenticatedHumanId,bool humanAuthorized)
    {
        static Result Block(string state)=>new(state,null,null,false,false,false);
        if(!humanAuthorized || string.IsNullOrWhiteSpace(authenticatedHumanId) || authenticatedHumanId.Length>128 || authenticatedHumanId.Any(char.IsControl))
            return Block("HUMAN_AUTHORIZATION_REQUIRED");
        if(current.State!="HUMAN_INSPECTION_REQUIRED" || current.Digest is null || !string.Equals(request.PacketDigest,current.Digest,StringComparison.Ordinal))
            return Block("PACKET_NOT_CURRENT");
        if(request.Decision is not ("ACCEPT_FOR_FURTHER_REVIEW" or "REJECT") || string.IsNullOrWhiteSpace(request.Justification) || request.Justification.Length>4000 ||
            request.Justification.Any(c=>char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            return Block("INVALID_DECISION");
        return new(request.Decision=="REJECT"?"HUMAN_REJECTION_READY":"HUMAN_REVIEW_ACCEPTANCE_READY",authenticatedHumanId,current.Digest,false,false,false);
    }
}
