using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

// Schema mapping only. The caller-owned transactional SQL store remains the
// delivery-state boundary; do not expose this entity through API/worker or DbSet.
internal sealed class RacAgentEventOutboxCheckpointRecord
{
    public byte[] StreamSha256 { get; set; }=[];
    public int SchemaVersion { get; set; }
    public string Sender { get; set; }="";
    public string Recipient { get; set; }="";
    public int Kind { get; set; }
    public Guid CorrelationId { get; set; }
    public long Revision { get; set; }
    public byte[] SnapshotSha256 { get; set; }=[];
    public byte[] SnapshotBytes { get; set; }=[];
}

internal static class RacAgentEventOutboxCheckpointModel
{
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<RacAgentEventOutboxCheckpointRecord>(e=>
        {
            // Deliberately outside rac_runtime's schema-wide DML grants.
            e.ToTable("RacAgentEventOutboxCheckpoint","dbo",table=>
            {
                table.HasCheckConstraint("CK_Outbox_SchemaVersion","[SchemaVersion]=1");
                table.HasCheckConstraint("CK_Outbox_Kind","[Kind] BETWEEN 0 AND 2");
                table.HasCheckConstraint("CK_Outbox_Revision","[Revision] BETWEEN 1 AND 7000");
                table.HasCheckConstraint("CK_Outbox_Bytes","DATALENGTH([SnapshotBytes]) BETWEEN 2 AND 33554432");
            });
            e.HasKey(x=>x.StreamSha256);
            e.Property(x=>x.StreamSha256).HasColumnType("binary(32)").ValueGeneratedNever();
            e.Property(x=>x.Sender).HasMaxLength(96).IsRequired().UseCollation("Latin1_General_100_BIN2");
            e.Property(x=>x.Recipient).HasMaxLength(96).IsRequired().UseCollation("Latin1_General_100_BIN2");
            e.Property(x=>x.SnapshotSha256).HasColumnType("binary(32)").IsRequired();
            e.Property(x=>x.SnapshotBytes).HasColumnType("varbinary(max)").IsRequired();
        });
    }
}
