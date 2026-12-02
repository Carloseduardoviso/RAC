namespace RAC.Application;

// Provisioning is a proposal only; registration never starts an executor.
public static class RacOrganizationFactory
{
    public sealed record Proposal(string Id,string Name,string Role,string ReportsTo,string State,bool TradingAuthorized,string? Asset);
    public static Proposal Create(string id,string name,string role,string? asset=null)
    {
        if(string.IsNullOrWhiteSpace(id)||id.Length>80||!id.StartsWith("virtual-",StringComparison.Ordinal)||
            id.Length<=8||id.Any(c=>!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
            throw new ArgumentException("Invalid virtual identity.",nameof(id));
        if(string.IsNullOrWhiteSpace(name)||name.Length>100||name.Any(char.IsControl))
            throw new ArgumentException("Invalid name.",nameof(name));
        var leader=role switch
        {
            "MARKET_DISCOVERY" or "QUANTITATIVE_RESEARCH"=>"rebeca",
            "CAPITAL_ANALYSIS" or "LIQUIDITY_COST_ANALYSIS" or "AUDIT"=>"carlos",
            "EXCHANGE_HEALTH" or "PAPER_TRADING"=>"ana",
            _=>throw new ArgumentException("Unsupported competency.",nameof(role))
        };
        if(role!="PAPER_TRADING" && asset!=null) throw new ArgumentException("Asset is only supported for PAPER_TRADING.",nameof(asset));
        return new(id,name.Trim(),role,leader,"PENDING_HOMOLOGATION",false,RacOrganizationDemand.NormalizeAsset(role,asset));
    }
}
