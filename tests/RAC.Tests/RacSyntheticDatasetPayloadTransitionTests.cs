using System.Security.Cryptography;
using System.Text;
using Inventory=RAC.Application.RacSyntheticDatasetDeclarationInventory;
using Registry=RAC.Application.RacSyntheticDataContractRegistry;
using RegistryFile=RAC.Application.RacSyntheticDataContractSnapshot;
using Archive=RAC.Application.RacSyntheticPointInTimeArchive;
using Lineage=RAC.Application.RacSyntheticDatasetLineageQuery;
using Review=RAC.Application.RacSyntheticDatasetPayloadTransition;
using static RAC.Application.RacSyntheticDataContractComparison;
using static RAC.Application.RacPointInTimeSnapshot;

namespace RAC.Tests;

public sealed class RacSyntheticDatasetPayloadTransitionTests
{
    private static readonly DateTimeOffset At=new(2026,1,1,12,0,0,TimeSpan.Zero);
    private static readonly Inventory.Entry Card=new("DEMO-CARD",2,"DEMO-LICENSE","DEMO-SOURCE",null);
    private static readonly Field Label=new("demo-label",FieldType.Text,true,false,80);
    private static readonly Field Count=new("demo-count",FieldType.Integer,false,true,null);
    private static Registry.Registry Contracts()=>Registry.Build("SYNTHETIC_ONLY",[
        new("demo-record",1,[Label]),new("demo-record",2,[Label,Count]),
        new("demo-record",3,[Label,Count with{Required=true}])]);
    private static DataContract Temporal()=>new("demo-dataset","demo-schema","demo-source",["demo-a","demo-b"]);
    private static Lineage.Binding Map()=>new("DEMO-CARD","DEMO-SOURCE","demo-dataset","demo-source",
        "demo-schema","demo-record",1,["demo-a","demo-b"]);
    private static byte[] Bytes(string text)=>Encoding.UTF8.GetBytes(text);
    private static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static byte[] A()=>Bytes("""{"demo-label":"a"}""");
    private static byte[] B()=>Bytes("""{"demo-label":"b"}""");
    private static byte[] LaterA()=>Bytes("""{"demo-label":"future","demo-count":7}""");
    private static Revision Row(DataContract c,string key,byte[] payload)=>
        new(CreateContractHash(c),key,1,At,At.AddMinutes(1),At.AddMinutes(2),Digest(payload),null);
    private static Archive.ArchivedSnapshot Snapshot(byte[] a,byte[] b,bool future=false)
    {
        var c=Temporal();var first=Row(c,"demo-a",a);var second=Row(c,"demo-b",b);
        var later=first with{Version=2,PublishedUtc=At.AddMinutes(3),CapturedUtc=At.AddMinutes(12),
            PayloadSha256=Digest(LaterA()),PreviousRevisionSha256=CreateRevisionHash(first)};
        return Archive.Create(c,future?[first,second,later]:[first,second],At.AddMinutes(10));
    }
    private static Review.Result Run(int? target,byte[] a,byte[] b)=>
        Review.Inspect([Card],Contracts(),Map(),Snapshot(a,b),target,[new("demo-a",a),new("demo-b",b)]);

    [Fact]
    public void Reopened_archive_and_registry_validate_the_same_selected_bytes_at_exact_target()
    {
        var a=A();var b=B();var archive=Snapshot(a,b,true);
        using var registryFile=new MemoryStream();using var archiveFile=new MemoryStream();
        RegistryFile.Write(registryFile,Contracts());Archive.Write(archiveFile,archive);
        var registryBytes=registryFile.ToArray();var archiveBytes=archiveFile.ToArray();
        registryFile.Position=0;archiveFile.Position=0;
        var restoredRegistry=RegistryFile.Read(registryFile);
        var restoredArchive=Archive.Read(archiveFile,archive.View.SnapshotSha256);
        var inputs=new Review.Payload[]{new("demo-b",b),new("demo-a",a)};
        var compatible=Review.Inspect([Card],restoredRegistry,Map(),restoredArchive,2,inputs);
        Assert.Equal("DECLARED_CHAIN_COMPATIBLE",compatible.Transition.Status);
        Assert.Equal(new[]{"demo-a","demo-b"},compatible.Rows.Select(x=>x.Key));
        Assert.All(compatible.Rows,x=>{Assert.Equal(1,x.SelectedRevisionVersion);
            Assert.True(x.Source.Valid);Assert.True(x.Target!.Valid);
            Assert.Equal(1,x.Source.Version);Assert.Equal(2,x.Target.Version);});
        Assert.Equal(Digest(a),compatible.Rows[0].PayloadSha256);
        Assert.False(compatible.SourceAuthenticityVerified);Assert.False(compatible.HistoricalCompletenessVerified);
        Assert.False(compatible.RuntimeCompatibilityVerified);Assert.False(compatible.DeploymentAuthorized);
        Assert.False(compatible.SchemaActivated);Assert.False(compatible.ExecutionAuthorized);
        Assert.False(compatible.TradingAuthorized);Assert.False(compatible.TrainingAuthorized);

        var breaking=Review.Inspect([Card],restoredRegistry,Map(),restoredArchive,3,inputs);
        Assert.Equal("DECLARED_CHAIN_HAS_BREAKING_CHANGE",breaking.Transition.Status);
        Assert.All(breaking.Rows,x=>{Assert.True(x.Source.Valid);Assert.False(x.Target!.Valid);
            Assert.Contains(x.Target.Findings,f=>f.FieldName=="demo-count"&&f.Code=="MISSING_REQUIRED");});
        Assert.Equal(registryBytes,registryFile.ToArray());Assert.Equal(archiveBytes,archiveFile.ToArray());
        Assert.Equal(A(),a);Assert.Equal(B(),b);
        Assert.Throws<ArgumentException>(()=>Review.Inspect([Card],restoredRegistry,Map(),restoredArchive,2,
            [new("demo-a",LaterA()),new("demo-b",b)]));
    }

    [Fact]
    public void Unavailable_target_is_unknown_without_fallback()
    {
        var absent=Run(null,A(),B());var missing=Run(4,A(),B());var same=Run(1,A(),B());
        Assert.Equal("TARGET_UNDECLARED",absent.Transition.Status);
        Assert.Equal("TARGET_VERSION_UNAVAILABLE",missing.Transition.Status);
        Assert.All(absent.Rows,x=>{Assert.True(x.Source.Valid);Assert.Null(x.Target);});
        Assert.All(missing.Rows,x=>{Assert.True(x.Source.Valid);Assert.Null(x.Target);});
        Assert.All(same.Rows,x=>{Assert.True(x.Source.Valid);Assert.True(x.Target!.Valid);Assert.Equal(1,x.Target.Version);});
    }

    [Fact]
    public void Selected_keys_and_literal_bytes_must_match_declared_digest()
    {
        var a=A();var b=B();var archive=Snapshot(a,b);
        Review.Result Check(params Review.Payload[] payloads)=>Review.Inspect([Card],Contracts(),Map(),archive,2,payloads);
        Assert.Throws<ArgumentException>(()=>Check(new Review.Payload("demo-a",a)));
        Assert.Throws<ArgumentException>(()=>Check(new("demo-a",a),new("demo-a",a)));
        Assert.Throws<ArgumentException>(()=>Check(new("demo-a",a),new("demo-foreign",b)));
        Assert.Throws<ArgumentException>(()=>Check(new("demo-a",a),new("demo-b",b),new("demo-foreign",b)));
        Assert.Throws<ArgumentException>(()=>Check(new("demo-a",Bytes("""{ "demo-label":"a" }""")),new("demo-b",b)));
        Assert.Throws<ArgumentException>(()=>Check(new("demo-a",a),new("demo-b",null!)));
    }

    [Fact]
    public void Bound_malformed_or_schema_invalid_payload_cannot_be_validated_as_good()
    {
        var result=Run(2,Bytes("{"),Bytes("""{"demo-count":0}"""));
        Assert.All(result.Rows,x=>{Assert.False(x.Source.Valid);Assert.False(x.Target!.Valid);});
        Assert.Contains(result.Rows[0].Source.Findings,f=>f.Code=="INVALID_JSON");
        Assert.Contains(result.Rows[1].Source.Findings,f=>f.Code=="MISSING_REQUIRED");
        var invalidUtf8=Run(2,[0xFF],B());
        Assert.False(invalidUtf8.Rows[0].Source.Valid);
        Assert.Contains(invalidUtf8.Rows[0].Source.Findings,f=>f.Code=="INVALID_JSON");
    }

    [Fact]
    public void A_compatible_declaration_chain_does_not_make_invalid_source_payload_valid()
    {
        var result=Run(2,Bytes("""{"demo-label":"a","demo-count":0}"""),B());
        Assert.Equal("DECLARED_CHAIN_COMPATIBLE",result.Transition.Status);
        Assert.False(result.Rows[0].Source.Valid);
        Assert.Contains(result.Rows[0].Source.Findings,f=>f.Code=="UNKNOWN_FIELD");
        Assert.True(result.Rows[0].Target!.Valid);
    }

    [Fact]
    public void Aggregate_payload_limit_is_enforced_even_with_individually_bounded_rows()
    {
        var keys=Enumerable.Range(0,65).Select(i=>$"demo-{i:D2}").ToArray();
        var contract=Temporal() with{RequiredKeys=keys};
        var binding=Map() with{RequiredKeys=keys};
        var bytes=new byte[64*1024];
        var rows=keys.Select(key=>Row(contract,key,bytes)).ToArray();
        var archive=Archive.Create(contract,rows,At.AddMinutes(10));
        var payloads=keys.Select(key=>new Review.Payload(key,bytes)).ToArray();
        Assert.Throws<ArgumentException>(()=>Review.Inspect([Card],Contracts(),binding,archive,2,payloads));
    }

    [Fact]
    public void Empty_bound_payload_is_invalid_json_not_missing_or_valid()
    {
        var result=Run(2,[],B());
        Assert.Equal(Digest([]),result.Rows[0].PayloadSha256);
        Assert.False(result.Rows[0].Source.Valid);Assert.False(result.Rows[0].Target!.Valid);
        Assert.Contains(result.Rows[0].Source.Findings,f=>f.Code=="INVALID_JSON");
    }

    [Fact]
    public void Target_preceding_explicit_source_is_rejected()
    {
        var a=A();var b=B();var sourceV2=Map() with{ContractVersion=2};
        Assert.Throws<ArgumentException>(()=>Review.Inspect([Card],Contracts(),sourceV2,Snapshot(a,b),1,
            [new("demo-a",a),new("demo-b",b)]));
    }

    [Fact]
    public void Result_does_not_echo_payload_values_or_unrecognized_property_names()
    {
        var input=Bytes("""{"demo-label":"value-fictitious-not-for-output","unrecognized-fictitious-field":9}""");
        var result=Run(2,input,B());
        Assert.Contains(result.Rows[0].Source.Findings,f=>f.Code=="UNKNOWN_FIELD");
        var serialized=System.Text.Json.JsonSerializer.Serialize(result);
        Assert.DoesNotContain("value-fictitious-not-for-output",serialized);
        Assert.DoesNotContain("unrecognized-fictitious-field",serialized);
        Assert.DoesNotContain(Convert.ToBase64String(input),serialized);
    }

    [Theory]
    [InlineData("""{"demo-label":"\uD800"}""")]
    [InlineData("""{"\uD800":"fictitious-invalid-name","demo-label":"a"}""")]
    public void Lone_unicode_surrogate_escape_is_invalid_json_without_echo(string json)
    {
        var result=Run(2,Bytes(json),B());
        Assert.False(result.Rows[0].Source.Valid);Assert.False(result.Rows[0].Target!.Valid);
        Assert.Contains(result.Rows[0].Source.Findings,f=>f.Code=="INVALID_JSON");
        Assert.Contains(result.Rows[0].Target!.Findings,f=>f.Code=="INVALID_JSON");
        var serialized=System.Text.Json.JsonSerializer.Serialize(result);
        Assert.DoesNotContain("\\uD800",serialized);
        Assert.DoesNotContain("fictitious-invalid-name",serialized);
    }

    [Fact]
    public void Payload_size_is_bounded_before_validation()
    {
        Assert.Throws<ArgumentException>(()=>Run(2,new byte[64*1024+1],B()));
    }
}
