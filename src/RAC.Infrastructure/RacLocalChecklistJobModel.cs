using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Service-only metadata; deliberately outside organizational tables and rac_runtime DML schema.
internal sealed class RacLocalChecklistJobRecord
{
    public string KeySha256 { get; set; } = "";
    public string RequestSha256 { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public RacTaskStatus Status { get; set; }
    public int Attempts { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTimeOffset? LeaseUntilUtc { get; set; }
    public Guid? CompletionLeaseId { get; set; }
    public string? ReceiptSha256 { get; set; }
    public byte[] Version { get; set; } = [];
}

internal static class RacLocalChecklistJobModel
{
    internal const string DigestCheck = "DATALENGTH([KeySha256])=64 AND [KeySha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%' AND DATALENGTH([RequestSha256])=64 AND [RequestSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%' AND ([ReceiptSha256] IS NULL OR (DATALENGTH([ReceiptSha256])=64 AND [ReceiptSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'))";
    internal const string StateCheck = "[Attempts] BETWEEN 0 AND 3 AND [UpdatedUtc]>=[CreatedUtc] AND DATEPART(TZOFFSET,[CreatedUtc])=0 AND DATEPART(TZOFFSET,[UpdatedUtc])=0 AND (([Status]=0 AND [Attempts]<3 AND [LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL AND [CompletionLeaseId] IS NULL AND [ReceiptSha256] IS NULL) OR ([Status]=1 AND [Attempts]>0 AND [LeaseId] IS NOT NULL AND [LeaseId]<>'00000000-0000-0000-0000-000000000000' AND [LeaseUntilUtc] IS NOT NULL AND DATEPART(TZOFFSET,[LeaseUntilUtc])=0 AND [LeaseUntilUtc]>[UpdatedUtc] AND [CompletionLeaseId] IS NULL AND [ReceiptSha256] IS NULL) OR ([Status]=2 AND [Attempts]>0 AND [LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL AND [CompletionLeaseId] IS NOT NULL AND [CompletionLeaseId]<>'00000000-0000-0000-0000-000000000000' AND [ReceiptSha256] IS NOT NULL) OR ([Status]=3 AND [Attempts]=3 AND [LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL AND [CompletionLeaseId] IS NULL AND [ReceiptSha256] IS NULL))";

    internal static void Configure(ModelBuilder model)
    {
        model.Entity<RacLocalChecklistJobRecord>(e =>
        {
            e.ToTable("RacLocalChecklistJob", "dbo", table =>
            {
                table.HasCheckConstraint("CK_LocalChecklistJob_Digests", DigestCheck);
                table.HasCheckConstraint("CK_LocalChecklistJob_State", StateCheck);
            });
            e.HasKey(x => x.KeySha256);
            e.Property(x => x.KeySha256).HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").ValueGeneratedNever();
            e.Property(x => x.RequestSha256).HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").IsRequired();
            e.Property(x => x.ReceiptSha256).HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.Status, x.LeaseUntilUtc });
        });
    }
}
