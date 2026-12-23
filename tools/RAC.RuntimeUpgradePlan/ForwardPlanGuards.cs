using Microsoft.EntityFrameworkCore.Migrations.Operations;

internal static class ForwardPlanGuards
{
    internal static int Verify()
    {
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
