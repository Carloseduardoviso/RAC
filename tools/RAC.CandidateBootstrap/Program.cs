using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RAC.CandidateBootstrap;
using RAC.Infrastructure;

const string secretRoot = "/run/rac-candidate/";
try
{
    if (!OperatingSystem.IsLinux() || !File.Exists("/.dockerenv") || args.Length != 2
        || args[0] is not ("seed" or "verify")) throw new InvalidOperationException();
    var scope = CandidateScope.Parse(args[1]);
    if (!string.Equals(ReadScoped("run-id"), scope.Run, StringComparison.Ordinal))
        throw new InvalidOperationException();
    var ownerPassword = ReadScoped("owner-password");
    CandidateScope.DemandSecret(ownerPassword);
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
    if (args[0] == "seed")
    {
        await SeedAsync(scope, ReadScoped("bootstrap-password"), ownerPassword, timeout.Token);
        Console.WriteLine("RAC_CANDIDATE_SEED_OK");
    }
    else
    {
        await VerifyHttpAsync(scope, ownerPassword, timeout.Token);
        Console.WriteLine("RAC_CANDIDATE_HTTP_OK");
    }
    return 0;
}
catch (SqlException error)
{
    Console.Error.WriteLine("RAC_CANDIDATE_SQL_REJECTED_" + error.Number);
    return 1;
}
catch (Exception)
{
    // Fixed diagnostic only: never print connection, username, password, cookie or raw response.
    Console.Error.WriteLine("RAC_CANDIDATE_BOOTSTRAP_REJECTED");
    return 1;
}

string ReadScoped(string leaf)
{
    var path = secretRoot + leaf;
    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        throw new InvalidOperationException();
    using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    if (stream.Length is < 1 or > 128) throw new InvalidOperationException();
    var bytes = new byte[(int)stream.Length];
    try
    {
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new InvalidOperationException();
        return new UTF8Encoding(false, true).GetString(bytes);
    }
    finally { CryptographicOperations.ZeroMemory(bytes); }
}

static async Task SeedAsync(CandidateScope scope, string bootstrapPassword, string ownerPassword,
    CancellationToken ct)
{
    // Validate all synthetic inputs and build the seed before opening a connection.
    var seed = scope.BuildSeed(bootstrapPassword, ownerPassword);
    await using var sql = new SqlConnection(scope.MigrationConnectionString(bootstrapPassword));
    var options = new DbContextOptionsBuilder<RacDbContext>()
        .UseSqlServer(sql, config => config.CommandTimeout(120)).Options;
    await using var db = new RacDbContext(options);
    CandidateScope.DemandInventory(db.Database.GetMigrations().ToArray());
    await sql.OpenAsync(ct);
    var first = await ReadBoundaryAsync(sql, scope, null, ct);
    scope.DemandFreshDatabase(first.Database, first.Marker, first.Objects);
    await using (var command = sql.CreateCommand())
    {
        command.CommandTimeout = 10;
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource=N'RAC_CANDIDATE_BOOTSTRAP',
                @LockMode='Exclusive', @LockOwner='Session', @LockTimeout=0;
            SELECT @result;
            """;
        if (await command.ExecuteScalarAsync(ct) is not int result || result < 0)
            throw new InvalidOperationException();
    }
    var locked = await ReadBoundaryAsync(sql, scope, null, ct);
    scope.DemandFreshDatabase(locked.Database, locked.Marker, locked.Objects);
    Console.WriteLine("RAC_CANDIDATE_FRESH_TARGET_OK");
    // The SQL login is scoped to this fresh GUID database; no arbitrary connection argument.
    await db.Database.MigrateAsync(ct);
    CandidateScope.DemandInventory((await db.Database.GetAppliedMigrationsAsync(ct)).ToArray());
    Console.WriteLine("RAC_CANDIDATE_MIGRATIONS_62_OK");
    await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
    var boundary = await ReadBoundaryAsync(sql, scope, transaction.GetDbTransaction(), ct);
    long[] counts =
    [
        await db.Users.LongCountAsync(ct), await db.SimulationCheckpoints.LongCountAsync(ct),
        await db.RiskLocks.LongCountAsync(ct), await db.PaperAccounts.LongCountAsync(ct),
        await db.Orders.LongCountAsync(ct), await db.Positions.LongCountAsync(ct),
        await db.TestnetOrders.LongCountAsync(ct), await db.PaperFills.LongCountAsync(ct),
        await db.PaperPositions.LongCountAsync(ct)
    ];
    scope.DemandEmptySeedTarget(boundary.Database, boundary.Marker, counts);
    db.Users.Add(seed.Owner);
    db.SimulationCheckpoints.Add(seed.Checkpoint);
    db.RiskLocks.Add(seed.Lock);
    db.PaperAccounts.Add(seed.Paper);
    db.AuditEvents.Add(seed.Audit);
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
}

static async Task<(string Database, string? Marker, long Objects)> ReadBoundaryAsync(
    SqlConnection sql, CandidateScope scope, DbTransaction? transaction, CancellationToken ct)
{
    await using var command = sql.CreateCommand();
    command.Transaction = (SqlTransaction?)transaction;
    command.CommandTimeout = 10;
    command.CommandText = """
        SELECT DB_NAME(),
          (SELECT CONVERT(nvarchar(128),value) FROM sys.extended_properties
           WHERE class=0 AND name=N'RAC_Candidate_RunId'),
          (SELECT COUNT_BIG(*) FROM sys.objects WHERE is_ms_shipped=0),
          ORIGINAL_LOGIN(), IS_SRVROLEMEMBER('sysadmin'), IS_ROLEMEMBER('db_owner');
        """;
    await using var reader = await command.ExecuteReaderAsync(ct);
    if (!await reader.ReadAsync(ct) || reader.IsDBNull(3) || reader.IsDBNull(4) || reader.IsDBNull(5)
        || reader.GetString(3) != scope.BootstrapLogin || reader.GetInt32(4) != 0 || reader.GetInt32(5) != 1)
        throw new InvalidOperationException();
    var result = (reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetInt64(2));
    scope.DemandOwnedDatabase(result.Item1, result.Item2);
    return result;
}

static async Task VerifyHttpAsync(CandidateScope scope, string ownerPassword, CancellationToken ct)
{
    // Internal network only, no arbitrary endpoint, no proxy or redirect, no external source.
    using var client = new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false
    }) { Timeout = TimeSpan.FromSeconds(10) };
    var api = new Uri("http://" + scope.ApiAlias + ":8080/");
    var web = new Uri("http://" + scope.WebAlias + ":8080/");
    foreach (var endpoint in new[] { api, web })
    {
        var healthy = false;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using var response = await client.GetAsync(new Uri(endpoint, "api/health"), ct);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    using var body = await ReadJsonAsync(response, ct);
                    var root = body.RootElement;
                    if (root.GetProperty("status").GetString() != "ok" ||
                        root.GetProperty("environment").GetString() != "SIMULACAO_LOCAL" ||
                        root.GetProperty("realOrdersEnabled").ValueKind != JsonValueKind.False ||
                        root.GetProperty("testnetOrderEnabled").ValueKind != JsonValueKind.False)
                        throw new InvalidOperationException();
                    healthy = true;
                    break;
                }
            }
            catch (HttpRequestException) { }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
        if (!healthy) throw new InvalidOperationException();
        using var anonymous = await client.GetAsync(new Uri(endpoint, "api/auth/me"), ct);
        DemandStatus(anonymous, HttpStatusCode.Unauthorized);
    }
    Console.WriteLine("RAC_CANDIDATE_API_WEB_HEALTH_ANON_OK");
    Console.WriteLine("RAC_CANDIDATE_AUTH_CSRF_MISSING_BEGIN");
    using (var missing = await SendAuthAsync(client, "login", scope, ownerPassword, false, null, ct))
        DemandStatus(missing, HttpStatusCode.Forbidden, "CSRF_MISSING");
    Console.WriteLine("RAC_CANDIDATE_AUTH_LOGIN_BEGIN");
    using var login = await SendAuthAsync(client, "login", scope, ownerPassword, true, null, ct);
    DemandStatus(login, HttpStatusCode.OK, "LOGIN");
    if (!login.Headers.TryGetValues("Set-Cookie", out var values))
    {
        Console.WriteLine("RAC_CANDIDATE_AUTH_COOKIE_COUNT_0");
        throw new InvalidOperationException();
    }
    var sessions = values.Where(v => v.StartsWith("RAC.Session=", StringComparison.Ordinal)).ToArray();
    Console.WriteLine("RAC_CANDIDATE_AUTH_COOKIE_COUNT_" + sessions.Length);
    if (sessions.Length != 1) throw new InvalidOperationException();
    var parts = sessions[0].Split(';', StringSplitOptions.TrimEntries);
    bool nonempty = parts[0].Length > "RAC.Session=".Length;
    bool secure = parts.Contains("secure", StringComparer.OrdinalIgnoreCase);
    bool httpOnly = parts.Contains("httponly", StringComparer.OrdinalIgnoreCase);
    bool strict = parts.Contains("samesite=strict", StringComparer.OrdinalIgnoreCase);
    Console.WriteLine($"RAC_CANDIDATE_AUTH_COOKIE_NONEMPTY_{(nonempty ? 1 : 0)}_SECURE_{(secure ? 1 : 0)}_HTTPONLY_{(httpOnly ? 1 : 0)}_STRICT_{(strict ? 1 : 0)}");
    if (!nonempty || !secure || !httpOnly || !strict) throw new InvalidOperationException();
    var cookie = parts[0]; // Never log or persist; manually forwards inside this internal HTTP test.
    foreach (var endpoint in new[] { api, web })
    {
        var destination = endpoint == api ? "API" : "WEB";
        Console.WriteLine("RAC_CANDIDATE_AUTH_CURRENT_" + destination + "_BEGIN");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(endpoint, "api/auth/me"));
        request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request, ct);
        DemandStatus(response, HttpStatusCode.OK, "CURRENT_" + destination);
        using var data = await ReadJsonAsync(response, ct);
        bool identityMatches = data.RootElement.GetProperty("userName").GetString() == scope.OwnerName
            && data.RootElement.GetProperty("role").GetString() == "Administrator";
        Console.WriteLine("RAC_CANDIDATE_AUTH_CURRENT_" + destination + "_IDENTITY_" + (identityMatches ? "1" : "0"));
        if (!identityMatches) throw new InvalidOperationException();
    }
    Console.WriteLine("RAC_CANDIDATE_AUTH_LOGOUT_BEGIN");
    using (var logout = await SendAuthAsync(client, "logout", scope, ownerPassword, true, cookie, ct))
        DemandStatus(logout, HttpStatusCode.OK, "LOGOUT");
    foreach (var endpoint in new[] { api, web })
    {
        var destination = endpoint == api ? "API" : "WEB";
        Console.WriteLine("RAC_CANDIDATE_AUTH_REVOKED_" + destination + "_BEGIN");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(endpoint, "api/auth/me"));
        request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request, ct);
        DemandStatus(response, HttpStatusCode.Unauthorized, "REVOKED_" + destination);
    }
    Console.WriteLine("RAC_CANDIDATE_AUTH_CSRF_COOKIE_REVOCATION_OK");
}

static async Task<HttpResponseMessage> SendAuthAsync(HttpClient client, string action,
    CandidateScope scope, string ownerPassword, bool csrf, string? cookie, CancellationToken ct)
{
    using var request = CandidateAuthRequest.Create(scope, action, ownerPassword, csrf, cookie);
    return await client.SendAsync(request, ct);
}

static void DemandStatus(HttpResponseMessage response, HttpStatusCode expected, string? phase = null)
{
    if (phase is not null)
        Console.WriteLine("RAC_CANDIDATE_AUTH_" + phase + "_STATUS_" + (int)response.StatusCode);
    if (response.StatusCode != expected) throw new InvalidOperationException();
}
static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct)
{
    await using var stream = await response.Content.ReadAsStreamAsync(ct);
    var buffer = new byte[16385];
    int total = 0;
    while (total < buffer.Length)
    {
        var read = await stream.ReadAsync(buffer.AsMemory(total), ct);
        if (read == 0) break;
        total += read;
    }
    if (total > 16384) throw new InvalidOperationException();
    return JsonDocument.Parse(buffer.AsMemory(0, total));
}