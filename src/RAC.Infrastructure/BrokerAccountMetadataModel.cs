using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

internal static class BrokerAccountMetadataModel
{
    private const string Binary = "Latin1_General_100_BIN2";
    private const string AliasCollation = "Latin1_General_100_CI_AS";
    private const string NonEmptyScope = "[AccountId] <> '00000000-0000-0000-0000-000000000000' AND [OwnerId] <> '00000000-0000-0000-0000-000000000000'";
    private const string ValidProvider = "DATALENGTH([Provider]) BETWEEN 2 AND 32 AND [Provider] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z]%' AND [Provider] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z0-9_]%' AND DATALENGTH([Provider])=LEN([Provider])";
    private const string ValidState = "[Environment] IN (1,2,3) AND [State] IN (1,2) AND ([State]=1 OR [Environment]=1)";
    private const string ValidName = "LEN([DisplayName]) BETWEEN 1 AND 80 AND DATALENGTH([DisplayName])=DATALENGTH(LTRIM(RTRIM([DisplayName])))";
    private const string ValidCurrency = "DATALENGTH([ReferenceCurrency]) BETWEEN 3 AND 8 AND [ReferenceCurrency] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z]%' AND DATALENGTH([ReferenceCurrency])=LEN([ReferenceCurrency])";

    public static void Configure(ModelBuilder model)
    {
        model.Entity<BrokerAccountMetadataRecord>(e =>
        {
            e.ToTable("BrokerAccountMetadata",t=>
            {
                t.HasTrigger("TR_BrokerAccountMetadata_IdentityAudit");
                t.HasCheckConstraint("CK_BrokerAccountMetadata_Scope",NonEmptyScope+" AND "+ValidProvider);
                t.HasCheckConstraint("CK_BrokerAccountMetadata_State",ValidState);
                t.HasCheckConstraint("CK_BrokerAccountMetadata_Name",ValidName);
                t.HasCheckConstraint("CK_BrokerAccountMetadata_Currency",ValidCurrency);
                t.HasCheckConstraint("CK_BrokerAccountMetadata_Timestamps","[UpdatedUtc] >= [CreatedUtc]");
            });
            e.HasKey(x=>x.AccountId);
            e.Property(x=>x.AccountId).ValueGeneratedNever();
            e.HasAlternateKey(x=>new{x.AccountId,x.OwnerId,x.Provider,x.Environment});
            e.Property(x=>x.Provider).HasMaxLength(32).IsUnicode(false).UseCollation(Binary);
            e.Property(x=>x.DisplayName).HasMaxLength(80).UseCollation(AliasCollation);
            e.Property(x=>x.ReferenceCurrency).HasMaxLength(8).IsUnicode(false).UseCollation(Binary);
            e.Property(x=>x.State).HasDefaultValue(BrokerAccountState.Disabled);
            e.Property(x=>x.Version).IsRowVersion();
            e.HasIndex(x=>new{x.OwnerId,x.Provider,x.Environment,x.DisplayName}).IsUnique();
        });
        model.Entity<BrokerAccountMetadataEvent>(e =>
        {
            e.ToTable("BrokerAccountMetadataEvents",t=>
            {
                t.HasTrigger("TR_BrokerAccountMetadataEvents_AppendOnly");
                t.HasCheckConstraint("CK_BrokerAccountMetadataEvents_Scope",NonEmptyScope+" AND "+ValidProvider);
                t.HasCheckConstraint("CK_BrokerAccountMetadataEvents_State",ValidState);
                t.HasCheckConstraint("CK_BrokerAccountMetadataEvents_Name",ValidName);
                t.HasCheckConstraint("CK_BrokerAccountMetadataEvents_Currency",ValidCurrency);
                t.HasCheckConstraint("CK_BrokerAccountMetadataEvents_Operation",
                    "([Operation]='CREATED' AND [PreviousDisplayName] IS NULL AND [PreviousReferenceCurrency] IS NULL AND [PreviousState] IS NULL AND [State]=1) OR ([Operation]='UPDATED' AND [PreviousDisplayName] IS NOT NULL AND [PreviousReferenceCurrency] IS NOT NULL AND [PreviousState] IS NOT NULL AND [PreviousState] IN (1,2) AND ([PreviousState]=1 OR [Environment]=1))");
            });
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Provider).HasMaxLength(32).IsUnicode(false).UseCollation(Binary);
            e.Property(x=>x.Operation).HasMaxLength(7).IsUnicode(false).UseCollation(Binary);
            e.Property(x=>x.DisplayName).HasMaxLength(80).UseCollation(AliasCollation);
            e.Property(x=>x.PreviousDisplayName).HasMaxLength(80).UseCollation(AliasCollation);
            e.Property(x=>x.ReferenceCurrency).HasMaxLength(8).IsUnicode(false).UseCollation(Binary);
            e.Property(x=>x.PreviousReferenceCurrency).HasMaxLength(8).IsUnicode(false).UseCollation(Binary);
            e.HasOne<BrokerAccountMetadataRecord>().WithMany()
                .HasForeignKey(x=>new{x.AccountId,x.OwnerId,x.Provider,x.Environment})
                .HasPrincipalKey(x=>new{x.AccountId,x.OwnerId,x.Provider,x.Environment})
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x=>new{x.OwnerId,x.AccountId,x.Id});
        });
    }
}
