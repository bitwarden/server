using Bit.Infrastructure.EntityFramework.Pam.Repositories;
using Bit.Infrastructure.EntityFramework.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Pam;

public class PamWriteTransactionTests
{
    [Fact]
    public async Task LockAsync_AfterARowClaim_Throws()
    {
        // SQLite takes no named lock, so an in-memory database is sufficient. The order check is the same on all
        // databases.
        var services = new ServiceCollection();
        services.AddDataProtection();
        services.AddDbContext<DatabaseContext>(options => options.UseSqlite("Data Source=:memory:"));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var cipherId = Guid.NewGuid();

        await using var transaction =
            await PamWriteTransaction.BeginAsync(scope.ServiceProvider.GetRequiredService<DatabaseContext>());
        await transaction.LockAsync(PamLockKey.Access(Guid.NewGuid(), cipherId));
        await transaction.ClaimAsync(_ => Task.CompletedTask);

        // Without the claim, this lock is in the correct order.
        await Assert.ThrowsAsync<InvalidOperationException>(() => transaction.LockAsync(PamLockKey.Cipher(cipherId)));
    }
}
