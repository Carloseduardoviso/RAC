namespace RAC.Domain;

// The protected browser ticket carries this random identifier, never the password hash.
public sealed class RacUserSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
}