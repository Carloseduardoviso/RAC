using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Tests;

/// <summary>Offline candidate inventory receipt; never starts the API or connects to SQL.</summary>
public sealed class RacCandidateSchemaInventoryTests
{
    private const string Schema62Hash = "8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0";
    private const string Schema63Hash = "E6EB30D2839708C16A1A4D3BD3B65E2B4B2449ECDA9605174A4CD2A15B2D866B";
    private const string NewMigration = "20261227000000_OrganizationDemandEvaluationEvidence";

    [Fact]
    public void CandidateAssemblyHasExactPinnedInventoryWithoutConnecting()
    {
        // Metadata only: no reachable SQL endpoint and no real credentials.
        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer("Server=127.0.0.1,1;Database=RAC_OfflineInventory;Integrated Security=true;Connect Timeout=1")
            .Options;
        using var db = new RacDbContext(options);
        Assert.Equal(ConnectionState.Closed, db.Database.GetDbConnection().State);
        var ids = db.Database.GetMigrations().ToArray();
        Assert.Equal(ConnectionState.Closed, db.Database.GetDbConnection().State);
        Assert.Equal(63, ids.Length);
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(ids.OrderBy(id => id, StringComparer.Ordinal).ToArray(), ids);
        Assert.Equal(NewMigration, ids[^1]);
        Assert.Equal(Schema62Hash, Digest(ids[..62]));
        Assert.Equal(Schema63Hash, Digest(ids));
    }

    private static string Digest(IEnumerable<string> ids) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", ids))));
}
