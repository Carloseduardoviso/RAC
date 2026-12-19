using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RAC.Api.Security;

public static class RacDataProtection
{
    private const int MaxPasswordBytes = 4096;

    public static void Configure(IServiceCollection services, IConfiguration configuration)
    {
        var path = configuration["Rac:DataProtection:CertificatePath"];
        var required = configuration.GetValue<bool>("Rac:DataProtection:RequireEncryption");
        if (string.IsNullOrWhiteSpace(path))
        {
            if (required) throw new InvalidOperationException("Data protection certificate is required.");
            return;
        }
        var passwordPath = configuration["Rac:DataProtection:PasswordFile"];
        X509Certificate2 certificate;
        try
        {
            var password = string.IsNullOrWhiteSpace(passwordPath) ? null : ReadPassword(passwordPath);
            certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password,
                X509KeyStorageFlags.EphemeralKeySet);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            CryptographicException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            throw new InvalidOperationException("Data protection certificate or password file could not be loaded.");
        }

        var now = DateTime.UtcNow;
        if (!certificate.HasPrivateKey || certificate.NotBefore.ToUniversalTime() > now ||
            certificate.NotAfter.ToUniversalTime() <= now)
        {
            certificate.Dispose();
            throw new InvalidOperationException("Data protection certificate is invalid.");
        }

        try { services.AddDataProtection().ProtectKeysWithCertificate(certificate); }
        catch { certificate.Dispose(); throw; }
    }

    private static string ReadPassword(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxPasswordBytes)
            throw new InvalidOperationException("Data protection password file exceeds the size limit.");
        var bytes = new byte[(int)stream.Length];
        try
        {
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1)
                throw new InvalidOperationException("Data protection password file changed while reading.");
            using var reader = new StreamReader(new MemoryStream(bytes), detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd().TrimEnd('\r', '\n');
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}
