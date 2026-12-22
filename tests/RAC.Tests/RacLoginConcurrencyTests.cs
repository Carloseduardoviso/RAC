using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacLoginConcurrencyTests
{
    [Fact]
    public async Task Five_concurrent_failures_lock_the_account()
    {
        if (!OperatingSystem.IsWindows()) return;

        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_LOGIN_TEST_" +
                Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True")
            .Options;
        try
        {
            await using (var setup = new RacDbContext(options))
            {
                await setup.Database.MigrateAsync();
                setup.Users.Add(new RacUser
                {
                    UserName = "test", NormalizedUserName = "TEST",
                    PasswordHash = "synthetic-hash", Role = RacRoles.Viewer
                });
                await setup.SaveChangesAsync();
            }

            using var barrier = new Barrier(5);
            var hasher = new ConcurrentFailureHasher(barrier);
            var factory = new TestFactory(options);
            var login = typeof(RacAuthentication).GetMethod("LoginAsync",
                BindingFlags.NonPublic | BindingFlags.Static)!;
            var attempts = Enumerable.Range(0, 5).Select(_ => Task.Run(async () =>
            {
                var task = (Task<IResult>)login.Invoke(null,
                    [new RacLoginRequest("test", "invalid"), new DefaultHttpContext(), factory,
                    hasher, CancellationToken.None])!;
                var result = Assert.IsAssignableFrom<IStatusCodeHttpResult>(await task);
                Assert.Equal(StatusCodes.Status401Unauthorized, result.StatusCode);
            }));
            await Task.WhenAll(attempts);
            await using var inspect = new RacDbContext(options);
            var user = await inspect.Users.SingleAsync();
            Assert.True(user.LockedUntilUtc > DateTimeOffset.UtcNow);
            Assert.Equal(0, user.FailedLogins);
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private sealed class TestFactory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }

    private sealed class ConcurrentFailureHasher(Barrier barrier) : IPasswordHasher<RacUser>
    {
        public string HashPassword(RacUser user, string password) => throw new NotSupportedException();
        public PasswordVerificationResult VerifyHashedPassword(RacUser user, string hashedPassword, string providedPassword)
        {
            if (!barrier.SignalAndWait(TimeSpan.FromSeconds(30)))
                throw new TimeoutException("Concurrent verification did not reach the barrier.");
            return PasswordVerificationResult.Failed;
        }
    }
}