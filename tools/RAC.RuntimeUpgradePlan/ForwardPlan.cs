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
        [ForwardIds[8]] = ["TABLE:rac.BrainDepartmentGraphReceipts"]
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
    internal static void VerifySqlDigest(string sql)
    {
        if(HashText(sql)!=SqlDigest)throw new InvalidOperationException("Pinned forward SQL bytes changed.");
    }
    internal static void ValidateSql(string sql)
    {
        if(string.IsNullOrWhiteSpace(sql) ||
            Regex.IsMatch(sql,@"(?im)^\s*(:|!!)|^\s*(USE\s+|DROP\s+(?:TABLE|SCHEMA|DATABASE)|TRUNCATE\s+TABLE|ALTER\s+TABLE.*(?:DROP|ALTER COLUMN)|CREATE\s+DATABASE|ALTER\s+DATABASE|BACKUP\s+DATABASE|RESTORE\s+DATABASE|UPDATE\s+|DELETE\s+FROM|MERGE\s+)") ||
            Regex.IsMatch(sql,@"(?i)\b(xp_cmdshell|OPENROWSET|OPENDATASOURCE|sp_addlinkedserver)\b"))
            throw new InvalidOperationException("Unapproved SQL command.");
    }
    internal static IReadOnlyList<ForwardBatch> ParseBatches(string sql)
    {
        ValidateSql(sql);
        foreach(var line in Regex.Split(sql,@"\r?\n"))
            if(Regex.IsMatch(line,@"^\s*GO\b",RegexOptions.IgnoreCase) && !Regex.IsMatch(line,@"^\s*GO\s*$",RegexOptions.IgnoreCase))
                throw new InvalidOperationException("Nonliteral GO marker.");
        // The exact raw SQL operation inventory rejects any GO inside raw literal;
        // EF-generated GO lines are the only accepted batch boundaries.
        var segments=Regex.Split(sql,@"(?im)^[ \t]*GO[ \t]*\r?$");
        if(segments.Length!=10 || !string.IsNullOrWhiteSpace(segments[^1]))
            throw new InvalidOperationException("Expected nine explicitly terminated forward batches.");
        var result=new List<ForwardBatch>();
        for(var i=0;i<ForwardIds.Length;i++)
        {
            var batch=segments[i];
            var marker=Regex.Matches(batch,@"(?is)INSERT\s+INTO\s+\[__EFMigrationsHistory\]\s*\(\[MigrationId\],\s*\[ProductVersion\]\)\s*VALUES\s*\(N'(?<id>\d{14}_[A-Za-z0-9_]+)',\s*N'10\.0\.5'\)");
            if(marker.Count!=1 || marker[0].Groups["id"].Value!=ForwardIds[i] ||
                !Regex.IsMatch(batch,@"(?im)^\s*BEGIN TRANSACTION;") || !Regex.IsMatch(batch,@"(?im)^\s*COMMIT;"))
                throw new InvalidOperationException("Forward batch ID/transaction mismatch.");
            result.Add(new(ForwardIds[i],batch));
        }
        return result;
    }
    internal static ForwardArtifact Create()
    {
        using var db=new RacDbContext(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            "Server=127.0.0.1,1;Database=RAC_DRILL_DO_NOT_CONNECT;User ID=offline;Password=offline;Connect Timeout=1;Encrypt=True;TrustServerCertificate=True").Options);
        var ids=db.Database.GetMigrations().ToArray();
        if(ids.Length!=58 || ids[48]!=Baseline || ids[^1]!=Target ||
            HashIds(ids.Take(49))!=BaselineDigest || HashIds(ids.Skip(49))!=ForwardDigest ||
            HashIds(ids)!=CompleteDigest || !ids.Skip(49).SequenceEqual(ForwardIds,StringComparer.Ordinal))
            throw new InvalidOperationException("Pinned migration inventory mismatch.");
        var assembly=db.GetService<IMigrationsAssembly>();
        foreach(var id in ForwardIds)
        {
            var migration=assembly.CreateMigration(assembly.Migrations[id],db.Database.ProviderName!);
            VerifySignatures(id,migration.UpOperations.Select(Signature));
        }
        var sql=SessionPreamble+db.GetService<IMigrator>().GenerateScript(Baseline,Target);
        VerifySqlDigest(sql);
        var batches=ParseBatches(sql);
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
