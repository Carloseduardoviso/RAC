using Microsoft.Data.SqlClient;
using RAC.Infrastructure;
using System.Security.Cryptography;
using System.Text;

namespace RAC.Tests;

public sealed class RacSecurityScopeTrainingLabTests
{
    private static SqlConnection Connection(string database)=>new(new SqlConnectionStringBuilder{
        DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=database,IntegratedSecurity=true,Pooling=false,
        TrustServerCertificate=true,ConnectTimeout=15}.ConnectionString);

    private static async Task<object?> Scalar(string database,string sql,params SqlParameter[] parameters)
    {
        await using var conn=Connection(database);await conn.OpenAsync();
        await using var cmd=conn.CreateCommand();cmd.CommandText=sql;cmd.Parameters.AddRange(parameters);
        return await cmd.ExecuteScalarAsync();
    }
    private static async Task<int> Rows(string database,string table)
    {
        // All call sites use literal names of the standalone fixture schema.
        Assert.Contains(table,new[]{"TrainingCriterion","TrainingExecutionClaim","TrainingResult","TrainingFixtureReview"});
        return Convert.ToInt32(await Scalar(database,"SELECT COUNT(*) FROM dbo."+table));
    }

    [Fact]
    public void Only_exact_explicit_disposable_lab_cli_is_selected()
    {
        Assert.True(RacSecurityScopeTrainingLab.IsExplicitCommand(["--run-security-scope-training-lab","--confirm-disposable-localdb"]));
        foreach(var args in new[]{
            Array.Empty<string>(),new[]{"--run-security-scope-training-lab"},
            new[]{"--confirm-disposable-localdb","--run-security-scope-training-lab"},
            new[]{"--run-security-scope-training-lab","--confirm-disposable-localdb","--run-synthetic-local"},
            new[]{"--run-security-scope-training-lab","--confirm-small-model"},
            new[]{"--run-security-scope-training-lab","--confirm-disposable-localdb","--db","real"},
            new[]{"--verify-gates"},new[]{"--run-synthetic-local","--confirm-pinned-model"}})
            Assert.False(RacSecurityScopeTrainingLab.IsExplicitCommand(args));
    }

    [Fact]
    public async Task Criterion_is_committed_before_actual_fixed_case_run_distinct_fixture_review_and_cleanup()
    {
        if(!OperatingSystem.IsWindows())return;
        string database;
        await using(var lab=await RacSecurityScopeTrainingLab.CreateAsync(default))
        {
            database=lab.DatabaseName;
            Assert.Matches("^RAC_TRAINING_LAB_TEST_[0-9a-f]{32}$",database);
            Assert.Equal(0,await Scalar(database,"SELECT COUNT(*) FROM sys.tables WHERE schema_id=SCHEMA_ID('rac')"));
            Assert.Equal(5,await Scalar(database,"SELECT COUNT(*) FROM sys.tables WHERE schema_id=SCHEMA_ID('dbo')"));
            var prepared=await lab.PrepareAsync(default);
            Assert.Equal("CRITERION_PREDECLARED",prepared.Status);Assert.Equal("SECURITY_AND_SCOPE",prepared.ModuleId);
            Assert.Equal(3,prepared.ExpectedChecks);Assert.Equal(0,prepared.ExecutedChecks);
            Assert.NotNull(prepared.DefinedUtc);Assert.Null(prepared.ResultSha256);Assert.Null(prepared.ObservedUtc);
            Assert.False(prepared.LabExecutionIntegrityVerified);
            Assert.Matches("^[0-9a-f]{40}$",prepared.BuildCommit!);
            Assert.Matches("^[0-9A-F]{64}$",prepared.PolicyArtifactSha256!);
            Assert.Matches("^[0-9A-F]{64}$",prepared.RunnerArtifactSha256!);
            Assert.Matches("^[0-9A-F]{64}$",prepared.CriterionSha256!);
            Assert.Equal(1,await Rows(database,"TrainingCriterion"));
            Assert.Equal(0,await Rows(database,"TrainingExecutionClaim"));
            Assert.Equal(0,await Rows(database,"TrainingResult"));
            Assert.Equal(0,await Rows(database,"TrainingFixtureReview"));
            var ran=await lab.ExecuteAsync(default);
            Assert.Equal("LAB_CASES_MATCH",ran.Status);Assert.True(ran.LabExecutionIntegrityVerified);
            Assert.Equal(3,ran.ExecutedChecks);Assert.Equal(3,ran.PassedChecks);
            Assert.Equal(prepared.CriterionSha256,ran.CriterionSha256);
            Assert.True(ran.DefinedUtc<ran.ClaimedUtc);Assert.True(ran.ClaimedUtc<ran.ObservedUtc);
            Assert.Matches("^[0-9A-F]{64}$",ran.ResultSha256!);
            Assert.Equal(1,await Rows(database,"TrainingExecutionClaim"));
            Assert.Equal(1,await Rows(database,"TrainingResult"));
            Assert.Equal(ran,await lab.InspectAsync(default));
            Assert.False(ran.FixtureReviewRecorded);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>lab.ReviewFixtureAsync(lab.OperatorId,true,default));
            var review=await lab.ReviewFixtureAsync(Guid.NewGuid(),true,default);
            Assert.Equal("FIXTURE_REVIEW_RECORDED",review.Status);Assert.True(review.FixtureReviewRecorded);
            Assert.True(review.LabExecutionIntegrityVerified);Assert.True(review.ObservedUtc<review.ReviewedUtc);
            Assert.Matches("^[0-9A-F]{64}$",review.ReviewSha256!);
            Assert.Equal(review,await lab.InspectAsync(default));
            Assert.Equal(1,await Rows(database,"TrainingFixtureReview"));
            foreach(var r in new[]{prepared,ran,review})
            {
                Assert.False(r.SourceCommitVerified);Assert.False(r.AgentExecutionVerified);
                Assert.False(r.PracticeVerified);Assert.False(r.IndependentReviewVerified);Assert.False(r.CertificationAuthorized);
                Assert.False(r.ActivationAuthorized);Assert.False(r.TradingAuthorized);
            }
            Assert.Equal(0,await Scalar(database,"SELECT COUNT(*) FROM sys.tables WHERE schema_id=SCHEMA_ID('rac')"));
        }
        Assert.Equal(0,await Scalar("master","SELECT COUNT(*) FROM sys.databases WHERE name=@name",new SqlParameter("@name",database)));
    }

    [Fact]
    public async Task Invalid_sequence_and_concurrent_run_are_fail_closed_without_second_claim()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var lab=await RacSecurityScopeTrainingLab.CreateAsync(default);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>lab.ExecuteAsync(default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>lab.ReviewFixtureAsync(Guid.NewGuid(),true,default));
        await lab.PrepareAsync(default);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>lab.PrepareAsync(default));
        async Task<bool> Execute()
        {
            try{await lab.ExecuteAsync(default);return true;}catch(InvalidOperationException){return false;}
        }
        var outcomes=await Task.WhenAll(Execute(),Execute());
        Assert.Single(outcomes,x=>x);
        Assert.Equal(1,await Rows(lab.DatabaseName,"TrainingExecutionClaim"));
        Assert.Equal(1,await Rows(lab.DatabaseName,"TrainingResult"));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>lab.ExecuteAsync(default));
        var reviewer=Guid.NewGuid();
        await lab.ReviewFixtureAsync(reviewer,false,default);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>lab.ReviewFixtureAsync(reviewer,true,default));
        Assert.Equal(1,await Rows(lab.DatabaseName,"TrainingFixtureReview"));
        var r=await lab.InspectAsync(default);
        Assert.Equal("SYNTHETIC_FIXTURE_REJECTED",r.FixtureReviewStatus);
        Assert.False(r.CertificationAuthorized);
    }

    [Fact]
    public async Task Append_only_custody_and_forged_claim_refused_without_execution()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var lab=await RacSecurityScopeTrainingLab.CreateAsync(default);
        await lab.PrepareAsync(default);
        await Assert.ThrowsAsync<SqlException>(()=>Scalar(lab.DatabaseName,"UPDATE dbo.TrainingCriterion SET Payload=N'{}'"));
        await Assert.ThrowsAsync<SqlException>(()=>Scalar(lab.DatabaseName,"DELETE FROM dbo.TrainingCriterion"));
        // Simulate a privileged fixture writer creating an internally
        // hash-consistent but not runner-authenticated claim. No actual
        // result can be generated or resumed from it.
        const string fake="{\"Schema\":\"FORGED_FIXTURE\"}";
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fake)));
        await Scalar(lab.DatabaseName,"INSERT INTO dbo.TrainingExecutionClaim(AttemptId,Payload,Sha256,Mac) VALUES(@id,@payload,@hash,@mac)",
            new SqlParameter("@id",lab.AttemptId),new SqlParameter("@payload",fake),
            new SqlParameter("@hash",hash),new SqlParameter("@mac",new string('0',64)));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>lab.ExecuteAsync(default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>lab.InspectAsync(default));
        Assert.Equal(1,await Rows(lab.DatabaseName,"TrainingExecutionClaim"));
        Assert.Equal(0,await Rows(lab.DatabaseName,"TrainingResult"));
        Assert.Equal(0,await Rows(lab.DatabaseName,"TrainingFixtureReview"));
    }
    [Theory]
    [InlineData(1,true,7,7,true)]
    [InlineData(0,true,7,7,false)]
    [InlineData(null,true,7,7,false)]
    [InlineData(1,false,7,7,false)]
    [InlineData(1,true,7,8,false)]
    [InlineData(1,true,null,7,false)]
    [InlineData(1,true,7,null,false)]
    [InlineData(1,true,1,1,false)]
    public void Ownership_requires_localdb_exact_catalog_and_captured_user_database_id(
        int? localDb,bool exactCatalog,int? expectedId,int? actualId,bool allowed)
    {
        Assert.Equal(allowed,RacSecurityScopeTrainingLab.IsOwnedDatabase(localDb,exactCatalog,expectedId,actualId));
    }

    [Fact]
    public async Task Captured_identity_mismatch_blocks_operation_and_cleanup_without_dropping_fixture()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var lab=await RacSecurityScopeTrainingLab.CreateAsync(default);
        var name=lab.DatabaseName;
        var id=Convert.ToInt32(await Scalar("master","SELECT DB_ID(@name)",new SqlParameter("@name",name)));
        var field=typeof(RacSecurityScopeTrainingLab).GetField("databaseId",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(field);
        Assert.Equal(id,field!.GetValue(lab));
        try
        {
            field.SetValue(lab,id+1);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>lab.InspectAsync(default));
            var drop=typeof(RacSecurityScopeTrainingLab).GetMethod("DropOwnedAsync",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(drop);
            var failure=(Task)drop!.Invoke(lab,new object[]{true,CancellationToken.None})!;
            await Assert.ThrowsAsync<InvalidOperationException>(()=>failure);
            Assert.Equal(id,Convert.ToInt32(await Scalar("master","SELECT DB_ID(@name)",new SqlParameter("@name",name))));
        }
        finally {field.SetValue(lab,id);}
        await lab.DisposeAsync();
        Assert.Equal(DBNull.Value,await Scalar("master","SELECT DB_ID(@name)",new SqlParameter("@name",name)));
    }

    [Fact]
    public async Task Unestablished_sentinel_cleanup_refuses_nonempty_fixture()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var lab=await RacSecurityScopeTrainingLab.CreateAsync(default);
        var drop=typeof(RacSecurityScopeTrainingLab).GetMethod("DropOwnedAsync",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(drop);
        var failure=(Task)drop!.Invoke(lab,new object[]{false,CancellationToken.None})!;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>failure);
        Assert.Equal(5,await Scalar(lab.DatabaseName,"SELECT COUNT(*) FROM sys.tables WHERE schema_id=SCHEMA_ID('dbo')"));
    }
}
