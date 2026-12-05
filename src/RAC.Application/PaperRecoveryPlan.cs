namespace RAC.Application;

// Advisory only. No execution, approval issuance or unlock.
public static class PaperRecoveryPlan
{
    public static string Recommend(PaperRecoveryRiskAssessment.Result? risk)
    {
        if (risk is null) return "REFRESH_EVIDENCE";
        if (risk.StopBreached) return "REVIEW_SIMULATED_EXIT";
        if (risk.RiskReason is not null) return "KEEP_LOCKED_RISK_LIMIT";
        return "REVIEW_POSITION_WITHOUT_EXIT";
    }
}
