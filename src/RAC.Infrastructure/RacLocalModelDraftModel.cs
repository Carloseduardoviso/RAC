using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

// Private audit storage, outside the rac_runtime schema-wide permissions.
// No access grants or public DbSet. Audit identity survives account deletion.
internal sealed class RacLocalModelDraftRevision
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Guid RequestId { get; set; }
    public long Revision { get; set; }
    public string Operation { get; set; }="";
    public string RequestSha256 { get; set; }="";
    public string EndpointSha256 { get; set; }="";
    public string SnapshotJson { get; set; }="";
    public DateTimeOffset RecordedUtc { get; set; }
}

internal static class RacLocalModelDraftModel
{
    internal const string DigestCheck="DATALENGTH([RequestSha256])=64 AND [RequestSha256] NOT LIKE '%[^0-9A-F]%' AND DATALENGTH([EndpointSha256])=64 AND [EndpointSha256] NOT LIKE '%[^0-9A-F]%'";
    internal const string StateCheck="[Revision] BETWEEN 1 AND 256 AND ([Operation]='CREATE' AND DATALENGTH([Operation])=6 OR [Operation] IN ('REPLACE','ARCHIVE') AND DATALENGTH([Operation])=7) AND DATEPART(TZOFFSET,[RecordedUtc])=0 AND [Id]<>'00000000-0000-0000-0000-000000000000' AND [OwnerId]<>'00000000-0000-0000-0000-000000000000' AND [RequestId]<>'00000000-0000-0000-0000-000000000000'";
    internal const string JsonCheck="ISJSON([SnapshotJson])=1 AND DATALENGTH([SnapshotJson]) BETWEEN 4 AND 16384";

    internal static void Configure(ModelBuilder model)
    {
        model.Entity<RacLocalModelDraftRevision>(e=>
        {
            e.ToTable("LocalModelDraftRevisions","rac_ai",t=>
            {
                t.HasTrigger("TR_LocalModelDraftRevisions_AppendOnly");
                t.HasCheckConstraint("CK_LocalModelDraftRevisions_Digests",DigestCheck);
                t.HasCheckConstraint("CK_LocalModelDraftRevisions_State",StateCheck);
                t.HasCheckConstraint("CK_LocalModelDraftRevisions_Json",JsonCheck);
            });
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).ValueGeneratedNever();
            e.Property(x=>x.Operation).HasMaxLength(7).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").IsRequired();
            e.Property(x=>x.RequestSha256).HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").IsRequired();
            e.Property(x=>x.EndpointSha256).HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").IsRequired();
            e.Property(x=>x.SnapshotJson).HasMaxLength(8192).HasColumnType("nvarchar(max)").IsRequired();
            e.HasIndex(x=>new{x.OwnerId,x.RequestId}).IsUnique();
            e.HasIndex(x=>new{x.OwnerId,x.Revision}).IsUnique();
        });
    }
}
