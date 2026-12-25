using System.Text.RegularExpressions;

internal sealed record GuidTransportIdentity(string Run,string Database,string DataSource,int DatabaseId,int SessionId,string OwnerMarker)
{
    internal const string Prefix="RAC_Transport62_";
    internal const string LocalInstance=@"(localdb)\MSSQLLocalDB";
    internal void AssertValid()
    {
        if(!Regex.IsMatch(Run,@"\A[0-9a-f]{32}\z",RegexOptions.CultureInvariant) ||
           Database!=Prefix+Run || DataSource!=LocalInstance || DatabaseId<=4 || SessionId<=0 ||
           OwnerMarker!=Run)
            throw new InvalidOperationException("GUID transport identity rejected.");
    }
}
internal sealed record GuidTransportCheckpoint(string Phase,GuidTransportIdentity Identity,
    int TransactionCount,int TransactionState,int HistoryCount,string HistorySha,int TableCount,
    string OriginalRowsSha,string AclSha,string ExternalAclSha,string MembershipSha,string SchemaSha,
    int NewObjectCount,long NewRows,int VerifiedBatchCount,bool RuntimeV2,bool SessionCrud,bool InertObjectsDenied,
    bool AppendOnlyMetadata,bool ExclusiveLock);

internal sealed record GuidTransportReceipt(GuidTransportCheckpoint Baseline,GuidTransportCheckpoint RollbackBefore,
    GuidTransportCheckpoint RollbackAfter,GuidTransportCheckpoint CommitBefore,GuidTransportCheckpoint CommitAfter)
{
    internal void AssertValid()
    {
        Baseline.Identity.AssertValid();
        var steps=new[]{Baseline,RollbackBefore,RollbackAfter,CommitBefore,CommitAfter};
        var labels=new[]{"BASELINE","BEFORE_ROLLBACK","AFTER_ROLLBACK","BEFORE_COMMIT","AFTER_COMMIT"};
        for(int i=0;i<steps.Length;i++)
        {
            AssertCheckpoint(Baseline,steps[i],labels[i]);
        }
        if(RollbackAfter.AclSha!=Baseline.AclSha||RollbackAfter.SchemaSha!=Baseline.SchemaSha||
           CommitBefore.AclSha!=RollbackBefore.AclSha || CommitBefore.SchemaSha!=RollbackBefore.SchemaSha ||
           CommitAfter.AclSha!=CommitBefore.AclSha || CommitAfter.SchemaSha!=CommitBefore.SchemaSha) Reject();
    }
    internal static void AssertCheckpoint(GuidTransportCheckpoint baseline,GuidTransportCheckpoint s,string phase)
    {
            s.Identity.AssertValid();
            if(s.Phase!=phase || s.Identity!=baseline.Identity) Reject();
            foreach(var value in new[]{s.HistorySha,s.OriginalRowsSha,s.AclSha,s.ExternalAclSha,s.MembershipSha,s.SchemaSha})
                if(!Regex.IsMatch(value,@"\A[A-F0-9]{64}\z",RegexOptions.CultureInvariant)) Reject();
            bool old=phase is "BASELINE" or "AFTER_ROLLBACK";
            bool open=phase is "BEFORE_ROLLBACK" or "BEFORE_COMMIT";
            if(!old && !open && phase!="AFTER_COMMIT") Reject();
            if(s.HistoryCount!=(old?49:62) ||
                s.HistorySha!=(old?ForwardPlan.BaselineDigest:ForwardPlan.CompleteDigest62) ||
                s.TableCount!=(old?65:82) || s.NewObjectCount!=(old?0:17) || s.NewRows!=0 ||
                s.VerifiedBatchCount!=(old?0:13)||s.TransactionCount!=(open?1:0) || s.TransactionState!=(open?1:0) ||
                s.RuntimeV2==old || s.SessionCrud==old || s.InertObjectsDenied==old || s.AppendOnlyMetadata==old ||
                s.ExclusiveLock!=open || s.OriginalRowsSha!=baseline.OriginalRowsSha ||
                s.ExternalAclSha!=baseline.ExternalAclSha || s.MembershipSha!=baseline.MembershipSha) Reject();
            if(old && (s.AclSha!=baseline.AclSha || s.SchemaSha!=baseline.SchemaSha)) Reject();
    }
    private static void Reject()=>throw new InvalidOperationException("GUID transaction receipt rejected.");
}
