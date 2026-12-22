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
        if (!OperatingSystem.IsWindows() || scope.Environment == BrokerEnvironment.Paper) return false;
        try { return InspectCredentialPath(GetPath(scope)); }
        catch (InvalidOperationException) { return false; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (System.Security.SecurityException) { return false; }
    }

    public void Save(BrokerAccountScope scope, ReadOnlySpan<byte> payload)
    {
        CheckScope(scope);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows DPAPI required.");
        if (payload.Length is < 1 or > MaxPayloadBytes)
            throw new ArgumentException("Invalid credential payload length.", nameof(payload));
        var path = GetPath(scope);
        InspectCredentialPath(path); // Check every existing ancestor before creating any directory.
        Directory.CreateDirectory(directory);
        InspectCredentialPath(path); // Recheck after creation.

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
                    InspectCredentialPath(temporary);
                    using (var stream = new FileStream(temporary, FileMode.CreateNew,
                        FileAccess.Write, FileShare.None))
                    {
                        stream.Write(encrypted);
                        stream.Flush(flushToDisk: true);
                    }
                    if (!InspectCredentialPath(temporary))
                        throw new InvalidOperationException("Credential temporary envelope is missing.");
                    InspectCredentialPath(path);
                    File.Move(temporary, path, overwrite: true);
                }
                finally
                {
                    if (InspectCredentialPath(temporary)) File.Delete(temporary);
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
        if (!InspectCredentialPath(path)) throw new InvalidOperationException("Credential not configured.");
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
        if (!InspectCredentialPath(path)) return;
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

    // Walk top-down; never probe a child until every existing parent was checked.
    // Missing paths are valid for future creation, but reparse points never are.
    private static bool InspectCredentialPath(string path)
    {
        var root = Path.GetPathRoot(path);
        if (root is not { Length: 3 } || root[1] != ':' ||
            root[2] != Path.DirectorySeparatorChar)
            throw new InvalidOperationException("Credential storage requires a local drive path.");
        var current = root;
        var attributes = ReadSafeAttributes(current);
        if (attributes is null)
            throw new InvalidOperationException("Credential storage drive is unavailable.");
        foreach (var component in path[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries))
        {
            if ((attributes.Value & FileAttributes.Directory) == 0)
                throw new InvalidOperationException("Credential storage ancestor is not a directory.");
            current = Path.Combine(current, component);
            attributes = ReadSafeAttributes(current);
            if (attributes is null) return false;
        }
        if ((attributes.Value & FileAttributes.Directory) != 0)
            throw new InvalidOperationException("Credential envelope path is not a file.");
        return true;
    }

    private static FileAttributes? ReadSafeAttributes(string path)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Credential storage path must not contain a reparse point.");
        return attributes;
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
