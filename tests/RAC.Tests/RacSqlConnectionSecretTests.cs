using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacSqlConnectionSecretTests
{
    private static Func<string, string?> Variables(string? path, string? fallback) =>
        name => name switch
        {
            "RAC_SQLSERVER_CONNECTION_FILE" => path,
            "RAC_SQLSERVER_CONNECTION" => fallback,
            _ => null
        };

    [Fact]
    public void Protected_runtime_requires_file_even_when_environment_fallback_exists()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RacSqlConnectionSecret.ReadProtectedRuntime(Variables(null, "synthetic-env")));
        Assert.Contains("requires a secret file", error.Message);
        Assert.DoesNotContain("synthetic-env", error.Message);
    }

    [Theory]
    [InlineData("User ID=sa;Password=synthetic;Encrypt=True;TrustServerCertificate=False", "dedicated SQL identity")]
    [InlineData("User ID=SA;Password=synthetic;Encrypt=True", "dedicated SQL identity")]
    [InlineData("Integrated Security=True;Encrypt=True", "dedicated SQL identity")]
    [InlineData("User ID=rac_app;Encrypt=True", "dedicated SQL identity")]
    [InlineData("User ID=rac_app;Password=synthetic;Encrypt=False", "validated TLS")]
    [InlineData("User ID=rac_app;Password=synthetic;Encrypt=True;TrustServerCertificate=True", "validated TLS")]
    [InlineData("User ID=rac_app;Password=synthetic;Encrypt=True;Persist Security Info=True", "persist security information")]
    [InlineData("invalid-key=synthetic", "connection is invalid")]
    public void Protected_runtime_rejects_insecure_or_malformed_connection(string connection, string expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "Server=localhost;Database=RAC_Isolated;" + connection);
            var error = Assert.Throws<InvalidOperationException>(() =>
                RacSqlConnectionSecret.ReadProtectedRuntime(Variables(path, "synthetic-env")));
            Assert.Contains(expected, error.Message);
            Assert.DoesNotContain("synthetic", error.Message);
            Assert.DoesNotContain(path, error.Message);
            Assert.Null(error.InnerException);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("True")]
    [InlineData("Strict")]
    public void Protected_runtime_accepts_dedicated_identity_with_validated_tls_configuration(string encryption)
    {
        var path = Path.GetTempFileName();
        try
        {
            var connection = $"Server=localhost;Database=RAC_Isolated;User ID=rac_app;Password=synthetic;Encrypt={encryption};TrustServerCertificate=False";
            File.WriteAllText(path, connection);
            Assert.Equal(connection, RacSqlConnectionSecret.ReadProtectedRuntime(Variables(path, "synthetic-env")));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Environment_fallback_is_used_only_when_file_is_not_configured()
    {
        Assert.Equal("synthetic-env", RacSqlConnectionSecret.Read(Variables(null, "synthetic-env")));
        Assert.Null(RacSqlConnectionSecret.Read(Variables(null, null)));
        Assert.Throws<InvalidOperationException>(() => RacSqlConnectionSecret.Read(Variables(" ", "synthetic-env")));
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, " synthetic-file\r\n");
            Assert.Equal("synthetic-file", RacSqlConnectionSecret.Read(Variables(path, "synthetic-env")));
            File.WriteAllText(path, "  ");
            Assert.Throws<InvalidOperationException>(() => RacSqlConnectionSecret.Read(Variables(path, "synthetic-env")));
        }
        finally { File.Delete(path); }
        var error = Assert.Throws<InvalidOperationException>(() =>
            RacSqlConnectionSecret.Read(Variables(path, "synthetic-env")));
        Assert.DoesNotContain(path, error.Message);
        Assert.DoesNotContain("synthetic-env", error.Message);
    }

    [Fact]
    public void Oversized_file_fails_closed_and_does_not_fall_back()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var file = File.OpenWrite(path)) file.SetLength(RacSqlConnectionSecret.MaxFileBytes + 1L);
            var error = Assert.Throws<InvalidOperationException>(() =>
                RacSqlConnectionSecret.Read(Variables(path, "synthetic-env")));
            Assert.Contains("size limit", error.Message);
            Assert.DoesNotContain("synthetic-env", error.Message);
        }
        finally { File.Delete(path); }
    }
}
