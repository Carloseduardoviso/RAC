using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacSyntheticDataContractComparison;
using Validator = RAC.Application.RacSyntheticDataRecordValidation;

namespace RAC.Tests;

public sealed class RacSyntheticDataRecordValidationTests
{
    private static readonly Field Label=new("demo-label",FieldType.Text,true,false,8);
    private static readonly Field Count=new("demo-count",FieldType.Integer,false,true,null);
    private static readonly Field Price=new("demo-cost",FieldType.Decimal,true,false,null);
    private static readonly Field Active=new("demo-reviewed",FieldType.Boolean,true,false,null);
    private static readonly Field Date=new("demo-date",FieldType.Date,true,false,null);
    private static RacSyntheticDataContractRegistry.Registry Registry()=>
        RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",[
            new("demo-record",1,[Label]),
            new("demo-record",2,[Label,Count]),
            new("demo-report",1,[Label,Price,Active,Date])]);
    private static Validator.Result Read(string json,string id="demo-record",int version=2)
    {
        using var document=JsonDocument.Parse(json);
        return Validator.Validate("SYNTHETIC_ONLY",Registry(),id,version,document.RootElement);
    }

    [Fact]
    public void Consumer_accepts_valid_record_for_exact_selected_version()
    {
        var r=Read("""{"demo-label":"sample","demo-count":7}""");
        Assert.True(r.Valid);
        Assert.Empty(r.Findings);
        Assert.Equal(Registry().EvidenceSha256,r.RegistrySha256);
        Assert.False(r.RuntimeChanged);
        Assert.False(r.DeploymentAuthorized);
    }

    [Fact]
    public void Consumer_accepts_omitted_optional_field_and_explicit_nullable_value()
    {
        Assert.True(Read("""{"demo-label":"sample"}""").Valid);
        Assert.True(Read("""{"demo-label":"sample","demo-count":null}""").Valid);
    }

    [Fact]
    public void Consumer_distinguishes_missing_required_value_and_null()
    {
        Assert.Contains(Read("""{}""").Findings,x=>x.FieldName=="demo-label"&&x.Code=="MISSING_REQUIRED");
        Assert.Contains(Read("""{"demo-label":null}""").Findings,x=>x.FieldName=="demo-label"&&x.Code=="NULL_NOT_ALLOWED");
    }

    [Fact]
    public void Consumer_uses_requested_historical_schema_without_falling_back_to_latest()
    {
        Assert.True(Read("""{"demo-label":"sample"}""",version:1).Valid);
        Assert.Contains(Read("""{"demo-label":"sample","demo-count":7}""",version:1).Findings,x=>x.Code=="UNKNOWN_FIELD");
        Assert.False(Read("""{"demo-label":"sample"}""",version:3).Valid);
    }

    [Fact]
    public void Consumer_checks_length_and_types_without_coercion()
    {
        var r=Read("""{"demo-label":"expanded-label","demo-count":"7"}""");
        Assert.False(r.Valid);
        Assert.Contains(r.Findings,x=>x.FieldName=="demo-label"&&x.Code=="TEXT_LIMIT");
        Assert.Contains(r.Findings,x=>x.FieldName=="demo-count"&&x.Code=="TYPE_MISMATCH");
    }

    [Fact]
    public void Consumer_accepts_decimal_boolean_and_calendar_date()
    {
        Assert.True(Read("""{"demo-label":"report","demo-cost":12.75,"demo-reviewed":true,"demo-date":"2028-02-29"}""","demo-report",1).Valid);
    }

    [Fact]
    public void Consumer_reports_invalid_calendar_value_and_boolean_type()
    {
        var r=Read("""{"demo-label":"report","demo-cost":12.75,"demo-reviewed":1,"demo-date":"2027-02-29"}""","demo-report",1);
        Assert.Contains(r.Findings,x=>x.FieldName=="demo-reviewed"&&x.Code=="TYPE_MISMATCH");
        Assert.Contains(r.Findings,x=>x.FieldName=="demo-date"&&x.Code=="TYPE_MISMATCH");
    }

    [Fact]
    public void Consumer_uses_restored_registry_and_keeps_fictional_scope()
    {
        var registry=Registry();
        using var bytes=new MemoryStream();
        RacSyntheticDataContractSnapshot.Write(bytes,registry);
        bytes.Position=0;
        var restored=RacSyntheticDataContractSnapshot.Read(bytes);
        using var record=JsonDocument.Parse("""{"demo-label":"sample","demo-count":7}""");
        var r=Validator.Validate("SYNTHETIC_ONLY",restored,"demo-record",2,record.RootElement);
        Assert.True(r.Valid);
        Assert.Equal(registry.EvidenceSha256,r.RegistrySha256);
        Assert.Throws<ArgumentException>(()=>Validator.Validate("LIVE",restored,"demo-record",2,record.RootElement));
    }
}
