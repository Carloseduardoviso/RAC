using RAC.Application;

namespace RAC.Infrastructure;

// Explicit, fail-closed boundary for future executor integration.
// An executor reference is a process-local capability, not an external credential.
internal sealed class RacCollectiveExecutorBoundary
{
    private readonly object ana;
    private readonly object rebeca;
    private readonly object carlos;

    internal RacCollectiveExecutorBoundary(RacAnaAdvisoryCycle ana,
        RebecaMarketAdvisoryPublisher rebeca,CarlosFinancialAdvisoryPublisher carlos)
    {
        this.ana=ana ?? throw new ArgumentNullException(nameof(ana));
        this.rebeca=rebeca ?? throw new ArgumentNullException(nameof(rebeca));
        this.carlos=carlos ?? throw new ArgumentNullException(nameof(carlos));
    }

    // Ana-only composition: no Rebeca/Carlos instance is trusted unless provided explicitly.
    internal RacCollectiveExecutorBoundary(RacAnaAdvisoryCycle ana)
    {
        this.ana=ana ?? throw new ArgumentNullException(nameof(ana));
        rebeca=new object();
        carlos=new object();
    }

    internal RacCollectiveExecutorBoundary(RebecaMarketAdvisoryPublisher rebeca)
    {
        this.rebeca=rebeca ?? throw new ArgumentNullException(nameof(rebeca));
        ana=new object();
        carlos=new object();
    }

    internal RacCollectiveExecutorBoundary(CarlosFinancialAdvisoryPublisher carlos)
    {
        this.carlos=carlos ?? throw new ArgumentNullException(nameof(carlos));
        ana=new object();
        rebeca=new object();
    }

    internal string? Identify(object? executor)
        => ReferenceEquals(executor,ana)?"ana":
           ReferenceEquals(executor,rebeca)?"rebeca":
           ReferenceEquals(executor,carlos)?"carlos":null;
}
