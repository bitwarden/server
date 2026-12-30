#nullable enable
using AutoMapper;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.KeyManagement.Repositories;
using Bit.Core.Repositories;
using Bit.Infrastructure.EntityFramework.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace Bit.Infrastructure.EntityFramework.KeyManagement.Repositories;

public class UserAsymmetricKeysRepository : BaseEntityFrameworkRepository, IUserAsymmetricKeysRepository
{
    public UserAsymmetricKeysRepository(IServiceScopeFactory serviceScopeFactory, IMapper mapper) : base(
        serviceScopeFactory,
        mapper)
    {
    }

    public DatabaseTransactionAction RegenerateUserAsymmetricKeys(UserAsymmetricKeys userAsymmetricKeys)
    {
        return async (connection, transaction) =>
        {
            await using var scope = ServiceScopeFactory.CreateAsyncScope();
            var dbContext = GetTransactionalDatabaseContext(scope, connection, transaction);

            var entity = await dbContext.Users.FindAsync(userAsymmetricKeys.UserId);
            if (entity != null)
            {
                var utcNow = DateTime.UtcNow;
                entity.PublicKey = userAsymmetricKeys.PublicKey;
                entity.PrivateKey = userAsymmetricKeys.UserKeyEncryptedPrivateKey;
                entity.RevisionDate = utcNow;
                entity.AccountRevisionDate = utcNow;
                await dbContext.SaveChangesAsync();
            }
        };
    }
}
