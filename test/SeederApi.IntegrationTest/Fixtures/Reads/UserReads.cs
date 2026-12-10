using Bit.Infrastructure.EntityFramework.Auth.Models;
using Bit.Infrastructure.EntityFramework.Models;
using Microsoft.EntityFrameworkCore;

namespace Bit.SeederApi.IntegrationTest.Fixtures.Reads;

/// <summary>
/// Reads the rows the SeederApi host stored for users, their auth requests, SSO links and personal ciphers.
/// </summary>
internal sealed class UserReads(SeededDataSource dataSource)
{
    internal Task<User> GetUserAsync(Guid userId) =>
        dataSource.QueryAsync(db => db.Users.SingleAsync(u => u.Id == userId));

    internal Task<User> GetUserWithoutTrackingAsync(Guid userId) =>
        dataSource.QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == userId));

    internal Task<string> GetUserEmailAsync(Guid userId) =>
        dataSource.QueryAsync(db => db.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleAsync());

    internal Task<bool> UserExistsAsync(Guid userId) =>
        dataSource.QueryAsync(db => db.Users.AnyAsync(u => u.Id == userId));

    internal Task<bool> EitherUserExistsAsync(Guid userId, Guid otherUserId) =>
        dataSource.QueryAsync(db => db.Users.AnyAsync(u => u.Id == userId || u.Id == otherUserId));

    internal Task<AuthRequest> GetAuthRequestAsync(Guid authRequestId) =>
        dataSource.QueryAsync(db => db.AuthRequests.SingleAsync(ar => ar.Id == authRequestId));

    internal Task<bool> AuthRequestExistsForUserAsync(Guid userId) =>
        dataSource.QueryAsync(db => db.AuthRequests.AnyAsync(ar => ar.UserId == userId));

    internal Task<bool> SsoUserLinkExistsAsync(Guid userId, Guid organizationId) =>
        dataSource.QueryAsync(db => db.SsoUsers.AnyAsync(su => su.UserId == userId && su.OrganizationId == organizationId));

    internal Task<SsoUser> GetSsoUserAsync(Guid organizationId, Guid userId) =>
        dataSource.QueryAsync(db => db.SsoUsers.SingleAsync(su => su.OrganizationId == organizationId && su.UserId == userId));

    internal Task<bool> UserCipherExistsAsync(Guid cipherId, Guid userId) =>
        dataSource.QueryAsync(db => db.Ciphers.AnyAsync(c => c.Id == cipherId && c.UserId == userId));
}
