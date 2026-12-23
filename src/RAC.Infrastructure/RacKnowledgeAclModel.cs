using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

// Inert, private metadata declarations. No effective ACL, permissions, raw content
// or authentication secrets are stored. Human identifiers survive account removal.
internal sealed class RacKnowledgeAclDeclaration
{
    public Guid Id{get;set;}
    public Guid OwnerId{get;set;}
    public Guid OwnerSessionId{get;set;}
    public Guid MemoryId{get;set;}
    public Guid ReviewerId{get;set;}
    public string SourceMetadataSha256{get;set;}="";
    public string RightsEvidenceSha256{get;set;}="";
    public string CustodyEvidenceSha256{get;set;}="";
    public DateTimeOffset IssuedUtc{get;set;}
    public DateTimeOffset ExpiresUtc{get;set;}
}

internal sealed class RacKnowledgeAclReceiptEvent
{
    public Guid Id{get;set;}
    public Guid DeclarationId{get;set;}
    public Guid ActorId{get;set;}
    public Guid ActorSessionId{get;set;}
    public string Operation{get;set;}="";
    public bool? Approved{get;set;}
    public DateTimeOffset RecordedUtc{get;set;}
}

internal static class RacKnowledgeAclModel
{
    internal const string Digests="DATALENGTH([SourceMetadataSha256])=64 AND [SourceMetadataSha256] NOT LIKE '%[^0-9A-F]%' AND DATALENGTH([RightsEvidenceSha256])=64 AND [RightsEvidenceSha256] NOT LIKE '%[^0-9A-F]%' AND DATALENGTH([CustodyEvidenceSha256])=64 AND [CustodyEvidenceSha256] NOT LIKE '%[^0-9A-F]%'";
    internal const string DeclarationState="[Id]<>'00000000-0000-0000-0000-000000000000' AND [OwnerId]<>'00000000-0000-0000-0000-000000000000' AND [OwnerSessionId]<>'00000000-0000-0000-0000-000000000000' AND [MemoryId]<>'00000000-0000-0000-0000-000000000000' AND [ReviewerId]<>'00000000-0000-0000-0000-000000000000' AND [OwnerId]<>[ReviewerId] AND DATEPART(TZOFFSET,[IssuedUtc])=0 AND DATEPART(TZOFFSET,[ExpiresUtc])=0 AND [ExpiresUtc]>[IssuedUtc] AND [ExpiresUtc]<=DATEADD(minute,15,[IssuedUtc])";
    internal const string ReceiptState="[Id]<>'00000000-0000-0000-0000-000000000000' AND [DeclarationId]<>'00000000-0000-0000-0000-000000000000' AND [ActorId]<>'00000000-0000-0000-0000-000000000000' AND [ActorSessionId]<>'00000000-0000-0000-0000-000000000000' AND DATEPART(TZOFFSET,[RecordedUtc])=0 AND (([Operation]='REVIEW' AND DATALENGTH([Operation])=6 AND [Approved] IS NOT NULL) OR ([Operation]='REVOKE' AND DATALENGTH([Operation])=6 AND [Approved] IS NULL))";

    internal static void Configure(ModelBuilder model)
    {
        model.Entity<RacKnowledgeAclDeclaration>(e=>
        {
            e.ToTable("KnowledgeAclDeclarations","rac_ai",t=>
            {
                t.HasTrigger("TR_KnowledgeAclDeclarations_AppendOnly");
                t.HasCheckConstraint("CK_KnowledgeAclDeclarations_Digests",Digests);
                t.HasCheckConstraint("CK_KnowledgeAclDeclarations_State",DeclarationState);
            });
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).ValueGeneratedNever();
            e.Property(x=>x.SourceMetadataSha256).HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").IsRequired();
            e.Property(x=>x.RightsEvidenceSha256).HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").IsRequired();
            e.Property(x=>x.CustodyEvidenceSha256).HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").IsRequired();
            e.HasIndex(x=>new{x.OwnerId,x.MemoryId}).IsUnique();
        });
        model.Entity<RacKnowledgeAclReceiptEvent>(e=>
        {
            e.ToTable("KnowledgeAclReceiptEvents","rac_ai",t=>
            {
                t.HasTrigger("TR_KnowledgeAclReceiptEvents_AppendOnly");
                t.HasCheckConstraint("CK_KnowledgeAclReceiptEvents_State",ReceiptState);
            });
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).ValueGeneratedNever();
            e.Property(x=>x.Operation).HasMaxLength(6).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").IsRequired();
            e.HasIndex(x=>new{x.DeclarationId,x.Operation}).IsUnique();
            e.HasOne<RacKnowledgeAclDeclaration>().WithMany().HasForeignKey(x=>x.DeclarationId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
