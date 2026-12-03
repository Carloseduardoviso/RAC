using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography.X509Certificates;

namespace RAC.Api.Security;

public static class RacDataProtection
{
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
        var password = string.IsNullOrWhiteSpace(passwordPath) ? null : File.ReadAllText(passwordPath).TrimEnd('\r', '\n');
        var certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password, X509KeyStorageFlags.EphemeralKeySet);
        if (!certificate.HasPrivateKey || certificate.NotBefore.ToUniversalTime() > DateTime.UtcNow || certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
        {
            certificate.Dispose();
            throw new InvalidOperationException("Data protection certificate is invalid.");
        }
        services.AddDataProtection().ProtectKeysWithCertificate(certificate);
    }
}