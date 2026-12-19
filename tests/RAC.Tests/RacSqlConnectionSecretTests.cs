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
