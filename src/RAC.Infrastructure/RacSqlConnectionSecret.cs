namespace RAC.Infrastructure;

public static class RacSqlConnectionSecret
{
    public const int MaxFileBytes = 65_536;

    public static string? Read() => Read(Environment.GetEnvironmentVariable);

    // Keep precedence deterministic and allow tests without changing process credentials.
    public static string? Read(Func<string, string?> readVariable)
    {
        ArgumentNullException.ThrowIfNull(readVariable);
        var path = readVariable("RAC_SQLSERVER_CONNECTION_FILE");
        if (path is null)
            return readVariable("RAC_SQLSERVER_CONNECTION");
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException("SQL secret file path is empty.");

        string value;
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxFileBytes)
                throw new InvalidOperationException("SQL secret file exceeds the size limit.");
            // Read at most the allowed bytes; also detect concurrent growth.
            var bytes = new byte[(int)stream.Length];
            try
            {
                stream.ReadExactly(bytes);
                if (stream.ReadByte() != -1)
                    throw new InvalidOperationException("SQL secret file changed while reading.");
                using var reader = new StreamReader(new MemoryStream(bytes), detectEncodingFromByteOrderMarks: true);
                value = reader.ReadToEnd().Trim();
            }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            // Do not include a configured path or any secret bytes in diagnostic messages.
            throw new InvalidOperationException("SQL secret file could not be read.");
        }

        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException("SQL secret file is empty.");
        return value;
    }
}
