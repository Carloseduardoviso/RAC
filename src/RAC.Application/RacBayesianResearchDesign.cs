using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Finite Gaussian-process experimental design for declared synthetic training utilities only.
/// Commitments bind the declared protocol and chronological transcript, not source authenticity,
/// scientific independence or market performance. No strategy evaluation, holdout, market data,
/// financial signal, experiment execution or promotion is authorized.
/// </summary>
public static class RacBayesianResearchDesign
{
    private const int MaxCandidates=12;
    private const double Noise=.25d;
    private const string Schema="RAC_BAYESIAN_RESEARCH_DESIGN_V1";

    public sealed record Candidate(string Id, ResearchExperimentPlan.Row Baseline, ResearchExperimentPlan.Row Stress);
    public sealed record Protocol(string Id,string HistoricalManifestSha256,DateTimeOffset FrozenUtc,
        DateTimeOffset TrainingStartUtc,DateTimeOffset TrainingEndUtc,DateTimeOffset HoldoutStartUtc,
        int Budget,IReadOnlyList<Candidate> Candidates)
    {
        public bool TradingAuthorized=>false;
    }
    public sealed record Trial(string ProtocolId,string CandidateId,DateTimeOffset TrainingStartUtc,
        DateTimeOffset TrainingEndUtc,DateTimeOffset CompletedUtc,DateTimeOffset AvailableUtc,
        string BaselineEvidenceSha256,string StressEvidenceSha256,decimal BaselineUtility,decimal StressUtility);
    public sealed record Estimate(string CandidateId,double PosteriorMean,double PosteriorVariance,double AcquisitionScore);
    public sealed record Result(string ProtocolId,string EvidenceSha256,string Status,string? NextCandidateId,
        int RemainingCostEvaluations,IReadOnlyList<Estimate> Untried)
    {
        public string Mode=>"SYNTHETIC_DECLARED_TRAINING_ONLY";
        public bool TradingAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool PromotionAuthorized=>false;
        public bool ScientificValidated=>false;
        public bool IndependentEvidenceAuthenticated=>false;
        public bool HoldoutEvaluated=>false;
    }

    public static Protocol Create(IReadOnlyList<ResearchExperimentPlan.Row> baseline,
        string historicalManifestSha256,DateTimeOffset frozenUtc,DateTimeOffset trainingStartUtc,
        DateTimeOffset trainingEndUtc,DateTimeOffset holdoutStartUtc,int budget)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        frozenUtc=frozenUtc.ToUniversalTime();
        trainingStartUtc=trainingStartUtc.ToUniversalTime();
        trainingEndUtc=trainingEndUtc.ToUniversalTime();
        holdoutStartUtc=holdoutStartUtc.ToUniversalTime();
        if(!Digest(historicalManifestSha256) || baseline.Count is <1 or >MaxCandidates ||
            budget<1 || budget>baseline.Count || frozenUtc==default || frozenUtc>=trainingStartUtc ||
            trainingStartUtc>=trainingEndUtc || trainingEndUtc>=holdoutStartUtc ||
            trainingEndUtc-trainingStartUtc>TimeSpan.FromDays(366) ||
            holdoutStartUtc-trainingEndUtc>TimeSpan.FromDays(90))
            throw new ArgumentException("Invalid frozen research budget or temporal boundary.");
        var rows=baseline.ToArray();
        foreach(var row in rows)
        {
            if(row?.Parameters is null || row.Symbol!="SIMUSDT" ||
                row.Parameters.SlippagePctPerSide!=.05m || row.Parameters.TradingAuthorized)
                throw new ArgumentException("Only declared SIMUSDT baseline-candidate rows are permitted.");
        }
        var candidates=rows.Select(row=>
        {
            var id=ResearchExperimentIdentity.Create(row);
            var stress=row with {Parameters=row.Parameters with {SlippagePctPerSide=.20m}};
            _=ResearchExperimentIdentity.Create(stress);
            return new Candidate(id,row,stress);
        }).OrderBy(c=>c.Id,StringComparer.Ordinal).ToArray();
        if(candidates.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count()!=candidates.Length)
            throw new ArgumentException("Duplicate research candidate.");
        var id=Hash(new
        {
            Schema,HistoricalManifest=historicalManifestSha256,Frozen=frozenUtc,TrainingStart=trainingStartUtc,
            TrainingEnd=trainingEndUtc,HoldoutStart=holdoutStartUtc,Budget=budget,
            Objective="MIN_PAIRED_DECLARED_UTILITY",Costs="PLAN_0.05_AND_0.20_SLIPPAGE",
            Kernel="SAME_TEMPLATE_RBF_CANDLE_60_FAST_8_SLOW_24_THRESHOLD_1",NoiseVariance=Noise,
            Acquisition="UCB_KAPPA_1_ROUND_12_TIE_ID",Pool=candidates.Select(c=>new {
                c.Id,StressId=ResearchExperimentIdentity.Create(c.Stress)
            }).ToArray()
        });
        return new Protocol(id,historicalManifestSha256,frozenUtc,trainingStartUtc,trainingEndUtc,holdoutStartUtc,
            budget,Array.AsReadOnly(candidates));
    }

    public static Result Assess(Protocol protocol,string expectedProtocolId,IReadOnlyList<Trial> trials,DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        ArgumentNullException.ThrowIfNull(trials);
        if(protocol.Candidates is null || protocol.Candidates.Count is <1 or >MaxCandidates ||
            protocol.Candidates.Any(c=>c is null) || !Digest(expectedProtocolId))
            throw new ArgumentException("Missing protocol commitment.");
        var canonical=Create(protocol.Candidates.Select(c=>c.Baseline).ToArray(),protocol.HistoricalManifestSha256,
            protocol.FrozenUtc,protocol.TrainingStartUtc,protocol.TrainingEndUtc,protocol.HoldoutStartUtc,protocol.Budget);
        if(canonical.Id!=expectedProtocolId || canonical.Id!=protocol.Id ||
            !canonical.Candidates.SequenceEqual(protocol.Candidates))
            throw new ArgumentException("Research protocol commitment mismatch.");
        asOf=asOf.ToUniversalTime();
        if(asOf<canonical.FrozenUtc || trials.Count>canonical.Budget)
            throw new ArgumentException("Research cut-off or trial budget invalid.");
        var snapshot=trials.ToArray();
        var history=new List<(Candidate Candidate,double Utility)>();
        var committedEvidence=new HashSet<string>(StringComparer.Ordinal);
        DateTimeOffset? previousAvailable=null;
        foreach(var trial in snapshot)
        {
            if(trial is null || trial.ProtocolId!=canonical.Id ||
                trial.TrainingStartUtc!=canonical.TrainingStartUtc || trial.TrainingEndUtc!=canonical.TrainingEndUtc ||
                trial.CompletedUtc<canonical.TrainingEndUtc || trial.AvailableUtc<trial.CompletedUtc ||
                trial.AvailableUtc>asOf || trial.AvailableUtc>=canonical.HoldoutStartUtc ||
                (previousAvailable.HasValue && trial.CompletedUtc<=previousAvailable.Value) ||
                !Digest(trial.BaselineEvidenceSha256) || !Digest(trial.StressEvidenceSha256) ||
                !committedEvidence.Add(trial.BaselineEvidenceSha256) || !committedEvidence.Add(trial.StressEvidenceSha256) ||
                trial.BaselineUtility is <-1m or >1m || trial.StressUtility is <-1m or >1m)
                throw new ArgumentException("Invalid declared paired training evidence.");
            // Reconstruct selection BEFORE the next observed utility enters the posterior.
            var expected=Select(Estimates(canonical.Candidates,history));
            if(expected is null || trial.CandidateId!=expected.CandidateId)
                throw new ArgumentException("Trial selection is not the predeclared sequential policy.");
            var candidate=canonical.Candidates.Single(c=>c.Id==expected.CandidateId);
            history.Add((candidate,(double)Math.Min(trial.BaselineUtility,trial.StressUtility)));
            previousAvailable=trial.AvailableUtc;
        }
        var evidence=Hash(new
        {
            Schema,Protocol=canonical.Id,AsOf=asOf,Trials=snapshot.Select(t=>new
            {
                t.CandidateId,TrainingStart=t.TrainingStartUtc.ToUniversalTime(),TrainingEnd=t.TrainingEndUtc.ToUniversalTime(),
                Completed=t.CompletedUtc.ToUniversalTime(),Available=t.AvailableUtc.ToUniversalTime(),
                Baseline=t.BaselineEvidenceSha256,Stress=t.StressEvidenceSha256,
                BaselineUtility=t.BaselineUtility.ToString("G29",CultureInfo.InvariantCulture),
                StressUtility=t.StressUtility.ToString("G29",CultureInfo.InvariantCulture)
            }).ToArray()
        });
        int remaining=2*(canonical.Budget-history.Count);
        Result Blocked(string status)=>new(canonical.Id,evidence,status,null,remaining,Array.Empty<Estimate>());
        if(asOf<canonical.TrainingEndUtc)return Blocked("TRAINING_NOT_CLOSED");
        if(asOf>=canonical.HoldoutStartUtc)return Blocked("HOLDOUT_SEALED");
        if(remaining==0)return Blocked("BUDGET_EXHAUSTED");
        var estimates=Estimates(canonical.Candidates,history);
        var next=Select(estimates);
        if(next is null)throw new InvalidOperationException("Declared candidate pool exhausted unexpectedly.");
        return new Result(canonical.Id,evidence,"SYNTHETIC_EXPERIMENT_ONLY",next.CandidateId,remaining,
            Array.AsReadOnly(estimates));
    }

    private static Estimate? Select(IEnumerable<Estimate> rows)=>rows
        .OrderByDescending(x=>Math.Round(x.AcquisitionScore,12,MidpointRounding.ToEven))
        .ThenBy(x=>x.CandidateId,StringComparer.Ordinal).FirstOrDefault();

    // Independent templates; positive-semidefinite RBF of bounded configuration
    // coordinates inside each template. Costs are paired observations.
    private static double Kernel(Candidate a,Candidate b)
    {
        var x=a.Baseline.Parameters;var y=b.Baseline.Parameters;
        if(x.TemplateId!=y.TemplateId)return 0d;
        static double Sq(double d)=>d*d;
        double distance=Sq((x.CandleMinutes-y.CandleMinutes)/60d)+Sq((x.FastPeriod-y.FastPeriod)/8d)+
            Sq((x.SlowPeriod-y.SlowPeriod)/24d)+Sq((double)(x.ThresholdPct-y.ThresholdPct));
        return Math.Exp(-.5d*distance);
    }

    private static Estimate[] Estimates(IReadOnlyList<Candidate> candidates,List<(Candidate Candidate,double Utility)> history)
    {
        int n=history.Count;
        var lower=new double[n,n];
        // Cholesky of K + noise variance I, no matrix inversion.
        for(int i=0;i<n;i++)
        for(int j=0;j<=i;j++)
        {
            double entry=Kernel(history[i].Candidate,history[j].Candidate)+(i==j?Noise:0d);
            for(int k=0;k<j;k++)entry-=lower[i,k]*lower[j,k];
            if(i==j)
            {
                if(!double.IsFinite(entry) || entry<=0d)throw new InvalidOperationException("Nonpositive covariance pivot.");
                lower[i,j]=Math.Sqrt(entry);
            }
            else lower[i,j]=entry/lower[j,j];
        }
        var y=SolveLower(lower,history.Select(h=>h.Utility).ToArray());
        var tried=history.Select(h=>h.Candidate.Id).ToHashSet(StringComparer.Ordinal);
        return candidates.Where(c=>!tried.Contains(c.Id)).Select(c=>
        {
            var k=SolveLower(lower,history.Select(h=>Kernel(c,h.Candidate)).ToArray());
            double mean=0d,variance=1d;
            for(int i=0;i<n;i++){mean+=y[i]*k[i];variance-=k[i]*k[i];}
            if(!double.IsFinite(mean) || !double.IsFinite(variance) || variance < -1e-10 || variance>1d+1e-10)
                throw new InvalidOperationException("Invalid posterior.");
            variance=Math.Clamp(variance,0d,1d);
            double acquisition=mean+Math.Sqrt(variance);
            if(!double.IsFinite(acquisition))throw new InvalidOperationException("Invalid acquisition.");
            return new Estimate(c.Id,mean,variance,acquisition);
        }).ToArray();
    }

    private static double[] SolveLower(double[,] lower,double[] rhs)
    {
        var solution=new double[rhs.Length];
        for(int i=0;i<rhs.Length;i++)
        {
            double value=rhs[i];
            for(int j=0;j<i;j++)value-=lower[i,j]*solution[j];
            solution[i]=value/lower[i,i];
        }
        return solution;
    }

    private static bool Digest(string? value)=>value is {Length:64} && value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
