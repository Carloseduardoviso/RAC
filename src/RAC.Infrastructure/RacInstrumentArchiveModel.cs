using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

// Schema registration only. The existing explicit SQL archive store remains
// the append and read boundary; no DbSet, runtime registration or grants.
internal sealed class RacInstrumentArchiveRecord
{
    public long ReceiptId { get; set; }
    public string RevisionSha256 { get; set; } = "";
    public string Market { get; set; } = "";
    public string Symbol { get; set; } = "";
    public long Version { get; set; }
    public DateTimeOffset AvailableUtc { get; set; }
    public DateTimeOffset RecordedUtc { get; set; }
    public string RevisionJson { get; set; } = "";
}

internal static class RacInstrumentArchiveModel
{
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<RacInstrumentArchiveRecord>(e =>
        {
            // Outside existing RAC runtime schema-wide DML permissions.
            e.ToTable("InstrumentRevisions", "rac_catalog", t =>
            {
                t.HasTrigger("TR_InstrumentRevisions_AppendOnly");
                t.HasCheckConstraint("CK_InstrumentRevisions_Digest", "[RevisionSha256] NOT LIKE '%[^0-9A-F]%'");
                t.HasCheckConstraint("CK_InstrumentRevisions_MarketSymbol", "LEN([Market]) > 0 AND LEN([Symbol]) > 0");
                t.HasCheckConstraint("CK_InstrumentRevisions_Version", "[Version] > 0");
                t.HasCheckConstraint("CK_InstrumentRevisions_UTC",
                    "DATEPART(TZOFFSET, [AvailableUtc]) = 0 AND DATEPART(TZOFFSET, [RecordedUtc]) = 0 AND [RecordedUtc] >= [AvailableUtc]");
                t.HasCheckConstraint("CK_InstrumentRevisions_Json", "ISJSON([RevisionJson]) = 1");
            });
            e.HasKey(x => x.ReceiptId).HasName("PK_InstrumentRevisions");
            e.Property(x => x.ReceiptId).UseIdentityColumn();
            e.HasAlternateKey(x => x.RevisionSha256).HasName("UQ_InstrumentRevisions_Digest");
            e.Property(x => x.RevisionSha256).IsRequired().HasColumnType("char(64)")
                .HasMaxLength(64).IsUnicode(false).IsFixedLength().UseCollation("Latin1_General_100_BIN2");
            e.Property(x => x.Market).IsRequired().HasColumnType("varchar(32)")
                .HasMaxLength(32).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            e.Property(x => x.Symbol).IsRequired().HasColumnType("varchar(32)")
                .HasMaxLength(32).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            e.Property(x => x.AvailableUtc).HasColumnType("datetimeoffset(7)");
            e.Property(x => x.RecordedUtc).HasColumnType("datetimeoffset(7)")
                .HasDefaultValueSql("TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')", "DF_InstrumentRevisions_RecordedUtc");
            e.Property(x => x.RevisionJson).IsRequired().HasColumnType("nvarchar(4000)").HasMaxLength(4000);
            e.HasIndex(x => new { x.AvailableUtc, x.ReceiptId }).HasDatabaseName("IX_InstrumentRevisions_AvailableReceipt");
        });
    }
}
