using RAC.Application;

namespace RAC.Infrastructure;

// A specialist executor carries its own in-process identity; callers cannot request
// memory for a different member by supplying a string identifier.
internal sealed class RacSpecialistExecutorMemoryAccess
{
    private readonly object executor;
    private readonly string specialistId;
    private readonly string expectedRole;
    private readonly RacIndividualMemoryReader reader;

    internal RacSpecialistExecutorMemoryAccess(object executor, RacIndividualMemoryReader reader)
    {
        this.executor=executor ?? throw new ArgumentNullException(nameof(executor));
        this.reader=reader ?? throw new ArgumentNullException(nameof(reader));
        specialistId=executor switch
        {
            DanielTaskExecutor => "daniel",
            GabrielTaskExecutor => "gabriel",
            RafaelTaskExecutor => "rafael",
            SamuelTaskExecutor => "samuel",
            MiguelTaskExecutor => "miguel",
            LucasTaskExecutor => "lucas",
            _ => throw new UnauthorizedAccessException("Unrecognized specialist executor instance.")
        };
        expectedRole=RacOrganization.Specialists.Single(x=>x.Id==specialistId).Role;
    }

    internal Task<RacIndividualMemoryReader.Snapshot> ReadAsync(
        object? caller, int limit, CancellationToken ct)
    {
        if(!ReferenceEquals(caller,executor))
            throw new UnauthorizedAccessException("Specialist executor identity mismatch.");
        return reader.ReadActiveExecutorSnapshotAsync(specialistId,expectedRole,limit,ct);
    }
}
