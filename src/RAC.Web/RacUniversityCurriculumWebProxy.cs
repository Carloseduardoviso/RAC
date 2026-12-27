using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;

/// <summary>Only individual consultive University curriculum and declarations. The API
/// validates the owner session and the persisted registry; the Web proxy
/// forwards no identity claims other than the one browser session cookie.</summary>
internal static partial class RacUniversityCurriculumWebProxy
{
    private const string Path="/api/admin/university/curriculum";
    private const string PracticePath="/api/admin/university/practice-evidence";
    private const string FormationPath="/api/admin/university/formation-demand";
    private enum Consultation { Curriculum, Practice, Formation, SyntheticLab, SyntheticLabCatalog, CompetencyGap, Retraining, TransferPreview, LessonReference, LeadershipEvidence }
    private const string LessonReferencePath="/api/admin/university/lesson-reference";
    private const string LessonReferenceModule="COLLECTIVE_MEMORY_PROVENANCE";
    private static readonly string[] LessonReferenceFlags=["activationAuthorized","certificationAuthorized","independentReviewVerified",
        "lessonValidated","practiceVerified","sharingAuthorized","sourceContentVerified","tradingAuthorized"];
    private static readonly Regex LessonReferenceTarget=new(
        @"\A/api/admin/university/lesson-reference\?memberId=([a-z0-9][a-z0-9_-]{0,79})&moduleId=COLLECTIVE_MEMORY_PROVENANCE&decisionId=([a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12})&packetDigest=([A-F0-9]{64})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private const string CompetencyGapPath="/api/admin/university/competency-gap";
    private static readonly string[] CompetencyFlags=["practiceVerified","independentReviewVerified","certificationAuthorized",
        "careerAuthorized","activationAuthorized","tradingAuthorized"];
    private static readonly Regex CompetencyGapTarget=new(
        @"\A/api/admin/university/competency-gap\?memberId=([a-z0-9][a-z0-9_-]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private const string CookieName="RAC.Session";
    private const int MaxResponseBytes=8192;
    private static readonly TimeSpan Deadline=TimeSpan.FromSeconds(15);
    private static readonly Regex CanonicalTarget=new(
        @"\A/api/admin/university/curriculum\?memberId=([a-z0-9][a-z0-9_-]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly Regex PracticeCanonicalTarget=new(
        @"\A/api/admin/university/practice-evidence\?memberId=([a-z0-9][a-z0-9_-]{0,79})&moduleId=([A-Z][A-Z0-9_]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly Regex FormationCanonicalTarget=new(
        @"\A/api/admin/university/formation-demand\?capacityPerSpecialist=([1-9][0-9]{0,3})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly string[] FormationFlags=["availabilityVerified","registrationAuthorized","trainingAuthorized",
        "certificationAuthorized","activationAuthorized","tradingAuthorized"];
    private static readonly string[] FormationRoles=["AUDIT","CAPITAL_ANALYSIS","EXCHANGE_HEALTH","LIQUIDITY_COST_ANALYSIS","MARKET_DISCOVERY","QUANTITATIVE_RESEARCH"];
    private static readonly Regex RoleToken=new(@"\A[A-Z0-9_]{1,80}\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly string[] Flags=["trainingVerified","certificationAuthorized","activationAuthorized","tradingAuthorized"];
    private static readonly string[] PracticeFlags=["lessonValidated","practiceVerified","certificationAuthorized","activationAuthorized","tradingAuthorized"];
    private static readonly string[] Common=["SECURITY_AND_SCOPE","RISK_AND_EMERGENCY_STOP","RECOVERY_AND_IDEMPOTENCY","COLLECTIVE_MEMORY_PROVENANCE"];

    internal static void Map(WebApplication app)
    {
        app.MapGet(LeadershipEvidencePath,(HttpContext context,IHttpClientFactory factory)=>ForwardAsync(context,factory,Consultation.LeadershipEvidence));
        app.MapMethods(LeadershipEvidencePath,["HEAD","POST","PUT","DELETE","PATCH","OPTIONS"],(HttpContext context)=>
        {
            context.Response.Headers.CacheControl="no-store";
            return Results.NotFound();
        });
        app.MapGet(LessonReferencePath,(HttpContext context,IHttpClientFactory factory)=>ForwardAsync(context,factory,Consultation.LessonReference));
        app.MapMethods(LessonReferencePath,["HEAD","POST","PUT","DELETE","PATCH","OPTIONS"],(HttpContext context)=>
        {
            context.Response.Headers.CacheControl="no-store";
            return Results.NotFound();
        });
        app.MapGet(TransferPreviewPath,(HttpContext context,IHttpClientFactory factory)=>ForwardAsync(context,factory,Consultation.TransferPreview));
        app.MapMethods(TransferPreviewPath,["HEAD","POST","PUT","DELETE","PATCH","OPTIONS"],(HttpContext context)=>
        {
            context.Response.Headers.CacheControl="no-store";
            return Results.NotFound();
        });
        app.MapGet(RetrainingPath,(HttpContext context,IHttpClientFactory factory)=>ForwardAsync(context,factory,Consultation.Retraining));
        app.MapMethods(RetrainingPath,["HEAD","POST","PUT","DELETE","PATCH","OPTIONS"],(HttpContext context)=>
        {
            context.Response.Headers.CacheControl="no-store";
            return Results.NotFound();
        });
        app.MapGet(CompetencyGapPath,(HttpContext context,IHttpClientFactory factory)=>ForwardAsync(context,factory,Consultation.CompetencyGap));
        app.MapGet(Path,(HttpContext context,IHttpClientFactory factory)=>ForwardAsync(context,factory,Consultation.Curriculum));
        app.MapGet(PracticePath,(HttpContext context,IHttpClientFactory factory)=>ForwardAsync(context,factory,Consultation.Practice));
        app.MapGet(FormationPath,(HttpContext context,IHttpClientFactory factory)=>ForwardAsync(context,factory,Consultation.Formation));
        app.MapPost(LeadershipReceiptPath,ForwardLeadershipCaptureAsync);
        app.MapPost(LeadershipProposalPath,ForwardLeadershipProposalCaptureAsync);
        app.MapMethods(LeadershipProposalPath,["HEAD","GET","PUT","DELETE","PATCH","OPTIONS"],(HttpContext context)=>
        {
            context.Response.Headers.CacheControl="no-store";
            return Results.NotFound();
        });
        app.MapPost(PracticeDeclarationPath,ForwardPracticeDeclarationAsync);
        app.MapGet(SyntheticLabPath,(HttpContext context,IHttpClientFactory factory)=>ForwardAsync(context,factory,Consultation.SyntheticLab));
        app.MapGet(SyntheticLabCatalogPath,(HttpContext context,IHttpClientFactory factory)=>ForwardAsync(context,factory,Consultation.SyntheticLabCatalog));
    }

    private static async Task<IResult> ForwardAsync(HttpContext context,IHttpClientFactory factory,Consultation consultation)
    {
        context.Response.Headers.CacheControl="no-store";
        var raw=context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        var (path,pattern,maxLength)=consultation switch
        {
            Consultation.LeadershipEvidence=>(LeadershipEvidencePath,LeadershipEvidenceTarget,180),
            Consultation.LessonReference=>(LessonReferencePath,LessonReferenceTarget,320),
            Consultation.TransferPreview=>(TransferPreviewPath,TransferPreviewTarget,350),
            Consultation.Retraining=>(RetrainingPath,RetrainingTarget,160),
            Consultation.CompetencyGap=>(CompetencyGapPath,CompetencyGapTarget,160),
            Consultation.Practice=>(PracticePath,PracticeCanonicalTarget,240),
            Consultation.Formation=>(FormationPath,FormationCanonicalTarget,100),
            Consultation.SyntheticLab=>(SyntheticLabPath,SyntheticLabCanonicalTarget,140),
            Consultation.SyntheticLabCatalog=>(SyntheticLabCatalogPath,SyntheticLabCatalogCanonicalTarget,160),
            _=>(Path,CanonicalTarget,140)
        };
        if(raw is null||raw.Length>maxLength||context.Request.Path.Value!=path||
            context.Request.ContentLength>0||context.Request.Headers.TransferEncoding.Count>0||
            ((consultation is Consultation.SyntheticLabCatalog or Consultation.CompetencyGap or Consultation.Retraining or Consultation.TransferPreview or Consultation.LessonReference or Consultation.LeadershipEvidence)&&context.Request.Headers.ContentEncoding.Count>0))
            return Results.NotFound();
        var match=pattern.Match(raw);
        if(!match.Success)return Results.NotFound();
        if(consultation==Consultation.LessonReference&&
            (!Guid.TryParseExact(match.Groups[2].Value,"D",out var decision)||decision==Guid.Empty))return Results.NotFound();
        if(consultation==Consultation.LeadershipEvidence&&!ValidLeadershipPeriod(match.Groups[2].Value,match.Groups[3].Value))return Results.NotFound();
        var unit=0;
        if(consultation==Consultation.Formation&&(!int.TryParse(match.Groups[1].Value,out unit)||unit is <1 or >1000))return Results.NotFound();
        if(!TrySession(context,out var session))return Results.StatusCode(StatusCodes.Status401Unauthorized);

        var limit=consultation==Consultation.LeadershipEvidence?4096:MaxResponseBytes;
        var caller=context.RequestAborted;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(caller);
        budget.CancelAfter(Deadline);
        var ct=budget.Token;
        using var request=new HttpRequestMessage(HttpMethod.Get,raw);
        request.Headers.TryAddWithoutValidation("Cookie",CookieName+"="+session);
        try
        {
            using var response=await factory.CreateClient("RAC.Api").SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            ct.ThrowIfCancellationRequested();
            var status=(int)response.StatusCode;
            if(status!=200)return Results.StatusCode((status is 400 or 401 or 403 or 404||
                (consultation is Consultation.LessonReference or Consultation.TransferPreview)&&status==409)?status:503);
            if(!string.Equals(response.Content.Headers.ContentType?.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)||
                response.Content.Headers.ContentEncoding.Count>0||response.Content.Headers.ContentLength>limit)
                return Unavailable();
            var bytes=new byte[limit+1];
            try
            {
                await using var stream=await response.Content.ReadAsStreamAsync(ct);
                int count=0;
                while(count<bytes.Length)
                {
                    var read=await stream.ReadAsync(bytes.AsMemory(count),ct);
                    if(read==0)break;
                    count+=read;
                }
                ct.ThrowIfCancellationRequested();
                if(count>limit)return Unavailable();
                using var doc=JsonDocument.Parse(bytes.AsMemory(0,count),new JsonDocumentOptions{MaxDepth=6});
                var curriculum=doc.RootElement;
                var valid=consultation switch
                {
                    Consultation.LeadershipEvidence=>ValidLeadershipEvidence(curriculum,match.Groups[1].Value,match.Groups[2].Value,match.Groups[3].Value),
                    Consultation.LessonReference=>ValidLessonReference(curriculum,match.Groups[1].Value),
                    Consultation.TransferPreview=>ValidTransferPreview(curriculum,match.Groups[1].Value,match.Groups[2].Value,match.Groups[3].Value),
                    Consultation.Retraining=>ValidRetraining(curriculum,match.Groups[1].Value),
                    Consultation.CompetencyGap=>ValidCompetencyGap(curriculum,match.Groups[1].Value),
                    Consultation.Practice=>ValidPractice(curriculum,match.Groups[1].Value,match.Groups[2].Value),
                    Consultation.Formation=>ValidFormation(curriculum,unit),
                    Consultation.SyntheticLab=>ValidSyntheticLab(curriculum,match.Groups[1].Value,"2"),
                    Consultation.SyntheticLabCatalog=>ValidSyntheticLab(curriculum,match.Groups[1].Value,match.Groups[2].Value),
                    _=>ValidCurriculum(curriculum,match.Groups[1].Value)
                };
                if(!valid)return Unavailable();
                ct.ThrowIfCancellationRequested();
                return Results.Json(curriculum.Clone());
            }
            catch(JsonException){return Unavailable();}
            finally{Array.Clear(bytes);}
        }
        catch(HttpRequestException) when(!caller.IsCancellationRequested){return Unavailable();}
        catch(IOException) when(!caller.IsCancellationRequested){return Unavailable();}
        catch(OperationCanceledException) when(!caller.IsCancellationRequested){return Unavailable();}
    }

    private static bool TrySession(HttpContext context,out string session)
    {
        session="";
        // Reject ambiguous or encoded aliases rather than letting a framework
        // cookie dictionary silently select a duplicate. Never forward others.
        var rawMatches=context.Request.Headers.Cookie
            .SelectMany(header=>(header??"").Split(';'))
            .Select(pair=>pair.Trim())
            .Where(pair=>
            {
                var separator=pair.IndexOf('=');
                return separator>0&&string.Equals(Uri.UnescapeDataString(pair[..separator].Trim()),CookieName,StringComparison.OrdinalIgnoreCase);
            }).ToArray();
        if(rawMatches.Length!=1||!context.Request.Cookies.TryGetValue(CookieName,out var value)||
            value.Length is <1 or >8192||!value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.')||
            rawMatches[0]!=(CookieName+"="+value))return false;
        session=value;
        return true;
    }

    private static IResult Unavailable()=>Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    private static bool ValidFormation(JsonElement data,int unit)
    {
        if(!Exact(data,["capacityPerSpecialist","status","gaps",..FormationFlags])||
            !BoundedNumber(data,"capacityPerSpecialist",1000,out var declared)||declared!=unit||
            String(data,"status")!="DECLARED_CAPACITY_ASSUMPTION"||
            FormationFlags.Any(flag=>data.GetProperty(flag).ValueKind!=JsonValueKind.False))
            return false;
        var gaps=data.GetProperty("gaps");
        if(gaps.ValueKind!=JsonValueKind.Array||gaps.GetArrayLength()>FormationRoles.Length)return false;
        string? previous=null;long allTasks=0,allMembers=0;
        foreach(var gap in gaps.EnumerateArray())
        {
            if(!Exact(gap,["role","pendingTasks","plannedCapacity","pendingCandidates","estimatedMissingAgents","requiredModules"])||
                String(gap,"role") is not { } role||!FormationRoles.Contains(role,StringComparer.Ordinal)||
                (previous is not null&&StringComparer.Ordinal.Compare(previous,role)>=0)||
                !BoundedNumber(gap,"pendingTasks",10000,out var pending)||pending<1||
                !BoundedNumber(gap,"plannedCapacity",10000*unit,out var planned)||planned<unit||planned%unit!=0||
                !BoundedNumber(gap,"pendingCandidates",10000,out var candidates)||
                !BoundedNumber(gap,"estimatedMissingAgents",10000,out var missing)||missing<1||
                missing!=Math.Max(0,(Math.Max(0,pending-planned)+unit-1)/unit-candidates))return false;
            allTasks+=pending;allMembers+=planned/unit+candidates;
            if(allTasks>10000||allMembers>10000)return false;
            var modules=gap.GetProperty("requiredModules");
            // Specialist branch is independent of identity; no individual plan.
            var expected=ExpectedModules("",role);
            if(modules.ValueKind!=JsonValueKind.Array||modules.GetArrayLength()!=expected.Length||
                !modules.EnumerateArray().Select(x=>x.ValueKind==JsonValueKind.String?x.GetString():null)
                    .SequenceEqual(expected,StringComparer.Ordinal))return false;
            previous=role;
        }
        return true;
    }

    private static bool BoundedNumber(JsonElement data,string name,int max,out long count)
    {
        count=0;var value=data.GetProperty(name);
        return value.ValueKind==JsonValueKind.Number&&value.TryGetInt64(out count)&&count>=0&&count<=max;
    }

    private static bool ValidLessonReference(JsonElement data,string member)
    {
        if(!Exact(data,["memberId","moduleId","planId","status","referenceNominationVerified",..LessonReferenceFlags])||
            String(data,"memberId")!=member||String(data,"moduleId")!=LessonReferenceModule||
            String(data,"status")!="REFERENCE_CANDIDATE_REVIEW_REQUIRED"||
            data.GetProperty("referenceNominationVerified").ValueKind!=JsonValueKind.True||
            LessonReferenceFlags.Any(flag=>data.GetProperty(flag).ValueKind!=JsonValueKind.False)||
            String(data,"planId") is not {Length:64} planId||!planId.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F'))return false;
        // The API does not reveal a role in this projection. Require a valid
        // possible V1 plan here; the browser binds its current exact plan.
        string[] roles=[..FormationRoles,"COORDINATION","RESEARCH","RISK","PAPER_TRADING"];
        return roles.Any(role=>
        {
            var modules=ExpectedModules(member,role);
            return modules.Contains(LessonReferenceModule,StringComparer.Ordinal)&&planId==Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes("RAC:TRAINING_PLAN:V1|"+member+"|"+role+"|"+string.Join("|",modules))));
        });
    }

    private static bool ValidCompetencyGap(JsonElement data,string member)
    {
        if(!Exact(data,["memberId","role","planId","planStatus","declarationCount","declarationIntegrityVerified",
            "status","modules",..CompetencyFlags])||String(data,"memberId")!=member||
            String(data,"role") is not { } role||!RoleToken.IsMatch(role)||
            CompetencyFlags.Any(flag=>data.GetProperty(flag).ValueKind!=JsonValueKind.False)||
            !TryCount(data,"declarationCount",out var count)||
            data.GetProperty("declarationIntegrityVerified").ValueKind!=(count>0?JsonValueKind.True:JsonValueKind.False))
            return false;
        var required=ExpectedModules(member,role);
        var planId=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            "RAC:TRAINING_PLAN:V1|"+member+"|"+role+"|"+string.Join("|",required))));
        var noModules=required.Length==0;
        if(String(data,"planId")!=planId||String(data,"planStatus")!=(noModules?"EXECUTOR_HOMOLOGATION_REQUIRED":"TRAINING_REQUIRED")||
            String(data,"status")!=(noModules?"EXECUTOR_HOMOLOGATION_REQUIRED":"AUTHENTICATED_COMPETENCY_EVIDENCE_REQUIRED")||
            noModules&&count!=0)return false;
        var modules=data.GetProperty("modules");
        if(modules.ValueKind!=JsonValueKind.Array||modules.GetArrayLength()!=required.Length)return false;
        int i=0;
        foreach(var module in modules.EnumerateArray())
        {
            if(!Exact(module,["moduleId","minimumCatalogCases","catalogStatus","declaredPassedCount","declaredFailedCount","status"])||
                String(module,"moduleId")!=required[i++]||String(module,"status")!="AUTHENTICATED_EVIDENCE_REQUIRED"||
                !BoundedNumber(module,"minimumCatalogCases",20,out var floor)||
                (floor==0?String(module,"catalogStatus")!="RUBRIC_NOT_COVERED":
                    String(module,"catalogStatus") is not ("RUBRIC_FLOOR_ONLY" or "POLICY_EXERCISE_MISMATCH"))||
                !TryCount(module,"declaredPassedCount",out var passed)||!TryCount(module,"declaredFailedCount",out var failed)||
                passed+failed>count)return false;
        }
        return true;
    }

    private static bool ValidPractice(JsonElement data,string member,string module)
    {
        if(!Exact(data,["memberId","moduleId","planId","declarationCount","moduleDeclarationCount",
            "declaredPassedCount","declaredFailedCount","moduleStatus","declarationIntegrityVerified","status",..PracticeFlags])||
            String(data,"memberId")!=member||String(data,"moduleId")!=module||
            String(data,"planId") is not {Length:64} planId||!planId.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F')||
            String(data,"status")!="AUTHENTICATED_EVIDENCE_REQUIRED"||
            PracticeFlags.Any(flag=>data.GetProperty(flag).ValueKind!=JsonValueKind.False)||
            !TryCount(data,"declarationCount",out var declarations)||
            !TryCount(data,"moduleDeclarationCount",out var selected)||
            !TryCount(data,"declaredPassedCount",out var passed)||
            !TryCount(data,"declaredFailedCount",out var failed)||
            passed+failed!=selected||selected>declarations||
            data.GetProperty("declarationIntegrityVerified").ValueKind!=(declarations>0?JsonValueKind.True:JsonValueKind.False))
            return false;
        // Counts describe declarations only. An empty module or mixed or
        // fully affirmative declarations never establish verified practice.
        var expected=passed==0&&failed==0?"NO_DECLARATION":passed>0&&failed>0?"MIXED_DECLARATIONS":
            passed>0?"DECLARED_PASSED_ONLY":"DECLARED_FAILED_ONLY";
        return String(data,"moduleStatus")==expected;
    }

    private static bool TryCount(JsonElement data,string key,out int count)
    {
        count=0;
        var value=data.GetProperty(key);
        return value.ValueKind==JsonValueKind.Number&&value.TryGetInt32(out count)&&count is >=0 and <=100;
    }

    private static bool ValidCurriculum(JsonElement data,string expectedMember)
    {
        if(!Exact(data,["memberId","memberState","role","planId","status","requiredModules",..Flags])||
            String(data,"memberId")!=expectedMember||
            String(data,"memberState") is not ("REGISTERED" or "PENDING_HOMOLOGATION" or "ACTIVE" or "DRAINING")||
            String(data,"role") is not { } role||!RoleToken.IsMatch(role)||
            Flags.Any(flag=>data.GetProperty(flag).ValueKind!=JsonValueKind.False))
            return false;
        var modules=data.GetProperty("requiredModules");
        if(modules.ValueKind!=JsonValueKind.Array||modules.GetArrayLength()>7)return false;
        // V1 wire-level allowlist of modules and order. Unknown competencies
        // can be represented only as executor homologation required. This
        // validates the declared contract, not the authenticity of training.
        var expected=ExpectedModules(expectedMember,role);
        var declared=modules.EnumerateArray().Select(x=>x.ValueKind==JsonValueKind.String?x.GetString():null).ToArray();
        if(!declared.SequenceEqual(expected,StringComparer.Ordinal)||
            String(data,"status")!=(expected.Length==0?"EXECUTOR_HOMOLOGATION_REQUIRED":"TRAINING_REQUIRED"))
            return false;
        var planId=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            "RAC:TRAINING_PLAN:V1|"+expectedMember+"|"+role+"|"+string.Join("|",expected))));
        return String(data,"planId")==planId;
    }

    private static string[] ExpectedModules(string member,string role)
    {
        string[] specialized=role switch
        {
            "COORDINATION" when member=="ana"=>["INDEPENDENT_REVIEW_AND_COORDINATION","TASK_AND_EVIDENCE_RECONCILIATION"],
            "RESEARCH" when member=="rebeca"=>["SCIENTIFIC_REVIEW","HISTORICAL_REPLAY"],
            "RISK" when member=="carlos"=>["INDEPENDENT_RISK_VETO","RISK_EVIDENCE_RECONCILIATION"],
            "MARKET_DISCOVERY"=>["PUBLIC_DATA_INTEGRITY","COVERAGE_AND_STALENESS"],
            "QUANTITATIVE_RESEARCH"=>["HISTORICAL_REPLAY","TEMPORAL_VALIDATION_AND_REJECTION"],
            "CAPITAL_ANALYSIS"=>["ADVISORY_ONLY_CAPACITY","LEDGER_RECONCILIATION"],
            "LIQUIDITY_COST_ANALYSIS"=>["LIQUIDITY_EVIDENCE","COST_RECONCILIATION"],
            "AUDIT"=>["EVIDENCE_INTEGRITY","AUDIT_TRAIL"],
            "EXCHANGE_HEALTH"=>["READ_ONLY_HEALTH","TIMEOUT_AND_RECOVERY"],
            "PAPER_TRADING"=>["HISTORICAL_REPLAY","PAPER_SIMULATION_ONLY","VIRTUAL_LEDGER_RECONCILIATION"],
            _=>[]
        };
        return specialized.Length==0?[]:[..Common,..specialized];
    }

    private static bool Exact(JsonElement value,IReadOnlyList<string> keys)
    {
        if(value.ValueKind!=JsonValueKind.Object)return false;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var p in value.EnumerateObject())
            if(!seen.Add(p.Name)||!keys.Contains(p.Name,StringComparer.Ordinal))return false;
        return seen.Count==keys.Count;
    }
    private static string? String(JsonElement value,string key)=>
        value.GetProperty(key).ValueKind==JsonValueKind.String?value.GetProperty(key).GetString():null;
}
