namespace RAC.Domain;

// Reference to existing evidence, not an approval or trading instruction.
public sealed class RacCollectiveMemoryRecord
{
    public Guid Id { get; set; }
    public string RegisteredBy { get; set; } = "";
    public long? KnowledgeId { get; set; }
    public string? ExecutionId { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
}
