namespace RAC.Domain;

public sealed class RacOrganizationMember
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string? Asset { get; set; }
    public string? ReportsTo { get; set; }
    public string State { get; set; } = "REGISTERED";
    public bool Essential { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class RacOrganizationLifecycle
{
    public long Id { get; set; }
    public string MemberId { get; set; } = "";
    public string State { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTimeOffset RecordedUtc { get; set; }
}
