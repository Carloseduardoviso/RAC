using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Bounded Q-learning in a fixed nonfinancial toy corridor.
/// Declared timestamps and fingerprints are not proof of prospective custody.</summary>
public static class RacSyntheticReinforcementLab
{
    private const int States=3, Terminal=3, Actions=2, MaxSteps=8;
    private const decimal Alpha=.5m, Gamma=.9m;
    private const string Version="RAC_SYNTHETIC_CORRIDOR_Q_V1";

    public sealed record Protocol(DateTimeOffset DeclaredUtc, DateTimeOffset TrainStartUtc,
        DateTimeOffset TrainEndUtc, DateTimeOffset HoldoutStartUtc, DateTimeOffset HoldoutEndUtc,
        uint TrainingSeed, uint HoldoutSeed, int TrainingEpisodes, int HoldoutEpisodes);
    public sealed record Cell(int State,int Action,decimal Q,int Visits);
    public sealed record FrozenTraining(Protocol Protocol,DateTimeOffset FrozenUtc,
        IReadOnlyList<Cell> Cells,int TrainingTransitions,string TrainingTraceSha256,string EvidenceSha256)
    {
        public bool HoldoutEvaluated=>false;
        public bool TradingAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool PromotionAuthorized=>false;
    }
    public sealed record HoldoutReport(string Status,int EpisodeCount,int CandidateSuccesses,
        int BaselineSuccesses,decimal CandidateMeanReward,decimal BaselineMeanReward,
        string PolicyEvidenceSha256,string StartStatesSha256,string EvidenceSha256)
    {
        public bool ProspectiveEvidenceAuthenticated=>false;
        public bool MarketEvaluated=>false;
        public bool RankingAuthorized=>false;
        public bool TradingAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool PromotionAuthorized=>false;
    }
    private sealed record Transition(int Episode,int Step,int State,int Action,int Next,int Reward,string UpdatedQ);

    public static FrozenTraining Train(Protocol protocol,DateTimeOffset asOf,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var p=CanonicalProtocol(protocol);
        var freeze=asOf.ToUniversalTime();
        if(freeze<p.TrainEndUtc||freeze>=p.HoldoutStartUtc)
            throw new ArgumentException("Training freeze outside declared window.",nameof(asOf));
        var q=new decimal[States,Actions];
        var visits=new int[States,Actions];
        var random=new Generator(p.TrainingSeed);
        var trace=new List<Transition>(p.TrainingEpisodes*MaxSteps);
        for(int episode=0;episode<p.TrainingEpisodes;episode++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int state=random.Next(States);
            for(int step=0;step<MaxSteps;step++)
            {
                int action=random.Next(4)==0?random.Next(Actions):Greedy(q,state);
                var (next,reward)=Move(state,action);
                decimal future=next==Terminal?0m:Math.Max(q[next,0],q[next,1]);
                var old=q[state,action];
                // Fixed rounding prevents decimal scale growth.
                q[state,action]=decimal.Round(old+Alpha*(reward+Gamma*future-old),12,MidpointRounding.ToEven);
                visits[state,action]++;
                trace.Add(new(episode,step,state,action,next,reward,DecimalText(q[state,action])));
                state=next;
                if(state==Terminal)break;
            }
        }
        var cells=new List<Cell>(States*Actions);
        for(int state=0;state<States;state++)
            for(int action=0;action<Actions;action++)
                cells.Add(new(state,action,q[state,action],visits[state,action]));
        // No holdout seed, count or observations enter the learning trace.
        string traceHash=Hash(new {Schema=Version,Seed=p.TrainingSeed,Episodes=p.TrainingEpisodes,Trace=trace});
        string evidence=Hash(new {Schema=Version,Protocol=p,FrozenUtc=freeze,Trace=traceHash,
            TrainingTransitions=trace.Count,Cells=cells.Select(c=>new {c.State,c.Action,Q=DecimalText(c.Q),c.Visits})});
        return new(p,freeze,Array.AsReadOnly(cells.ToArray()),trace.Count,traceHash,evidence);
    }

    public static HoldoutReport Evaluate(FrozenTraining frozen,DateTimeOffset asOf,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(frozen);
        var p=CanonicalProtocol(frozen.Protocol);
        if(asOf.ToUniversalTime()<p.HoldoutEndUtc||frozen.Cells is null||frozen.Cells.Count!=States*Actions)
            throw new ArgumentException("Holdout unavailable or incomplete policy evidence.",nameof(frozen));
        // Verify the declared freeze using only bounded TRAIN input, never holdout outcomes.
        var expected=Train(p,frozen.FrozenUtc,cancellationToken);
        if(frozen.TrainingTransitions!=expected.TrainingTransitions||
            frozen.TrainingTraceSha256!=expected.TrainingTraceSha256||
            frozen.EvidenceSha256!=expected.EvidenceSha256||
            !expected.Cells.SequenceEqual(frozen.Cells))
            throw new ArgumentException("Frozen policy evidence mismatch.",nameof(frozen));
        var q=new decimal[States,Actions];
        foreach(var c in expected.Cells)q[c.State,c.Action]=c.Q;
        var starts=new Generator(p.HoldoutSeed);
        uint baselineSeed=p.HoldoutSeed^0x9E3779B9u;
        var baseline=new Generator(baselineSeed==0?0xA341316Cu:baselineSeed);
        var startStates=new int[p.HoldoutEpisodes];
        int candidateSuccess=0,baselineSuccess=0,candidateTotal=0,baselineTotal=0;
        for(int i=0;i<p.HoldoutEpisodes;i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int start=starts.Next(States);
            startStates[i]=start;
            var candidate=Episode(start,state=>Greedy(q,state));
            var reference=Episode(start,_=>baseline.Next(Actions));
            candidateTotal+=candidate.Reward;
            baselineTotal+=reference.Reward;
            if(candidate.Success)candidateSuccess++;
            if(reference.Success)baselineSuccess++;
        }
        var candidateMean=(decimal)candidateTotal/p.HoldoutEpisodes;
        var baselineMean=(decimal)baselineTotal/p.HoldoutEpisodes;
        string startHash=Hash(new {Schema=Version,StartStates=startStates});
        const string status="SYNTHETIC_COMPARISON_ONLY";
        string evidence=Hash(new {Schema=Version,Status=status,Policy=expected.EvidenceSha256,StartStates=startHash,
            p.HoldoutEpisodes,CandidateSuccesses=candidateSuccess,BaselineSuccesses=baselineSuccess,
            CandidateMean=DecimalText(candidateMean),BaselineMean=DecimalText(baselineMean)});
        return new(status,p.HoldoutEpisodes,candidateSuccess,baselineSuccess,candidateMean,baselineMean,
            expected.EvidenceSha256,startHash,evidence);
    }

    private static (int Reward,bool Success) Episode(int start,Func<int,int> act)
    {
        int state=start,total=0;
        for(int step=0;step<MaxSteps;step++)
        {
            var move=Move(state,act(state));
            total+=move.Reward;
            state=move.Next;
            if(state==Terminal)return (total,true);
        }
        return (total,false);
    }

    private static int Greedy(decimal[,] q,int state)=>q[state,1]>q[state,0]?1:0;
    private static (int Next,int Reward) Move(int state,int action)
    {
        int next=action==0?Math.Max(0,state-1):state+1;
        return (next,next==Terminal?10:-1);
    }

    private static Protocol CanonicalProtocol(Protocol p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if(p.DeclaredUtc==default||p.DeclaredUtc>p.TrainStartUtc||
            p.TrainStartUtc>=p.TrainEndUtc||p.TrainEndUtc>=p.HoldoutStartUtc||
            p.HoldoutStartUtc>=p.HoldoutEndUtc||p.HoldoutEndUtc-p.DeclaredUtc>TimeSpan.FromDays(365)||
            p.TrainingSeed==0||p.HoldoutSeed==0||p.TrainingSeed==p.HoldoutSeed||
            p.TrainingEpisodes is <1 or >512||p.HoldoutEpisodes is <1 or >128)
            throw new ArgumentException("Invalid bounded synthetic protocol.",nameof(p));
        return p with {DeclaredUtc=p.DeclaredUtc.ToUniversalTime(),TrainStartUtc=p.TrainStartUtc.ToUniversalTime(),
            TrainEndUtc=p.TrainEndUtc.ToUniversalTime(),HoldoutStartUtc=p.HoldoutStartUtc.ToUniversalTime(),
            HoldoutEndUtc=p.HoldoutEndUtc.ToUniversalTime()};
    }

    private static string DecimalText(decimal d)=>d.ToString("G29",CultureInfo.InvariantCulture);
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    // Fixed algorithm; no process-global RNG or dependency on runtime Random version.
    private sealed class Generator(uint seed)
    {
        private uint state=seed;
        public int Next(int bound)
        {
            state^=state<<13; state^=state>>17; state^=state<<5;
            return (int)(state%(uint)bound);
        }
    }
}
