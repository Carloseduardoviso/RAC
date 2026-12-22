namespace RAC.Domain;

public enum BrokerEnvironment
{
    Paper = 1,
    Testnet = 2,
    Real = 3
}

/// <summary>Stable identity only, not an authorization or a credential container.</summary>
public sealed record BrokerAccountScope
{
    public BrokerAccountScope(Guid accountId, string provider, BrokerEnvironment environment)
    {
        if (accountId == Guid.Empty) throw new ArgumentException("Account id is required.", nameof(accountId));
        if (!IsProviderId(provider)) throw new ArgumentException("Invalid provider id.", nameof(provider));
        if (!Enum.IsDefined(environment)) throw new ArgumentException("Invalid broker environment.", nameof(environment));
        AccountId = accountId;
        Provider = provider;
        Environment = environment;
    }

    public Guid AccountId { get; }
    public string Provider { get; }
    public BrokerEnvironment Environment { get; }

    public static bool IsProviderId(string? value) =>
        value is { Length: >= 2 and <= 32 } &&
        value[0] is >= 'A' and <= 'Z' &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
}
