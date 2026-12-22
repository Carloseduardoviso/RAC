using System.Security.Cryptography;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class BrokerCredentialVaultTests
{
    [Fact]
    public void Paper_keeps_no_private_credentials()
    {
        var root = Path.Combine(Path.GetTempPath(), "RAC-BrokerVault-Test-" + Guid.NewGuid().ToString("N"));
        var vault = new BrokerReadOnlyCredentialVault(root);
        var account = new BrokerAccountScope(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Paper);
        Assert.Throws<InvalidOperationException>(() => vault.Save(account, [1, 2, 3]));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Encrypted_storage_is_bound_to_provider_account_environment_and_supports_rotation()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "RAC-BrokerVault-Test-" + Guid.NewGuid().ToString("N"));
        var vault = new BrokerReadOnlyCredentialVault(root);
        var account = new BrokerAccountScope(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Testnet);
        var other = new BrokerAccountScope(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Testnet);
        var sameIdOtherProvider = new BrokerAccountScope(account.AccountId, "KRAKEN", BrokerEnvironment.Testnet);
        var sameIdOtherEnvironment = new BrokerAccountScope(account.AccountId, "BINANCE", BrokerEnvironment.Real);
        var first = RandomNumberGenerator.GetBytes(64);
        var replacement = RandomNumberGenerator.GetBytes(64);
        try
        {
            vault.Save(account, first);
            var file = Assert.Single(Directory.GetFiles(root));
            var encrypted = File.ReadAllBytes(file);
            Assert.False(encrypted.AsSpan().IndexOf(first) >= 0);
            using (var lease = vault.Load(account))
                Assert.True(lease.Payload.SequenceEqual(first));
            Assert.False(vault.IsConfigured(other));
            Assert.False(vault.IsConfigured(sameIdOtherProvider));
            Assert.False(vault.IsConfigured(sameIdOtherEnvironment));
            Assert.Throws<InvalidOperationException>(() => vault.Load(other));
            vault.Save(other, replacement);
            var otherFile = Directory.GetFiles(root).Single(x => x != file);
            // An encrypted blob copied across account scopes must not decrypt.
            File.WriteAllBytes(otherFile, encrypted);
            Assert.Throws<CryptographicException>(() => vault.Load(other));
            vault.Save(account, replacement);
            using (var lease = vault.Load(account))
                Assert.True(lease.Payload.SequenceEqual(replacement));
            vault.RevokeLocal(account);
            Assert.False(vault.IsConfigured(account));
            Assert.True(vault.IsConfigured(other));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(first);
            CryptographicOperations.ZeroMemory(replacement);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Disposed_secret_lease_cannot_be_read()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "RAC-BrokerVault-Test-" + Guid.NewGuid().ToString("N"));
        var account = new BrokerAccountScope(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Testnet);
        var vault = new BrokerReadOnlyCredentialVault(root);
        try
        {
            vault.Save(account, RandomNumberGenerator.GetBytes(64));
            var lease = vault.Load(account);
            lease.Dispose();
            Assert.Throws<ObjectDisposedException>(() => { _ = lease.Payload.Length; });
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Junction_in_vault_path_blocks_all_operations_before_access(bool nested)
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "RAC-BrokerVault-Test-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(root, "target");
        var junction = Path.Combine(root, "junction");
        Directory.CreateDirectory(target);
        var account = new BrokerAccountScope(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Testnet);
        var payload = RandomNumberGenerator.GetBytes(32);
        try
        {
            var physical = nested ? Path.Combine(target, "nested", "vault") : target;
            var redirected = nested ? Path.Combine(junction, "nested", "vault") : junction;
            var genuine = new BrokerReadOnlyCredentialVault(physical);
            genuine.Save(account, payload);
            var envelope = Assert.Single(Directory.GetFiles(physical));
            var before = File.ReadAllBytes(envelope);
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "cmd.exe", $"/d /c mklink /J \"{junction}\" \"{target}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            }) ?? throw new InvalidOperationException("Cannot launch junction test.");
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
            Assert.True((File.GetAttributes(junction) & FileAttributes.ReparsePoint) != 0);

            var blocked = new BrokerReadOnlyCredentialVault(redirected);
            Assert.False(blocked.IsConfigured(account));
            Assert.Throws<InvalidOperationException>(() => blocked.Load(account));
            Assert.Throws<InvalidOperationException>(() => blocked.Save(account, [9, 8, 7]));
            Assert.Throws<InvalidOperationException>(() => blocked.RevokeLocal(account));
            Assert.Equal(before, File.ReadAllBytes(envelope));

            var missing = new BrokerReadOnlyCredentialVault(Path.Combine(junction, "must-not-exist", "vault"));
            Assert.False(missing.IsConfigured(account));
            Assert.Throws<InvalidOperationException>(() => missing.Save(account, payload));
            Assert.False(Directory.Exists(Path.Combine(target, "must-not-exist")));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
            if (Directory.Exists(junction)) Directory.Delete(junction);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
