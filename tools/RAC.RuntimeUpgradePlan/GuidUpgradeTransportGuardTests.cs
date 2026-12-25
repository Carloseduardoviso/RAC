using System.Globalization;

internal static class GuidUpgradeTransportGuardTests
{
    internal static int Verify()
    {
        const string run = "0123456789abcdef0123456789abcdef";
        const string db = "RAC_Transport62_" + run;
        var id = new GuidTransportIdentity(run, db, @"(localdb)\MSSQLLocalDB", 7, 53, run);
        string Sha(char c)=>new(c,64);
        var baseline = new GuidTransportCheckpoint("BASELINE", id,0,0,49,ForwardPlan.BaselineDigest,
            65,Sha('A'),Sha('B'),Sha('C'),Sha('D'),Sha('E'),0,0,0,false,false,false,false,false);
        var before = baseline with { Phase="BEFORE_ROLLBACK",TransactionCount=1,TransactionState=1,HistoryCount=62,HistorySha=ForwardPlan.CompleteDigest62,
            TableCount=82,AclSha=Sha('F'),SchemaSha=Sha('1'),NewObjectCount=17,VerifiedBatchCount=13,RuntimeV2=true,
            SessionCrud=true,InertObjectsDenied=true,AppendOnlyMetadata=true,ExclusiveLock=true };
        var rollback = baseline with { Phase="AFTER_ROLLBACK" };
        var beforeCommit = before with { Phase="BEFORE_COMMIT" };
        var committed = beforeCommit with { Phase="AFTER_COMMIT", TransactionCount=0,TransactionState=0,ExclusiveLock=false };
        var receipt=new GuidTransportReceipt(baseline,before,rollback,beforeCommit,committed);
        int passed=0;
        void Pass(string name){passed++;Console.WriteLine($"PASS {name}");}
        void Accept(GuidTransportReceipt r,string name){r.AssertValid();Pass(name);}
        void Reject(GuidTransportReceipt r,string name)
        {
            try{r.AssertValid();}
            catch(InvalidOperationException){Pass(name);return;}
            throw new InvalidOperationException($"Expected rejection: {name}");
        }
        Accept(receipt,"full synthetic fixture receipt");
        var metadata=GuidUpgradeTransport62.ExtractPinnedMetadata();
        if(!metadata.Contains("THROW 51124",StringComparison.Ordinal)||!metadata.Contains("THROW 51121",StringComparison.Ordinal))throw new InvalidOperationException("Pinned metadata block missing.");
        Pass("pinned static metadata block and probe source");
        Reject(receipt with { Baseline=baseline with { Identity=id with { DataSource="localhost" } } },"reject non-localdb");
        Reject(receipt with { Baseline=baseline with { Identity=id with { Database="RAC_Isolated" } } },"reject operational target");
        Reject(receipt with { Baseline=baseline with { Identity=id with { Database="RAC_Transport62_other" } } },"reject target/run mismatch");
        Reject(receipt with { Baseline=baseline with { Identity=id with { Run="unsafe" } } },"reject malformed run");
        Reject(receipt with { Baseline=baseline with { Identity=id with { OwnerMarker="wrong" } } },"reject ownership mismatch");
        Reject(receipt with { Baseline=baseline with { Identity=id with { DatabaseId=4 } } },"reject system DB");
        Reject(receipt with { RollbackAfter=rollback with { Identity=id with { SessionId=54 } } },"reject session drift");
        Reject(receipt with { CommitBefore=beforeCommit with { Identity=id with { DatabaseId=8 } } },"reject identity drift");
        Reject(receipt with { Baseline=baseline with { HistoryCount=48 } },"reject baseline history count");
        Reject(receipt with { Baseline=baseline with { HistorySha=Sha('0') } },"reject baseline history SHA");
        Reject(receipt with { Baseline=baseline with { TableCount=64 } },"reject baseline table count");
        Reject(receipt with { Baseline=baseline with { RuntimeV2=true } },"reject unexpected v2 baseline");
        Reject(receipt with { Baseline=baseline with { OriginalRowsSha="missing" } },"reject malformed digest");
        Reject(receipt with { RollbackBefore=before with { Phase="BEFORE_COMMIT" } },"reject checkpoint order");
        Reject(receipt with { RollbackBefore=before with { TransactionCount=0 } },"reject escaped transaction");
        Reject(receipt with { RollbackBefore=before with { TransactionCount=2 } },"reject nested leaked transaction");
        Reject(receipt with { RollbackBefore=before with { TransactionState=-1 } },"reject doomed transaction");
        Reject(receipt with { RollbackBefore=before with { ExclusiveLock=false } },"reject missing transaction applock");
        Reject(receipt with { RollbackBefore=before with { VerifiedBatchCount=12 } },"reject missing batch");
        Reject(receipt with { RollbackBefore=before with { HistoryCount=61 } },"reject incomplete history");
        Reject(receipt with { RollbackBefore=before with { HistorySha=Sha('0') } },"reject incorrect target SHA");
        Reject(receipt with { RollbackBefore=before with { TableCount=81 } },"reject missing table");
        Reject(receipt with { RollbackBefore=before with { NewObjectCount=16 } },"reject incomplete new object inventory");
        Reject(receipt with { RollbackBefore=before with { NewRows=1 } },"reject new table populated");
        Reject(receipt with { RollbackBefore=before with { OriginalRowsSha=Sha('0') } },"reject old rowcount drift");
        Reject(receipt with { RollbackBefore=before with { ExternalAclSha=Sha('0') } },"reject unrelated ACL drift");
        Reject(receipt with { RollbackBefore=before with { MembershipSha=Sha('0') } },"reject membership drift");
        Reject(receipt with { RollbackBefore=before with { RuntimeV2=false } },"reject failed runtime probe");
        Reject(receipt with { RollbackBefore=before with { SessionCrud=false } },"reject missing session CRUD");
        Reject(receipt with { RollbackBefore=before with { InertObjectsDenied=false } },"reject extra runtime access");
        Reject(receipt with { RollbackBefore=before with { AppendOnlyMetadata=false } },"reject append-only mismatch");
        Reject(receipt with { RollbackAfter=rollback with { TransactionCount=1 } },"reject open rollback transaction");
        Reject(receipt with { RollbackAfter=rollback with { HistoryCount=62 } },"reject rollback history");
        Reject(receipt with { RollbackAfter=rollback with { AclSha=Sha('0') } },"reject rollback ACL drift");
        Reject(receipt with { RollbackAfter=rollback with { SchemaSha=Sha('0') } },"reject rollback schema drift");
        Reject(receipt with { RollbackAfter=rollback with { NewObjectCount=1 } },"reject lingering new object");
        Reject(receipt with { CommitBefore=beforeCommit with { AclSha=Sha('0') } },"reject reapply ACL drift");
        Reject(receipt with { CommitBefore=beforeCommit with { SchemaSha=Sha('0') } },"reject reapply schema drift");
        Reject(receipt with { CommitAfter=committed with { TransactionCount=1 } },"reject commit open transaction");
        Reject(receipt with { CommitAfter=committed with { HistorySha=Sha('0') } },"reject commit history drift");
        Reject(receipt with { CommitAfter=committed with { AclSha=Sha('0') } },"reject commit ACL drift");
        Reject(receipt with { CommitAfter=committed with { SchemaSha=Sha('0') } },"reject commit schema drift");
        Reject(receipt with { CommitAfter=committed with { OriginalRowsSha=Sha('0') } },"reject postcommit rows drift");
        // SQL3918 regression: Transaction-owner APPLOCK_MODE is invalid outside a user transaction.
        int lockQueries=0;
        Task<string?> QueryExclusive(){lockQueries++;return Task.FromResult<string?>("Exclusive");}
        Task<string?> QueryMissing(){lockQueries++;return Task.FromResult<string?>("NoLock");}
        void LockCase(string phase,int count,int state,bool expected,bool reject,Func<Task<string?>> query,int expectedCalls)
        {
            int start=lockQueries;bool rejected=false;bool result=false;
            try{result=GuidUpgradeTransport62.ObserveTransactionLock(phase,count,state,query).GetAwaiter().GetResult();}
            catch(InvalidOperationException){rejected=true;}
            if(reject!=rejected||(!reject&&result!=expected)||lockQueries-start!=expectedCalls)
                throw new InvalidOperationException("Lock observation regression: "+phase);
            Pass("transaction lock observation "+phase+" "+count+"/"+state+" calls="+expectedCalls);
        }
        LockCase("BASELINE",0,0,false,false,QueryExclusive,0);
        LockCase("AFTER_ROLLBACK",0,0,false,false,QueryExclusive,0);
        LockCase("AFTER_COMMIT",0,0,false,false,QueryExclusive,0);
        LockCase("BEFORE_ROLLBACK",1,1,true,false,QueryExclusive,1);
        LockCase("BEFORE_COMMIT",1,1,true,false,QueryExclusive,1);
        LockCase("BEFORE_ROLLBACK",1,1,false,true,QueryMissing,1);
        LockCase("BEFORE_ROLLBACK",0,0,false,true,QueryExclusive,0);
        LockCase("BEFORE_COMMIT",2,1,false,true,QueryExclusive,0);
        LockCase("BEFORE_COMMIT",1,-1,false,true,QueryExclusive,0);
        LockCase("BASELINE",1,1,false,true,QueryExclusive,0);
        LockCase("AFTER_COMMIT",0,-1,false,true,QueryExclusive,0);
        LockCase("UNKNOWN",0,0,false,true,QueryExclusive,0);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,$"GUID_TRANSPORT_PURE_GUARDS={passed}"));
        return 0;
    }
}
