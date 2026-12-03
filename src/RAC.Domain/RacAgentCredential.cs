namespace RAC.Domain;

public sealed class RacAgentCredential
{
    public Guid Id { get; set; }
    public string AgentId { get; set; } = "";
    public byte[] SecretHash { get; set; } = [];
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? RevokedUtc { get; set; }
}
