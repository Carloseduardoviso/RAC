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
    private const int MaxEncryptedBytes = 64 * 1024;
    private readonly string directory;

    public BrokerReadOnlyCredentialVault(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        this.directory = Path.GetFullPath(directory);
    }

    public bool IsConfigured(BrokerAccountScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return OperatingSystem.IsWindows() && scope.Environment != BrokerEnvironment.Paper &&
            File.Exists(GetPath(scope));
    }

    public void Save(BrokerAccountScope scope, ReadOnlySpan<byte> payload)
    {
        CheckScope(scope);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows DPAPI required.");
        if (payload.Length is < 1 or > MaxPayloadBytes)
            throw new ArgumentException("Invalid credential payload length.", nameof(payload));
        Directory.CreateDirectory(directory);
        RejectReparsePoint(directory);
        var path = GetPath(scope);
        if (File.Exists(path)) RejectReparsePoint(path);

        var plain = payload.ToArray();
        try
        {
            var encrypted = ProtectedData.Protect(plain, Entropy(scope), DataProtectionScope.CurrentUser);
            try
            {
                if (encrypted.Length > MaxEncryptedBytes)
                    throw new InvalidOperationException("Encrypted credential payload exceeded its limit.");
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var stream = new FileStream(temporary, FileMode.CreateNew,
                        FileAccess.Write, FileShare.None))
                    {
                        stream.Write(encrypted);
                        stream.Flush(flushToDisk: true);
                    }
                    File.Move(temporary, path, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
            }
            finally { CryptographicOperations.ZeroMemory(encrypted); }
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public BrokerCredentialLease Load(BrokerAccountScope scope)
    {
        CheckScope(scope);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows DPAPI required.");
        var path = GetPath(scope);
        if (!File.Exists(path)) throw new InvalidOperationException("Credential not configured.");
        RejectReparsePoint(directory);
        RejectReparsePoint(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is < 1 or > MaxEncryptedBytes)
            throw new InvalidOperationException("Invalid encrypted credential payload.");
        var encrypted = new byte[(int)stream.Length];
        try
        {
            stream.ReadExactly(encrypted);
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
        if (!File.Exists(path)) return;
        RejectReparsePoint(directory);
        RejectReparsePoint(path);
        File.Delete(path);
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

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Credential storage path must not be a reparse point.");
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
