using RAC.Domain;

namespace RAC.Application;

/// <summary>Declared roadmap capabilities are not proved adapters or operational permissions.</summary>
[Flags]
public enum BrokerCapability
{
    None = 0,
    PublicReferenceQuotes = 1,
    PrivateBalances = 2,
    SymbolFilters = 4,
    SpotOrders = 8,
    Cancellation = 16,
    Reconciliation = 32,
    Health = 64
}

public sealed record BrokerProviderDeclaration(string Provider, BrokerEnvironment Environment,
    BrokerCapability DeclaredCapabilities);

public sealed record BrokerProviderView(string Provider, BrokerEnvironment Environment,
    BrokerCapability DeclaredCapabilities, BrokerCapability RegisteredCapabilities)
{
    public bool OperationallyVerified => false;
    public bool TradingAuthorized => false;
}

/// <summary>
/// Stateless metadata validation and catalog over trusted adapter registration.
/// A future persistence layer must enforce uniqueness and mutation atomically;
/// neither this policy nor an arbitrary supplied snapshot authenticates users.
/// </summary>
public sealed class BrokerAccountDirectoryPolicy
{
    private const BrokerCapability KnownCapabilities = BrokerCapability.PublicReferenceQuotes |
        BrokerCapability.PrivateBalances | BrokerCapability.SymbolFilters | BrokerCapability.SpotOrders |
        BrokerCapability.Cancellation | BrokerCapability.Reconciliation | BrokerCapability.Health;
    private readonly BrokerPublicMarketRegistry registry;
    private readonly Dictionary<(string Provider,BrokerEnvironment Environment),BrokerProviderView> providers = new();

    public BrokerAccountDirectoryPolicy(BrokerPublicMarketRegistry registry,
        IReadOnlyList<BrokerProviderDeclaration> declarations)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(declarations);
        this.registry=registry;
        foreach (var declaration in declarations)
        {
            if (declaration is null || !BrokerAccountScope.IsProviderId(declaration.Provider) ||
                !Enum.IsDefined(declaration.Environment) || declaration.DeclaredCapabilities == BrokerCapability.None ||
                (declaration.DeclaredCapabilities & ~KnownCapabilities) != 0 ||
                !providers.TryAdd((declaration.Provider,declaration.Environment),
                    new BrokerProviderView(declaration.Provider,declaration.Environment,
                        declaration.DeclaredCapabilities,BrokerCapability.None)))
                throw new ArgumentException("Invalid or duplicate broker provider declaration.",nameof(declarations));
        }
        foreach (var registered in registry.Available)
        {
            var key=(registered.Provider,registered.Environment);
            if (!providers.TryGetValue(key,out var declared) ||
                !declared.DeclaredCapabilities.HasFlag(BrokerCapability.PublicReferenceQuotes))
                throw new ArgumentException("Registered public adapter has no matching declaration.",nameof(declarations));
            providers[key]=declared with { RegisteredCapabilities=BrokerCapability.PublicReferenceQuotes };
        }
    }

    public IReadOnlyList<BrokerProviderView> Providers => Array.AsReadOnly(providers.Values
        .OrderBy(p=>p.Provider,StringComparer.Ordinal).ThenBy(p=>p.Environment).ToArray());

    /// <summary>Returns validated disabled metadata; does not persist or create a provider account.</summary>
    public BrokerAccountProfile Register(IReadOnlyList<BrokerAccountProfile> existing, BrokerAccountScope scope,
        string displayName, string referenceCurrency)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ValidateSnapshot(existing);
        if (!providers.ContainsKey((scope.Provider,scope.Environment)))
            throw new ArgumentException("Provider environment is not declared.",nameof(scope));
        var proposed=new BrokerAccountProfile(scope,displayName,referenceCurrency);
        if (existing.Any(a=>a.Scope.AccountId==scope.AccountId || SameAlias(a,proposed)))
            throw new ArgumentException("Duplicate account identifier or scoped display name.",nameof(scope));
        return proposed;
    }
    public BrokerAccountProfile Get(IReadOnlyList<BrokerAccountProfile> existing, BrokerAccountScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ValidateSnapshot(existing);
        return existing.SingleOrDefault(a=>a.Scope == scope) ??
            throw new ArgumentException("Account scope not found.",nameof(scope));
    }

    public BrokerAccountProfile Update(IReadOnlyList<BrokerAccountProfile> existing, BrokerAccountScope scope,
        string displayName, string referenceCurrency, BrokerAccountState state)
    {
        var current=Get(existing,scope);
        var proposed=new BrokerAccountProfile(current.Scope,displayName,referenceCurrency,state);
        if (state==BrokerAccountState.PaperPublicReadEnabled && !CanReadPaper(scope))
            throw new ArgumentException("No registered PAPER public market adapter.",nameof(state));
        if (existing.Any(a=>a.Scope.AccountId != scope.AccountId && SameAlias(a,proposed)))
            throw new ArgumentException("Duplicate scoped display name.",nameof(displayName));
        return proposed;
    }

    /// <summary>
    /// Rechecks exact scope, metadata state and registered adapter before public read.
    /// Returns USDT reference prices; display currency is metadata, not conversion.
    /// </summary>
    public async Task<BrokerAccountMarketSnapshot> ReadRegisteredPaperQuotesAsync(
        IReadOnlyList<BrokerAccountProfile> existing, BrokerAccountScope scope, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var profile=Get(existing,scope);
        if (profile.State!=BrokerAccountState.PaperPublicReadEnabled || !CanReadPaper(profile.Scope))
            throw new InvalidOperationException("Account is not enabled for registered PAPER public quotes.");
        return await registry.ReadAsync(profile.Scope,ct);
    }

    private bool CanReadPaper(BrokerAccountScope scope) =>
        scope.Environment==BrokerEnvironment.Paper &&
        providers.TryGetValue((scope.Provider,scope.Environment),out var provider) &&
        provider.RegisteredCapabilities.HasFlag(BrokerCapability.PublicReferenceQuotes);

    private static bool SameAlias(BrokerAccountProfile a,BrokerAccountProfile b) =>
        a.Scope.Provider==b.Scope.Provider && a.Scope.Environment==b.Scope.Environment &&
        string.Equals(a.DisplayName,b.DisplayName,StringComparison.OrdinalIgnoreCase);

    private static void ValidateSnapshot(IReadOnlyList<BrokerAccountProfile> existing)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var ids=new HashSet<Guid>();
        var aliases=new Dictionary<(string Provider,BrokerEnvironment Environment),HashSet<string>>();
        foreach (var account in existing)
        {
            if (account is null || !ids.Add(account.Scope.AccountId))
                throw new ArgumentException("Invalid or duplicate account identity in snapshot.",nameof(existing));
            var key=(account.Scope.Provider,account.Scope.Environment);
            if (!aliases.TryGetValue(key,out var names))
            {
                names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                aliases.Add(key,names);
            }
            if (!names.Add(account.DisplayName))
                throw new ArgumentException("Duplicate scoped account display name in snapshot.",nameof(existing));
        }
    }
}
