using System.Globalization;
using System.Text;

namespace RAC.Domain;

public enum BrokerAccountState
{
    Disabled = 1,
    PaperPublicReadEnabled = 2
}

/// <summary>Immutable metadata only; neither credentials nor authorization to trade.</summary>
public sealed record BrokerAccountProfile
{
    public BrokerAccountProfile(BrokerAccountScope scope, string displayName, string referenceCurrency,
        BrokerAccountState state = BrokerAccountState.Disabled)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > 80 ||
            displayName.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
            throw new ArgumentException("Invalid account display name.", nameof(displayName));
        var normalized = displayName.Trim().Normalize(NormalizationForm.FormC);
        if (normalized.Length is < 1 or > 80)
            throw new ArgumentException("Invalid account display name.", nameof(displayName));
        if (referenceCurrency is not { Length: >= 3 and <= 8 } ||
            !referenceCurrency.All(c => c is >= 'A' and <= 'Z'))
            throw new ArgumentException("Invalid reference currency.", nameof(referenceCurrency));
        if (!Enum.IsDefined(state) ||
            state == BrokerAccountState.PaperPublicReadEnabled && scope.Environment != BrokerEnvironment.Paper)
            throw new ArgumentException("Invalid account metadata state for environment.", nameof(state));
        Scope = scope;
        DisplayName = normalized;
        ReferenceCurrency = referenceCurrency;
        State = state;
    }

    public BrokerAccountScope Scope { get; }
    public string DisplayName { get; }
    public string ReferenceCurrency { get; }
    public BrokerAccountState State { get; }
    public bool TradingAuthorized => false;
}
