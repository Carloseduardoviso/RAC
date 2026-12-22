using System.Security.Cryptography;
using System.Text;
using RAC.Domain;

namespace RAC.Infrastructure;

/// <summary>
/// Local Windows DPAPI primitive for future read-only broker credentials.
/// No API, provider connection, account provisioning or trading permission.
/// The directory must be selected by trusted server configuration, not users.
/// </summary>
public sealed class BrokerReadOnlyCredentialVault
{
    private const int MaxPayloadBytes = 16 * 1024;
    private readonly string directory;

    public BrokerReadOnlyCredentialVault(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        this.directory = RacLocalCredentialFile.Normalize(directory);
    }

    public bool IsConfigured(BrokerAccountScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (!OperatingSystem.IsWindows() || scope.Environment == BrokerEnvironment.Paper) return false;
        return RacLocalCredentialFile.IsConfigured(GetPath(scope));
    }

    public void Save(BrokerAccountScope scope, ReadOnlySpan<byte> payload)
    {
        CheckScope(scope);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows DPAPI required.");
        if (payload.Length is < 1 or > MaxPayloadBytes)
            throw new ArgumentException("Invalid credential payload length.", nameof(payload));
        var path = GetPath(scope);
        var plain = payload.ToArray();
        try
        {
            var encrypted = ProtectedData.Protect(plain, Entropy(scope), DataProtectionScope.CurrentUser);
            try { RacLocalCredentialFile.Write(path, encrypted); }
            finally { CryptographicOperations.ZeroMemory(encrypted); }
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public BrokerCredentialLease Load(BrokerAccountScope scope)
    {
        CheckScope(scope);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows DPAPI required.");
        var path = GetPath(scope);
        var encrypted = RacLocalCredentialFile.Read(path);
        try
        {
            var plain = ProtectedData.Unprotect(encrypted, Entropy(scope), DataProtectionScope.CurrentUser);
            if (plain.Length is < 1 or > MaxPayloadBytes)
            {
                CryptographicOperations.ZeroMemory(plain);
                throw new InvalidOperationException("Invalid credential payload.");
            }
            return new BrokerCredentialLease(plain);
        }
        finally { CryptographicOperations.ZeroMemory(encrypted); }
    }

    /// <summary>Deletes only the scoped local envelope; does not revoke a provider API key.</summary>
    public void RevokeLocal(BrokerAccountScope scope)
    {
        CheckScope(scope);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows DPAPI required.");
        var path = GetPath(scope);
        RacLocalCredentialFile.Delete(path);
    }

    private string GetPath(BrokerAccountScope scope) => Path.Combine(directory,
        $"{scope.Provider}.{scope.Environment}.{scope.AccountId:N}.readonly.dpapi");

    private static byte[] Entropy(BrokerAccountScope scope) => Encoding.UTF8.GetBytes(
        $"RAC.Broker.ReadOnly.v1|{scope.Provider}|{scope.Environment}|{scope.AccountId:N}");

    private static void CheckScope(BrokerAccountScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.Environment == BrokerEnvironment.Paper)
            throw new InvalidOperationException("PAPER does not store private broker credentials.");
    }
}

/// <summary>Decrypted memory with explicit disposal; never serialize or log the lease.</summary>
public sealed class BrokerCredentialLease : IDisposable
{
    private byte[]? payload;
    internal BrokerCredentialLease(byte[] payload) => this.payload = payload;
    public ReadOnlySpan<byte> Payload => payload ?? throw new ObjectDisposedException(nameof(BrokerCredentialLease));
    public void Dispose()
    {
        var bytes = Interlocked.Exchange(ref payload, null);
        if (bytes is not null) CryptographicOperations.ZeroMemory(bytes);
    }
    public override string ToString() => "[REDACTED BROKER CREDENTIAL]";
}
