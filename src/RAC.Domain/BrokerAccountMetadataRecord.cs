namespace RAC.Domain;

// Persisted metadata only. No credentials, balances or execution configuration.
public sealed class BrokerAccountMetadataRecord
{
    public Guid AccountId { get; set; }
    public Guid OwnerId { get; set; }
    public required string Provider { get; set; }
    public BrokerEnvironment Environment { get; set; }
    public required string DisplayName { get; set; }
    public required string ReferenceCurrency { get; set; }
    public BrokerAccountState State { get; set; } = BrokerAccountState.Disabled;
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class BrokerAccountMetadataEvent
{
    public long Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid OwnerId { get; set; }
    public required string Provider { get; set; }
    public BrokerEnvironment Environment { get; set; }
    public required string Operation { get; set; }
    public string? PreviousDisplayName { get; set; }
    public string? PreviousReferenceCurrency { get; set; }
    public BrokerAccountState? PreviousState { get; set; }
    public required string DisplayName { get; set; }
    public required string ReferenceCurrency { get; set; }
    public BrokerAccountState State { get; set; }
    public DateTimeOffset RecordedUtc { get; set; }
}
