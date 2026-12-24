using Microsoft.EntityFrameworkCore.Migrations.Operations;

internal static class ForwardPlanGuards
{
    internal static int Verify()
    {
        var latest62=ForwardPlan.Create(62);
        if(latest62.Batches.Count!=13 || latest62.Batches[^1].Id!="20261223172000_KnowledgeAclReceipts")
            throw new InvalidOperationException("Explicit 62 plan mismatch.");
        Console.WriteLine("PASS explicit offline 49-to-62 plan with 13 reviewed migrations");
        var current=ForwardPlan.Create(61);
        if(current.Batches.Count!=12 || current.Batches[^2].Id!="20261223150000_LocalChecklistJob" ||
            current.Batches[^1].Id!="20261223160000_LocalModelDraftRevision")
            throw new InvalidOperationException("Explicit 61 plan mismatch.");
        Console.WriteLine("PASS explicit offline 49-to-61 plan with 12 reviewed migrations");
        var latest=ForwardPlan.Create(59);
        if(latest.Batches.Count!=10 || latest.Batches[^1].Id!="20261223143414_BrainLessonReferenceNomination")
            throw new InvalidOperationException("Explicit 59 plan mismatch.");
        Console.WriteLine("PASS explicit 49-to-59 plan with tenth migration");
        var plan=ForwardPlan.Create();
        if(plan.Batches.Count!=9 || plan.Batches[0].Id!="20261222132256_RacUserSessions" ||
            plan.Batches[^1].Id!="20261223030000_BrainDepartmentGraphReceipt")
            throw new InvalidOperationException("Pinned forward inventory mismatch.");
        Console.WriteLine("PASS exact 49-to-58 inventory and nine forward batches");
        if(!plan.Sql.StartsWith(ForwardPlan.SessionPreamble,StringComparison.Ordinal))
            throw new InvalidOperationException("Required SET preamble missing.");
        Console.WriteLine("PASS explicit SET preamble before forward schema");
        void Reject(Action action,string label)
        {
            try{action();}
            catch(InvalidOperationException){Console.WriteLine("PASS "+label);return;}
            throw new InvalidOperationException("Expected rejection: "+label);
        }
        ForwardPlan.VerifySqlDigest(plan.Sql);
        if(!latest.Sql.StartsWith(plan.Sql,StringComparison.Ordinal)||plan.Sha256!=ForwardPlan.SqlDigest)
            throw new InvalidOperationException("Historical 58 artifact changed.");
        Console.WriteLine("PASS historical 58 exact artifact preserved with 59 assembly");
        ForwardPlan.VerifySqlDigest(latest.Sql,59);
        Reject(()=>ForwardPlan.VerifySqlDigest(latest.Sql.Replace("varchar(64)","varchar(65)"),59),"59 exact SQL digest rejects drift");
        Reject(()=>ForwardPlan.VerifySqlDigest(latest.Sql,58),"59 artifact rejected by historical 58 digest");
        if(!current.Sql.StartsWith(latest.Sql,StringComparison.Ordinal) || latest.Sha256!=ForwardPlan.SqlDigest59)
            throw new InvalidOperationException("Historical 59 artifact changed.");
        Console.WriteLine("PASS historical 59 exact artifact preserved with 61 assembly");
        ForwardPlan.VerifySqlDigest(current.Sql,61);
        Reject(()=>ForwardPlan.VerifySqlDigest(current.Sql.Replace("bigint","int"),61),"61 exact SQL digest rejects drift");
        Reject(()=>ForwardPlan.VerifySqlDigest(current.Sql,59),"61 artifact rejected by historical 59 digest");
        Reject(()=>ForwardPlan.ParseBatches(current.Sql,59),"61 batches rejected by historical 59 target");
        Reject(()=>ForwardPlan.ParseBatches(latest.Sql,61),"59 batches rejected by target61");
        if(!latest62.Sql.StartsWith(current.Sql,StringComparison.Ordinal) || current.Sha256!=ForwardPlan.SqlDigest61)
            throw new InvalidOperationException("Historical 61 artifact changed.");
        Console.WriteLine("PASS historical 61 exact artifact preserved with 62 assembly");
        ForwardPlan.VerifySqlDigest(latest62.Sql,62);
        Reject(()=>ForwardPlan.VerifySqlDigest(latest62.Sql+" ",62),"62 exact SQL digest rejects drift");
        Reject(()=>ForwardPlan.VerifySqlDigest(latest62.Sql,61),"62 artifact rejected by historical 61 digest");
        Reject(()=>ForwardPlan.ParseBatches(latest62.Sql,61),"62 batches rejected by historical 61 target");
        Reject(()=>ForwardPlan.ParseBatches(current.Sql,62),"61 batches rejected by target62");
        Reject(()=>ForwardPlan.Create(63),"unreviewed target63 rejected");
        Reject(()=>ForwardPlan.VerifyInventory(new string[63],62),"unknown additional migration rejected by target62");
        Reject(()=>ForwardPlan.VerifyInventory(new string[62],61),"unknown additional migration rejected by target61");
        Reject(()=>ForwardPlan.VerifyInventory(new string[60],61),"unknown intermediate assembly rejected by target61");
        Reject(()=>ForwardPlan.Create(60),"unreviewed target60 rejected");
        Reject(()=>ForwardPlan.VerifyInventory(new string[60],58),"unknown additional migration rejected by historical target");
        Reject(()=>ForwardPlan.VerifyInventory(new string[60],59),"unknown additional migration rejected by 59 target");
        Reject(()=>ForwardPlan.ParseBatches(latest.Sql,58),"59 batches rejected by historical target");
        Reject(()=>ForwardPlan.ParseBatches(plan.Sql,59),"58 batches rejected by 59 target");
        Reject(()=>ForwardPlan.VerifySqlDigest(plan.Sql.Replace("nvarchar(","varchar(")), "exact SQL digest rejects column drift");
        Reject(()=>ForwardPlan.Signature(new DropTableOperation{Name="Users",Schema="rac"}),"destructive migration operation rejected");
        Reject(()=>ForwardPlan.Signature(new SqlOperation{Sql="DROP DATABASE RAC;"}),"unapproved raw SQL rejected");
        Reject(()=>ForwardPlan.Signature(new SqlOperation{Sql="SELECT 1;",SuppressTransaction=true}),"suppressed transaction rejected");
        Reject(()=>ForwardPlan.VerifySignatures("20261222132256_RacUserSessions",new[]{"TABLE:rac.Foreign"}),"unexpected object rejected");
        Reject(()=>ForwardPlan.ParseBatches(plan.Sql.Replace("20261223030000_BrainDepartmentGraphReceipt","20261223030000_Foreign")),"wrong migration id rejected");
        Reject(()=>ForwardPlan.ParseBatches(plan.Sql.Replace("\nGO","\nGO 2")),"GO repeat rejected");
        Reject(()=>ForwardPlan.ParseBatches(":CONNECT foreign\n"+plan.Sql),"SQLCMD command rejected");
        Reject(()=>ForwardPlan.ValidateSql("USE RAC;\n"+plan.Sql),"database switch rejected");
        Reject(()=>ForwardPlan.ValidateSql("DROP TABLE rac.Users;\n"+plan.Sql),"destructive DDL rejected");
        if(plan.RoleSql.Contains("GRANT SELECT ON SCHEMA::rac_catalog",StringComparison.OrdinalIgnoreCase) ||
           plan.RoleSql.Contains("GRANT INSERT ON SCHEMA::rac_catalog",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Archive permission broadened.");
        Console.WriteLine("PASS exact reviewed v2 role without archive grant");
        return 0;
    }
}
