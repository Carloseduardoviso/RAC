using System.Security.Cryptography;
using System.Text;
using Review=RAC.Application.RacSyntheticReleaseRollbackReview;

namespace RAC.Tests;

/// <summary>Exercises exact byte restoration of temporary fictional documents only.</summary>
public sealed class RacSyntheticModuleDocumentRestorationTests
{
    private static readonly DateTimeOffset Now=new(2026,12,29,20,0,0,TimeSpan.Zero);
    private static readonly string BaselineCommit=new('a',40), CandidateCommit=new('b',40);
    private const string Env="synthetic-document-lab";
    private static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static byte[] Bytes(string value)=>Encoding.UTF8.GetBytes(value);

    [Theory]
    [InlineData("15.30","brain-catalog","node:example;version:1","node:example;version:2")]
    [InlineData("16.30","organization-record","department:fiction;revision:1","department:fiction;revision:2")]
    [InlineData("17.30","operational-report","report:sample;status:draft","report:sample;status:reviewed")]
    [InlineData("18.30","governance-notice","notice:sample;version:1","notice:sample;version:2")]
    [InlineData("19.30","research-catalog","reference:sample;version:1","reference:sample;version:2")]
    public void Document_round_trip_restores_exact_bytes_and_preserves_neighbor(
        string requirement,string label,string oldText,string newText)
    {
        var directory=Path.Combine(Path.GetTempPath(),"rac-document-recovery-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var doc=Path.Combine(directory,"document.txt");
            var neighbor=Path.Combine(directory,"neighbor.txt");
            var backup=Path.Combine(directory,"backup.txt");
            var original=Bytes(oldText);
            var candidate=Bytes(newText);
            var unchanged=Bytes("independent-fictional-record");
            File.WriteAllBytes(doc,original);
            File.WriteAllBytes(neighbor,unchanged);
            File.Copy(doc,backup);
            var metadata=Digest(Bytes("fictional-document-v1:"+requirement));
            Review.ArtifactState State(byte[] data)=>new(Digest(data),metadata);
            var scope="synthetic-"+label;
            var expected=new Review.ComponentExpectation[]
            {
                new(scope,State(original),State(candidate)),
                new("synthetic-neighbor",State(unchanged),State(unchanged))
            };
            var request=new Review.Request(Env,BaselineCommit,CandidateCommit,Now.AddMinutes(-5),Now,
                TimeSpan.FromMinutes(10),expected,true);
            Review.Observation Read(Review.Phase phase,string commit,int minute)=>new(phase,Env,commit,
                Now.AddMinutes(minute),Digest(Bytes(requirement+":"+phase)),
                [new(scope,State(File.ReadAllBytes(doc)),true),
                 new("synthetic-neighbor",State(File.ReadAllBytes(neighbor)),true)]);

            var before=Read(Review.Phase.Baseline,BaselineCommit,-4);
            File.WriteAllBytes(doc,candidate);
            var changed=Read(Review.Phase.Candidate,CandidateCommit,-3);
            Assert.NotEqual(before.Components[0].State,changed.Components[0].State);
            var notRestored=Read(Review.Phase.RestoredBaseline,BaselineCommit,-2);
            var incomplete=Review.Evaluate(request,[before,changed,notRestored]);
            Assert.Contains("COMPONENT_STATE_MISMATCH",incomplete.Findings);
            Assert.False(incomplete.DeploymentAuthorized);

            File.Copy(backup,doc,overwrite:true);
            var restored=Read(Review.Phase.RestoredBaseline,BaselineCommit,-1);
            Assert.Equal(original,File.ReadAllBytes(doc));
            Assert.Equal(unchanged,File.ReadAllBytes(neighbor));
            Assert.Equal(original,File.ReadAllBytes(backup));
            var report=Review.Evaluate(request,[before,changed,restored]);
            Assert.Equal("SYNTHETIC_RELEASE_ROUND_TRIP_ONLY",report.Status);
            Assert.Equal(2,report.MatchingComponentCount);
            Assert.Empty(report.Findings);
            Assert.False(report.ArtifactBytesVerified);
            Assert.False(report.RollbackRehearsed);
            Assert.False(report.HumanApprovalVerified);
            Assert.False(report.DeploymentAuthorized);
            Assert.False(report.ExecutionAuthorized);
        }
        finally
        {
            Directory.Delete(directory,recursive:true);
        }
    }
}
