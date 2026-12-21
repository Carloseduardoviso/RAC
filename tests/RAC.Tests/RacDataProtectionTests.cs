using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RAC.Tests;

public sealed class RacDataProtectionTests
{
    [Fact]
    public void Wrong_certificate_cannot_recover_existing_key_ring()
    {
        var dir = Directory.CreateTempSubdirectory("rac-dp-isolation-");
        try
        {
            var keys = dir.CreateSubdirectory("keys");
            string MakeCertificate(string name)
            {
                using var rsa = RSA.Create(2048);
                var request = new CertificateRequest("CN=RAC synthetic " + name, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
                var path = Path.Combine(dir.FullName, name + ".pfx");
                File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx));
                return path;
            }
            ServiceProvider Build(string certificatePath)
            {
                var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
                {
                    ["Rac:DataProtection:RequireEncryption"] = "true",
                    ["Rac:DataProtection:CertificatePath"] = certificatePath
                }).Build();
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddDataProtection().PersistKeysToFileSystem(keys).SetApplicationName("RAC wrong certificate test");
                RacDataProtection.Configure(services, config);
                return services.BuildServiceProvider();
            }
            var firstCertificate = MakeCertificate("first");
            var secondCertificate = MakeCertificate("second");
            string ciphertext;
            using (var first = Build(firstCertificate))
                ciphertext = first.GetRequiredService<IDataProtectionProvider>().CreateProtector("session").Protect("synthetic payload");
            using (var second = Build(secondCertificate))
                Assert.ThrowsAny<CryptographicException>(() => second.GetRequiredService<IDataProtectionProvider>().CreateProtector("session").Unprotect(ciphertext));
            using (var restored = Build(firstCertificate))
                Assert.Equal("synthetic payload", restored.GetRequiredService<IDataProtectionProvider>().CreateProtector("session").Unprotect(ciphertext));
        }
        finally { dir.Delete(true); }
    }
    [Fact]
    public void Required_encryption_rejects_missing_certificate()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["Rac:DataProtection:RequireEncryption"] = "true" }).Build();
        Assert.Throws<InvalidOperationException>(() => RacDataProtection.Configure(new ServiceCollection(), config));
    }

    [Fact]
    public void Password_file_is_bounded_and_load_errors_do_not_disclose_paths()
    {
        var dir = Directory.CreateTempSubdirectory("rac-dp-password-");
        try
        {
            const string password = "synthetic-only-password!";
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=RAC synthetic password", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
            var certPath = Path.Combine(dir.FullName, "synthetic.pfx");
            var passwordPath = Path.Combine(dir.FullName, "password.txt");
            File.WriteAllBytes(certPath, cert.Export(X509ContentType.Pfx, password));
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["Rac:DataProtection:RequireEncryption"] = "true",
                ["Rac:DataProtection:CertificatePath"] = certPath,
                ["Rac:DataProtection:PasswordFile"] = passwordPath
            }).Build();
            File.WriteAllText(passwordPath, password + "\r\n");
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDataProtection().PersistKeysToFileSystem(dir.CreateSubdirectory("keys"));
            RacDataProtection.Configure(services, config);
            using (var provider = services.BuildServiceProvider())
                Assert.NotEmpty(provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("synthetic").Protect("test"));

            File.WriteAllText(passwordPath, "incorrect");
            var wrong = Assert.Throws<InvalidOperationException>(() => RacDataProtection.Configure(new ServiceCollection(), config));
            Assert.DoesNotContain(passwordPath, wrong.Message);
            Assert.DoesNotContain(certPath, wrong.Message);
            Assert.DoesNotContain(password, wrong.Message);
            Assert.Null(wrong.InnerException);
            using (var stream = File.OpenWrite(passwordPath)) stream.SetLength(4097);
            Assert.Contains("size limit", Assert.Throws<InvalidOperationException>(() =>
                RacDataProtection.Configure(new ServiceCollection(), config)).Message);
            File.Delete(passwordPath);
            Assert.DoesNotContain(passwordPath, Assert.Throws<InvalidOperationException>(() =>
                RacDataProtection.Configure(new ServiceCollection(), config)).Message);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Expired_certificate_is_rejected_even_when_load_succeeds()
    {
        var dir = Directory.CreateTempSubdirectory("rac-dp-expired-");
        try
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=RAC synthetic expired", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(-1));
            var path = Path.Combine(dir.FullName, "expired.pfx");
            File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx));
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["Rac:DataProtection:RequireEncryption"] = "true",
                ["Rac:DataProtection:CertificatePath"] = path
            }).Build();
            Assert.Contains("invalid", Assert.Throws<InvalidOperationException>(() =>
                RacDataProtection.Configure(new ServiceCollection(), config)).Message);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Fresh_encrypted_ring_invalidates_old_session_and_preserves_rollback()
    {
        var dir = Directory.CreateTempSubdirectory("rac-dp-migration-");
        try
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=RAC synthetic migration", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
            var path = Path.Combine(dir.FullName, "synthetic.pfx");
            File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx));
            var oldRing = dir.CreateSubdirectory("old");
            var newRing = dir.CreateSubdirectory("new");
            ServiceProvider Build(DirectoryInfo ring, bool encrypt)
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddDataProtection().PersistKeysToFileSystem(ring).SetApplicationName("RAC migration test");
                if (encrypt)
                {
                    var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
                    {
                        ["Rac:DataProtection:RequireEncryption"] = "true",
                        ["Rac:DataProtection:CertificatePath"] = path
                    }).Build();
                    RacDataProtection.Configure(services, config);
                }
                return services.BuildServiceProvider();
            }
            string oldSession;
            using (var legacy = Build(oldRing, false))
                oldSession = legacy.GetRequiredService<IDataProtectionProvider>().CreateProtector("session").Protect("old session");
            var oldFile = Assert.Single(oldRing.GetFiles("key-*.xml"));
            var originalHash = SHA256.HashData(File.ReadAllBytes(oldFile.FullName));
            Assert.DoesNotContain("encryptedSecret", File.ReadAllText(oldFile.FullName));
            using (var overlay = Build(oldRing, true))
                Assert.Equal("old session", overlay.GetRequiredService<IDataProtectionProvider>().CreateProtector("session").Unprotect(oldSession));
            Assert.Equal(originalHash, SHA256.HashData(File.ReadAllBytes(oldFile.FullName)));
            string newSession;
            using (var fresh = Build(newRing, true))
            {
                var protector = fresh.GetRequiredService<IDataProtectionProvider>().CreateProtector("session");
                newSession = protector.Protect("new session");
                Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(oldSession));
            }
            Assert.All(newRing.GetFiles("key-*.xml"), file => Assert.Contains("encryptedSecret", File.ReadAllText(file.FullName)));
            using (var restarted = Build(newRing, true))
                Assert.Equal("new session", restarted.GetRequiredService<IDataProtectionProvider>().CreateProtector("session").Unprotect(newSession));
            using (var rollback = Build(oldRing, false))
            {
                var protector = rollback.GetRequiredService<IDataProtectionProvider>().CreateProtector("session");
                Assert.Equal("old session", protector.Unprotect(oldSession));
                Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(newSession));
            }
            Assert.Equal(originalHash, SHA256.HashData(File.ReadAllBytes(oldFile.FullName)));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Encrypted_keys_survive_provider_restart()
    {
        var dir = Directory.CreateTempSubdirectory("rac-dp-test-");
        try
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=RAC synthetic test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
            var path = Path.Combine(dir.FullName, "synthetic.pfx");
            File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx));
            var keys = dir.CreateSubdirectory("keys");
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["Rac:DataProtection:RequireEncryption"] = "true", ["Rac:DataProtection:CertificatePath"] = path }).Build();
            ServiceProvider Build()
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddDataProtection().PersistKeysToFileSystem(keys).SetApplicationName("RAC synthetic test");
                RacDataProtection.Configure(services, config);
                return services.BuildServiceProvider();
            }
            string protectedValue;
            using (var first = Build()) protectedValue = first.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Protect("synthetic session");
            var xml = File.ReadAllText(Assert.Single(keys.GetFiles("key-*.xml")).FullName);
            Assert.Contains("encryptedSecret", xml);
            using (var second = Build()) Assert.Equal("synthetic session", second.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Unprotect(protectedValue));
        }
        finally { dir.Delete(true); }
    }
}