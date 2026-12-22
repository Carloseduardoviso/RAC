using RAC.Domain;

namespace RAC.Infrastructure;

/// <summary>Read-only readiness evidence for the simulated Testnet release.
/// Configuration, credentials and a healthy PAPER account are not homologation.
/// No decision here enables an executor or approves an order.</summary>
public static class TestnetStage05Readiness
{
    public sealed record Result(string DevelopmentScope, string OrderHomologation,
        string SustainedHomologation, string FinalApproval, bool TestnetSubmissionAuthorized,
        bool RealOrdersAuthorized, string[] Blockers);

    public static Result Evaluate(TestnetExecutionState state, PaperAccount? paper,
        DateTimeOffset now, bool credentialsConfigured, bool testnetConfigured,
        bool realConfigured, int unsettledOrders)
    {
        ArgumentNullException.ThrowIfNull(state);
        var blockers = new List<string>();
        if (!TestnetExecutionPolicy.SubmissionExplicitlyAllowed)
            blockers.Add("SOURCE_RELEASE_GATE_BLOCKED");
        else
            blockers.Add("SOURCE_GATE_OPEN_REQUIRES_SEPARATE_REVIEW");

        if (state.Enabled) blockers.Add("TESTNET_STATE_ENABLED");
        if (state.EmergencyStopped || state.CircuitLocked) blockers.Add("TESTNET_STATE_LOCKED");
        if (!credentialsConfigured) blockers.Add("TESTNET_CREDENTIALS_NOT_CONFIGURED");
        if (testnetConfigured) blockers.Add("TESTNET_CONFIGURATION_PRESENT_NOT_AUTHORIZATION");
        if (realConfigured) blockers.Add("REAL_ORDER_CONFIGURATION_PRESENT");
        if (unsettledOrders < 0) blockers.Add("UNSETTLED_ORDER_COUNT_INVALID");
        else if (unsettledOrders > 0) blockers.Add("UNSETTLED_ORDERS_PRESENT");
        if (TestnetExecutionPolicy.PaperSafetyReason(paper, now) is not null)
            blockers.Add("PAPER_NOT_READY");
        blockers.Add("NO_VERIFIED_LIVE_TESTNET_HOMOLOGATION");

        return new("MOCK_ONLY", "PENDING_SEPARATE_AUTHORIZATION",
            "PENDING_EXTERNAL_EVIDENCE", "PENDING_INDEPENDENT_APPROVAL",
            false, false, blockers.ToArray());
    }
}