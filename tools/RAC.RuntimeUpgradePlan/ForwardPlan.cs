using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using RAC.Infrastructure;

internal sealed record ForwardBatch(string Id,string Sql);
internal sealed record ForwardArtifact(string Sql,string RoleSql,IReadOnlyList<ForwardBatch> Batches)
{
    public string Sha256 => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Sql)));
}
internal static class ForwardPlan
{
    internal const string Baseline="20261220142713_OrganizationHumanApprovalDeclarations";
    internal const string Target="20261223030000_BrainDepartmentGraphReceipt";
    internal const string Target59="20261223143414_BrainLessonReferenceNomination";
    internal const string Target60="20261223150000_LocalChecklistJob";
    internal const string Target61="20261223160000_LocalModelDraftRevision";
    internal const string Target62="20261223172000_KnowledgeAclReceipts";
    internal const string ForwardDigest62="84C7415D1600F79F7BF8C1CF295EFC03056FBFAEEA3066963A54F0A6F91D93ED";
    internal const string CompleteDigest62="8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0";
    internal const string ForwardDigest61="12EFF7929ED74560A6D92271F0C1ECAF2007CFF16D6A657C459A1F2A33609F4C";
    internal const string CompleteDigest61="C7B8AC5A4A9509D8D7411D76A870ACCF58417D90C6DCDCDCE696BB292ED507EC";
    internal const string ForwardDigest59="E46357E5162690745D5623C914EC6B9AB5B52402902FCD92F1B70720802E6A45";
    internal const string CompleteDigest59="7819F2B1FCD4137D0783571149386D9238BEE7D0DA056DB325BE4C2E0C931028";
    internal static string[] IdsFor(int target)=>target switch
    {
        58=>ForwardIds,59=>[..ForwardIds,Target59],61=>[..ForwardIds,Target59,Target60,Target61],62=>[..ForwardIds,Target59,Target60,Target61,Target62],
        _=>throw new InvalidOperationException("Unsupported explicitly versioned target.")
    };
    internal const string BaselineDigest="500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB";
    internal const string ForwardDigest="A88EFA300D6B479F21CF85E46131675F631A01016689AC500F01A99F62880BA5";
    internal const string CompleteDigest="43456C89676063332C102469268F8CBBADC371C761E80EAB899A8520BD98D010";
    internal const string RoleDigest="251CF75DBFD728DBD82425902D5ACDFEEE6693AB7341334B935E895D3EE719EF";
    internal const string SessionPreamble =
        "SET ANSI_NULLS ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; " +
        "SET CONCAT_NULL_YIELDS_NULL ON; SET QUOTED_IDENTIFIER ON; SET NUMERIC_ROUNDABORT OFF; SET XACT_ABORT ON;\n" +
        "IF CONCAT(CONVERT(int,SESSIONPROPERTY('ANSI_NULLS')),',',CONVERT(int,SESSIONPROPERTY('ANSI_PADDING')),','," +
        "CONVERT(int,SESSIONPROPERTY('ANSI_WARNINGS')),',',CONVERT(int,SESSIONPROPERTY('ARITHABORT')),','," +
        "CONVERT(int,SESSIONPROPERTY('CONCAT_NULL_YIELDS_NULL')),',',CONVERT(int,SESSIONPROPERTY('QUOTED_IDENTIFIER')),','," +
        "CONVERT(int,SESSIONPROPERTY('NUMERIC_ROUNDABORT'))) <> N'1,1,1,1,1,1,0' " +
        "THROW 51006, 'Synthetic upgrade SQL session options mismatch.', 1;\n";
    internal static readonly string[] ForwardIds =
    [
        "20261222132256_RacUserSessions",
        "20261222181839_OrganizationLeadershipDemandEvidence",
        "20261222182415_OrganizationDepartmentRegistry",
        "20261222184309_OrganizationTrainingAssessmentAudit",
        "20261222192054_OrganizationLeadershipProposalEvidence",
        "20261222192847_BrokerAccountMetadata",
        "20261222195000_AgentEventOutboxCheckpoint",
        "20261222200000_InstrumentArchive",
        Target
    ];
    // Exact operation inventory. Raw SQL hashes are derived from reviewed pinned
    // Up source, normalized only CRLF/outer whitespace (not edited at generation).
    private static readonly Dictionary<string,string[]> Expected = new(StringComparer.Ordinal)
    {
        [ForwardIds[0]] = ["TABLE:rac.UserSessions","INDEX:rac.UserSessions.IX_UserSessions_UserId_ExpiresUtc"],
        [ForwardIds[1]] = ["TABLE:rac.OrganizationLeadershipDemandEvidence","INDEX:rac.OrganizationLeadershipDemandEvidence.IX_OrganizationLeadershipDemandEvidence_RecordedUtc","SQL:C83953E337A37EE7C19E67493E0F2F10C15B84F6B97FA85D3A431617DA1CEA28"],
        [ForwardIds[2]] = ["TABLE:rac.OrganizationDepartments","TABLE:rac.OrganizationDepartmentAssignments","TABLE:rac.OrganizationDepartmentEvents","INDEX:rac.OrganizationDepartmentAssignments.IX_OrganizationDepartmentAssignments_DepartmentId","INDEX:rac.OrganizationDepartmentEvents.IX_OrganizationDepartmentEvents_DepartmentId_RecordedUtc","SQL:292855A30668E84F86FFB082E5C907934B682B4BBEFEF3AC7B86379312F7247A"],
        [ForwardIds[3]] = ["TABLE:rac.OrganizationTrainingAssessments","INDEX:rac.OrganizationTrainingAssessments.IX_OrganizationTrainingAssessments_MemberId_RecordedUtc","INDEX:rac.OrganizationTrainingAssessments.IX_OrganizationTrainingAssessments_SubmittedById","SQL:22BDE25DC750647E421ADF244C947262A16E30BBEED87693E49024F403F37DAF"],
        [ForwardIds[4]] = ["TABLE:rac.OrganizationLeadershipProposalEvidence","INDEX:rac.OrganizationLeadershipProposalEvidence.IX_OrganizationLeadershipProposalEvidence_DemandEvidenceSha256","INDEX:rac.OrganizationLeadershipProposalEvidence.IX_OrganizationLeadershipProposalEvidence_ProposedMemberId_RecordedUtc","SQL:CE645BD4601FA47E694DC5481574D1272C6BFFB432F9B0FDC32A02CD3B9A1534"],
        [ForwardIds[5]] = ["TABLE:rac.BrokerAccountMetadata","TABLE:rac.BrokerAccountMetadataEvents","INDEX:rac.BrokerAccountMetadata.IX_BrokerAccountMetadata_OwnerId_Provider_Environment_DisplayName","INDEX:rac.BrokerAccountMetadataEvents.IX_BrokerAccountMetadataEvents_AccountId_OwnerId_Provider_Environment","INDEX:rac.BrokerAccountMetadataEvents.IX_BrokerAccountMetadataEvents_OwnerId_AccountId_Id","SQL:0C084D40081FA09590AEE6C0FBBFC920B70820468F2C6074307C8C6D966831D9","SQL:0E8A05119A6E4BFB173AE36DAC3199CF3E3846D1025AC8170853B8A86A5807E1"],
        [ForwardIds[6]] = ["TABLE:dbo.RacAgentEventOutboxCheckpoint"],
        [ForwardIds[7]] = ["SCHEMA:rac_catalog","SQL:4B4F89DEC4506BF35CF00B5BB7729486A8F245163B9824281ACA4EF1F9929463"],
        [ForwardIds[8]] = ["TABLE:rac.BrainDepartmentGraphReceipts"],
        [Target59] = ["TABLE:rac.BrainLessonReferenceNominations","INDEX:rac.BrainLessonReferenceNominations.IX_BrainLessonReferenceNominations_MemoryId","SQL:0F1B4188AF6BD74D2D2632E0E4BBA11537F447D2FCC24D5AF7E26C5EF7A59DA4"],
        [Target60] = ["TABLE:dbo.RacLocalChecklistJob","INDEX:dbo.RacLocalChecklistJob.IX_RacLocalChecklistJob_Status_LeaseUntilUtc"],
        [Target61] = ["SCHEMA:rac_ai","TABLE:rac_ai.LocalModelDraftRevisions","INDEX:rac_ai.LocalModelDraftRevisions.IX_LocalModelDraftRevisions_OwnerId_RequestId","INDEX:rac_ai.LocalModelDraftRevisions.IX_LocalModelDraftRevisions_OwnerId_Revision","SQL:67C6EFCC72854753ACF68BFC680F6BC1F9421CC2DBFC1E55A45DE0896E0AC207"],
        [Target62]=["TABLE:rac_ai.KnowledgeAclDeclarations","TABLE:rac_ai.KnowledgeAclReceiptEvents","INDEX:rac_ai.KnowledgeAclDeclarations.IX_KnowledgeAclDeclarations_OwnerId_MemoryId","INDEX:rac_ai.KnowledgeAclReceiptEvents.IX_KnowledgeAclReceiptEvents_DeclarationId_Operation","SQL:40B3089F8102ACC925AC8F98EA98C1E46311A8B2B51E5B768C78A313154FD9FE","SQL:B8807406962A7336A6C08E46AFD5E7298374E19D1D745F50C032514796CBD346"]
    };
    internal static string HashText(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    internal static string HashIds(IEnumerable<string> ids)=>HashText(string.Join("\n",ids));
    internal static string Signature(MigrationOperation operation)
    {
        string name;
        switch(operation)
        {
            case CreateTableOperation table: name=$"TABLE:{table.Schema}.{table.Name}"; break;
            case CreateIndexOperation index: name=$"INDEX:{index.Schema}.{index.Table}.{index.Name}"; break;
            case EnsureSchemaOperation schema: name=$"SCHEMA:{schema.Name}"; break;
            case SqlOperation raw when !raw.SuppressTransaction:
                if(Regex.IsMatch(raw.Sql,@"(?im)^[ \t]*GO\b"))throw new InvalidOperationException("Client batch command inside raw SQL.");
                name="SQL:"+HashText(raw.Sql.Replace("\r\n","\n",StringComparison.Ordinal).Trim()); break;
            default:throw new InvalidOperationException("Unapproved or nontransactional migration operation.");
        }
        if(!Expected.Values.SelectMany(x=>x).Contains(name,StringComparer.Ordinal))
            throw new InvalidOperationException("Unapproved migration operation signature.");
        return name;
    }
    internal static void VerifySignatures(string id,IEnumerable<string> signatures)
    {
        if(!Expected.TryGetValue(id,out var expected) ||
            !signatures.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal),StringComparer.Ordinal))
            throw new InvalidOperationException("Exact migration operation inventory mismatch.");
    }
    internal const string SqlDigest="A2E54F3E674378F44C22B716EC9A19FA26597B3E7D2446D5064D6F345C0222B9";
    internal const string SqlDigest61="008DF6FEF4AB0F49AF6096155785299942E5197261CD329DC32F5F8EB9FA03AB";
    internal const string SqlDigest62="87A06EA2D69E8F3BC9DD88814DE84DEA5E7799B40D2080DE31DD733341C14B23";
    internal const string SqlDigest59="4E3CCCD488972161A9DEC70D209AB13A7DA6D7F78B5BBE8FA6C95628BA4B33DC";
    internal static void VerifySqlDigest(string sql,int target=58)
    {
        var expected=target switch {58=>SqlDigest,59=>SqlDigest59,61=>SqlDigest61,62=>SqlDigest62,_=>throw new InvalidOperationException("Unsupported target.")};
        if(HashText(sql)!=expected)throw new InvalidOperationException("Pinned forward SQL bytes changed.");
    }
    internal static void ValidateSql(string sql)
    {
        if(string.IsNullOrWhiteSpace(sql) ||
            Regex.IsMatch(sql,@"(?im)^\s*(:|!!)|^\s*(USE\s+|DROP\s+(?:TABLE|SCHEMA|DATABASE)|TRUNCATE\s+TABLE|ALTER\s+TABLE.*(?:DROP|ALTER COLUMN)|CREATE\s+DATABASE|ALTER\s+DATABASE|BACKUP\s+DATABASE|RESTORE\s+DATABASE|UPDATE\s+|DELETE\s+FROM|MERGE\s+)") ||
            Regex.IsMatch(sql,@"(?i)\b(xp_cmdshell|OPENROWSET|OPENDATASOURCE|sp_addlinkedserver)\b"))
            throw new InvalidOperationException("Unapproved SQL command.");
    }
    internal static IReadOnlyList<ForwardBatch> ParseBatches(string sql,int target=58)
    {
        var expectedIds=IdsFor(target);
        ValidateSql(sql);
        foreach(var line in Regex.Split(sql,@"\r?\n"))
            if(Regex.IsMatch(line,@"^\s*GO\b",RegexOptions.IgnoreCase) && !Regex.IsMatch(line,@"^\s*GO\s*$",RegexOptions.IgnoreCase))
                throw new InvalidOperationException("Nonliteral GO marker.");
        // The exact raw SQL operation inventory rejects any GO inside raw literal;
        // EF-generated GO lines are the only accepted batch boundaries.
        var segments=Regex.Split(sql,@"(?im)^[ \t]*GO[ \t]*\r?$");
        if(segments.Length!=expectedIds.Length+1 || !string.IsNullOrWhiteSpace(segments[^1]))
            throw new InvalidOperationException("Expected explicitly versioned forward batches.");
        var result=new List<ForwardBatch>();
        for(var i=0;i<expectedIds.Length;i++)
        {
            var batch=segments[i];
            var marker=Regex.Matches(batch,@"(?is)INSERT\s+INTO\s+\[__EFMigrationsHistory\]\s*\(\[MigrationId\],\s*\[ProductVersion\]\)\s*VALUES\s*\(N'(?<id>\d{14}_[A-Za-z0-9_]+)',\s*N'10\.0\.5'\)");
            if(marker.Count!=1 || marker[0].Groups["id"].Value!=expectedIds[i] ||
                !Regex.IsMatch(batch,@"(?im)^\s*BEGIN TRANSACTION;") || !Regex.IsMatch(batch,@"(?im)^\s*COMMIT;"))
                throw new InvalidOperationException("Forward batch ID/transaction mismatch.");
            result.Add(new(expectedIds[i],batch));
        }
        return result;
    }
    internal static void VerifyInventory(string[] ids,int target)
    {
        var forward=IdsFor(target);
        if(ids.Length is not (58 or 59 or 61 or 62) || ids.Length<target ||
           HashIds(ids.Take(49))!=BaselineDigest || HashIds(ids.Skip(49).Take(9))!=ForwardDigest ||
           HashIds(ids.Take(58))!=CompleteDigest || !ids.Skip(49).Take(9).SequenceEqual(ForwardIds,StringComparer.Ordinal) ||
           (ids.Length>=59 && (ids[58]!=Target59||HashIds(ids.Take(59))!=CompleteDigest59||HashIds(ids.Skip(49).Take(10))!=ForwardDigest59)) ||
           (ids.Length>=61 && (ids[59]!=Target60||ids[60]!=Target61||HashIds(ids.Take(61))!=CompleteDigest61||HashIds(ids.Skip(49).Take(12))!=ForwardDigest61)) ||
           (ids.Length==62 && (ids[61]!=Target62||HashIds(ids)!=CompleteDigest62||HashIds(ids.Skip(49))!=ForwardDigest62)) ||
           !ids.Skip(49).Take(forward.Length).SequenceEqual(forward,StringComparer.Ordinal))
            throw new InvalidOperationException("Pinned migration inventory mismatch.");
    }
    internal static ForwardArtifact Create(int target=58)
    {
        var forward=IdsFor(target);
        using var db=new RacDbContext(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            "Server=127.0.0.1,1;Database=RAC_DRILL_DO_NOT_CONNECT;User ID=offline;Password=offline;Connect Timeout=1;Encrypt=True;TrustServerCertificate=True").Options);
        var ids=db.Database.GetMigrations().ToArray();
        VerifyInventory(ids,target);
        var assembly=db.GetService<IMigrationsAssembly>();
        foreach(var id in ids.Skip(49))
        {
            var migration=assembly.CreateMigration(assembly.Migrations[id],db.Database.ProviderName!);
            VerifySignatures(id,migration.UpOperations.Select(Signature));
        }
        var migrator=db.GetService<IMigrator>();
        var historical=SessionPreamble+migrator.GenerateScript(Baseline,Target);
        VerifySqlDigest(historical);
        var sql=target==58?historical:SessionPreamble+migrator.GenerateScript(Baseline,target==59?Target59:target==61?Target61:Target62);
        if(target>=61)
        {
            var prefix59=SessionPreamble+migrator.GenerateScript(Baseline,Target59);
            VerifySqlDigest(prefix59,59);
            if(!sql.StartsWith(prefix59,StringComparison.Ordinal))
                throw new InvalidOperationException("Historical 59 SQL prefix changed.");
        }
        if(target==62)
        {
            var prefix61=SessionPreamble+migrator.GenerateScript(Baseline,Target61);
            VerifySqlDigest(prefix61,61);
            if(!sql.StartsWith(prefix61,StringComparison.Ordinal))
                throw new InvalidOperationException("Historical 61 SQL prefix changed.");
        }
        if(!sql.StartsWith(historical,StringComparison.Ordinal))
            throw new InvalidOperationException("Historical 58 SQL prefix changed.");
        var batches=ParseBatches(sql,target);
        VerifySqlDigest(sql,target);
        var rolePath=Path.Combine(Environment.CurrentDirectory,"deploy","sql","runtime-role.sql");
        var roleFile=new FileInfo(rolePath);
        if(!roleFile.Exists || (roleFile.Attributes&FileAttributes.ReparsePoint)!=0)
            throw new InvalidOperationException("Pinned v2 role script missing.");
        var roleBytes=File.ReadAllBytes(rolePath);
        if(Convert.ToHexString(SHA256.HashData(roleBytes))!=RoleDigest)
            throw new InvalidOperationException("Pinned v2 role script changed.");
        return new(sql,Encoding.UTF8.GetString(roleBytes).TrimStart('\uFEFF'),batches);
    }
}
