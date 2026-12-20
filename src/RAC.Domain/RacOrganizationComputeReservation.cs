namespace RAC.Domain;

// Compute units only; never a financial allocation.
public sealed class RacOrganizationComputeReservation
{
    public string MemberId { get; set; } = "";
    public long Units { get; set; }
    public DateTimeOffset RecordedUtc { get; set; }
}
