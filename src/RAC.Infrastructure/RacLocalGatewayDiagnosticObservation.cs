namespace RAC.Infrastructure;

/// <summary>Explicitly constructed in-process observer. Exposes only the bounded,
/// reconciled aggregate, never per-call data or proof of billing or source authenticity.</summary>
public sealed class RacLocalGatewayDiagnosticObservation : IDisposable
{
    private readonly RacLocalGatewayObservation observation = new();

    public string? ReadPrometheusText() => observation.Read().PrometheusText;

    public void Dispose() => observation.Dispose();
}
