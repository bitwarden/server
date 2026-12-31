// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using System.Data.Common;
using AutoMapper;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.OrganizationUsers;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers.Models;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data;
using Bit.Core.Models.Data.Organizations.OrganizationUsers;
using Bit.Core.Repositories;
using Bit.Infrastructure.EntityFramework.AdminConsole.Models;
using Bit.Infrastructure.EntityFramework.Models;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Infrastructure.EntityFramework.Repositories.Queries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bit.Infrastructure.EntityFramework.AdminConsole.Repositories;

public class OrganizationUserRepository : Repository<Core.Entities.OrganizationUser, OrganizationUser, Guid>, IOrganizationUserRepository
{
    private const int MaxConsecutiveInviteReminderClaimMisses = 3;
    private const int MaxInviteReminders = 3;

    public OrganizationUserRepository(IServiceScopeFactory serviceScopeFactory, IMapper mapper)
        : base(serviceScopeFactory, mapper, (DatabaseContext context) => context.OrganizationUsers)
    { }

    public async Task<Guid> CreateAsync(Core.Entities.OrganizationUser obj, IEnumerable<CollectionAccessSelection> collections)
    {
        var organizationUser = await base.CreateAsync(obj);
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var availableCollections = await (
                from c in dbContext.Collections
                where c.OrganizationId == organizationUser.OrganizationId
                select c).ToListAsync();
            var filteredCollections = collections.Where(c => availableCollections.Any(a => c.Id == a.Id));
            var collectionUsers = filteredCollections.Select(y => new CollectionUser
            {
                CollectionId = y.Id,
                OrganizationUserId = organizationUser.Id,
                ReadOnly = y.ReadOnly,
                HidePasswords = y.HidePasswords,
                Manage = y.Manage
            });
            await dbContext.CollectionUsers.AddRangeAsync(collectionUsers);
            // Bump RevisionDate on all affected collections
            var filteredCollectionIds = filteredCollections.Select(fc => fc.Id).ToHashSet();
            foreach (var c in availableCollections.Where(a => filteredCollectionIds.Contains(a.Id)))
            {
                c.RevisionDate = organizationUser.RevisionDate;
            }
            await dbContext.SaveChangesAsync();
        }

        return organizationUser.Id;
    }

    public async Task<ICollection<Guid>> CreateManyAsync(IEnumerable<Core.Entities.OrganizationUser> organizationUsers)
    {
        organizationUsers = organizationUsers.ToList();
        if (!organizationUsers.Any())
        {
            return new List<Guid>();
        }

        foreach (var organizationUser in organizationUsers)
        {
            organizationUser.SetNewId();
        }

        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var entities = Mapper.Map<List<OrganizationUser>>(organizationUsers);
            await dbContext.AddRangeAsync(entities);
            await dbContext.SaveChangesAsync();
        }

        return organizationUsers.Select(u => u.Id).ToList();
    }

    public override async Task DeleteAsync(Core.Entities.OrganizationUser organizationUser)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var orgUser = await dbContext.OrganizationUsers
                .Where(ou => ou.Id == organizationUser.Id)
                .Select(ou => new
                {
                    ou.Id,
                    ou.UserId,
                    OrgEmail = ou.Email,
                    UserEmail = ou.User.Email
                })
                .FirstOrDefaultAsync();

            if (orgUser == null)
            {
                throw new NotFoundException("User not found.");
            }

            var email = !string.IsNullOrEmpty(orgUser.OrgEmail)
                ? orgUser.OrgEmail
                : orgUser.UserEmail;
            var organizationId = organizationUser?.OrganizationId;
            var userId = orgUser?.UserId;
            var utcNow = DateTime.UtcNow;

            using var transaction = await dbContext.Database.BeginTransactionAsync();

            try
            {
                await dbContext.Collections
                    .Where(c => c.Type == CollectionType.DefaultUserCollection
                             && c.CollectionUsers.Any(cu => cu.OrganizationUserId == organizationUser.Id))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.Type, CollectionType.SharedCollection)
                        .SetProperty(c => c.RevisionDate, utcNow)
                        .SetProperty(c => c.DefaultUserCollectionEmail,
                            c => c.DefaultUserCollectionEmail == null ? email : c.DefaultUserCollectionEmail));

                await dbContext.CollectionUsers
                    .Where(cu => cu.OrganizationUserId == organizationUser.Id)
                    .ExecuteDeleteAsync();

                await dbContext.GroupUsers
                    .Where(gu => gu.OrganizationUserId == organizationUser.Id)
                    .ExecuteDeleteAsync();

                await dbContext.SsoUsers
                    .Where(su => su.UserId == userId && su.OrganizationId == organizationId)
                    .ExecuteDeleteAsync();

                await dbContext.UserProjectAccessPolicy
                    .Where(ap => ap.OrganizationUserId == organizationUser.Id)
                    .ExecuteDeleteAsync();

                await dbContext.UserServiceAccountAccessPolicy
                    .Where(ap => ap.OrganizationUserId == organizationUser.Id)
                    .ExecuteDeleteAsync();

                await dbContext.UserSecretAccessPolicy
                    .Where(ap => ap.OrganizationUserId == organizationUser.Id)
                    .ExecuteDeleteAsync();

                await dbContext.OrganizationSponsorships
                    .Where(os => os.SponsoringOrganizationUserId == organizationUser.Id)
                    .ExecuteDeleteAsync();

                await dbContext.Users
                    .Where(u => u.Id == orgUser.UserId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(u => u.AccountRevisionDate, utcNow));

                await dbContext.OrganizationUsers
                    .Where(ou => ou.Id == organizationUser.Id)
                    .ExecuteDeleteAsync();

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
    }

    public async Task DeleteManyAsync(IEnumerable<Guid> organizationUserIds)
    {
        var targetOrganizationUserIds = organizationUserIds.ToList();
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        var transaction = await dbContext.Database.BeginTransactionAsync();

        try
        {
            await DeleteManyOrganizationUsersAndRelatedDataAsync(dbContext, targetOrganizationUserIds);

            await dbContext.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<Tuple<Core.Entities.OrganizationUser, ICollection<CollectionAccessSelection>>> GetByIdWithCollectionsAsync(Guid id)
    {
        var organizationUser = await base.GetByIdAsync(id);
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = await (
                from ou in dbContext.OrganizationUsers
                join cu in dbContext.CollectionUsers
                    on ou.Id equals cu.OrganizationUserId
                where ou.Id == id
                select cu).ToListAsync();
            var collections = query.Select(cu => new CollectionAccessSelection
            {
                Id = cu.CollectionId,
                ReadOnly = cu.ReadOnly,
                HidePasswords = cu.HidePasswords,
                Manage = cu.Manage,
            });
            return new Tuple<Core.Entities.OrganizationUser, ICollection<CollectionAccessSelection>>(
                organizationUser, collections.ToList());
        }
    }

    public async Task<Core.Entities.OrganizationUser> GetByOrganizationAsync(Guid organizationId, Guid userId)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var entity = await GetDbSet(dbContext)
                .FirstOrDefaultAsync(e => e.OrganizationId == organizationId && e.UserId == userId);
            return entity;
        }
    }

    public async Task<Core.Entities.OrganizationUser> GetByOrganizationEmailAsync(Guid organizationId, string email)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var entity = await GetDbSet(dbContext)
                .FirstOrDefaultAsync(ou => ou.OrganizationId == organizationId &&
                    !string.IsNullOrWhiteSpace(ou.Email) &&
                    ou.Email == email);
            return entity;
        }
    }

    public async Task<ICollection<Core.Entities.OrganizationUser>> GetManyByOrganizationEmailsAsync(
        Guid organizationId, IEnumerable<string> emails)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var emailList = emails.ToList();

            var organizationUsers = await dbContext.OrganizationUsers
                .Where(w => w.OrganizationId == organizationId && emailList.Contains(w.Email))
                .ToListAsync();

            return Mapper.Map<List<Core.Entities.OrganizationUser>>(organizationUsers);
        }
    }

    public async Task<int> GetCountByFreeOrganizationAdminUserAsync(Guid userId)
    {
        var query = new OrganizationUserReadCountByFreeOrganizationAdminUserQuery(userId);
        return await GetCountFromQuery(query);
    }

    public async Task<int> GetCountByOnlyOwnerAsync(Guid userId)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            return await dbContext.OrganizationUsers
                .Where(organizationUser => organizationUser.Type == OrganizationUserType.Owner && organizationUser.Status == OrganizationUserStatusType.Confirmed)
                .GroupBy(organizationUser => organizationUser.OrganizationId)
                .Where(grouping => grouping.Count() == 1 && grouping.Any(ou => ou.UserId == userId))
                .CountAsync();
        }
    }

    public async Task<int> GetCountByOrganizationAsync(Guid organizationId, string email, bool onlyRegisteredUsers)
    {
        var query = new OrganizationUserReadCountByOrganizationIdEmailQuery(organizationId, email, onlyRegisteredUsers);
        return await GetCountFromQuery(query);
    }

    public async Task<int> GetCountByOrganizationIdAsync(Guid organizationId)
    {
        var query = new OrganizationUserReadCountByOrganizationIdQuery(organizationId);
        return await GetCountFromQuery(query);
    }

    public async Task<OrganizationUserUserDetails> GetDetailsByIdAsync(Guid id)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var view = new OrganizationUserUserDetailsViewQuery();
            var entity = await view.Run(dbContext).FirstOrDefaultAsync(ou => ou.Id == id);
            return entity;
        }
    }

#nullable enable
    public async Task<(OrganizationUserUserDetails? OrganizationUser, ICollection<CollectionAccessSelection> Collections)> GetDetailsByIdWithSharedCollectionsAsync(Guid id)
    {
        var organizationUserUserDetails = await GetDetailsByIdAsync(id);
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = from ou in dbContext.OrganizationUsers
                        join cu in dbContext.CollectionUsers on ou.Id equals cu.OrganizationUserId
                        join c in dbContext.Collections on cu.CollectionId equals c.Id
                        where ou.Id == id && c.Type == CollectionType.SharedCollection
                        select cu;
            var collections = await query.Select(cu => new CollectionAccessSelection
            {
                Id = cu.CollectionId,
                ReadOnly = cu.ReadOnly,
                HidePasswords = cu.HidePasswords,
                Manage = cu.Manage
            }).ToListAsync();
            return (organizationUserUserDetails, collections);
        }
    }
#nullable disable

    public async Task<OrganizationUserOrganizationDetails> GetDetailsByUserAsync(Guid userId, Guid organizationId, OrganizationUserStatusType? status = null)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var view = new OrganizationUserOrganizationDetailsViewQuery();
            var entity = await view.Run(dbContext)
                .FirstOrDefaultAsync(o => o.UserId == userId &&
                    o.OrganizationId == organizationId &&
                    (status == null || o.Status == status));
            return entity;
        }
    }

    public async Task<ICollection<Core.Entities.OrganizationUser>> GetManyAsync(IEnumerable<Guid> Ids)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = from ou in dbContext.OrganizationUsers
                        where Ids.Contains(ou.Id)
                        select ou;
            var data = await query.ToArrayAsync();
            return data;
        }
    }

    public async Task<ICollection<OrganizationUserEmail>> GetManyEmailsByOrganizationIdAsync(
        Guid organizationId, IEnumerable<Guid> ids)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        return await (from ou in dbContext.OrganizationUsers
                      join user in dbContext.Users on ou.UserId equals user.Id into users
                      from user in users.DefaultIfEmpty()
                      where ou.OrganizationId == organizationId && ids.Contains(ou.Id)
                      select new OrganizationUserEmail
                      {
                          Id = ou.Id,
                          Email = ou.Email ?? user.Email
                      }).ToListAsync();
    }

    public async Task<ICollection<Core.Entities.OrganizationUser>> GetManyByManyUsersAsync(IEnumerable<Guid> userIds)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = from ou in dbContext.OrganizationUsers
                        where ou.UserId.HasValue && userIds.Contains(ou.UserId.Value)
                        select ou;
            return Mapper.Map<List<Core.Entities.OrganizationUser>>(await query.ToListAsync());
        }
    }

    public async Task<ICollection<Core.Entities.OrganizationUser>> GetManyByOrganizationAsync(Guid organizationId, OrganizationUserType? type)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = from ou in dbContext.OrganizationUsers
                        where ou.OrganizationId == organizationId &&
                            (type == null || ou.Type == type)
                        select ou;
            return Mapper.Map<List<Core.Entities.OrganizationUser>>(await query.ToListAsync());
        }
    }

    public async Task<ICollection<Core.Entities.OrganizationUser>> GetManyByUserAsync(Guid userId)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = from ou in dbContext.OrganizationUsers
                        where ou.UserId == userId
                        select ou;
            return Mapper.Map<List<Core.Entities.OrganizationUser>>(await query.ToListAsync());
        }
    }

    public async Task<ICollection<OrganizationUserUserDetails>> GetManyDetailsByOrganizationAsync(Guid organizationId, bool includeGroups, bool includeSharedCollections)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var view = new OrganizationUserUserDetailsViewQuery();
            var users = await (from ou in view.Run(dbContext)
                               where ou.OrganizationId == organizationId
                               select ou).ToListAsync();

            if (!includeSharedCollections && !includeGroups)
            {
                return users;
            }

            List<IGrouping<Guid, GroupUser>> groups = null;
            List<IGrouping<Guid, CollectionUser>> collections = null;
            var userIds = users.Select(u => u.Id);
            var userIdEntities = dbContext.OrganizationUsers.Where(x => userIds.Contains(x.Id));

            // Query groups/collections separately to avoid cartesian explosion
            if (includeGroups)
            {
                groups = (await (from gu in dbContext.GroupUsers
                                 join ou in userIdEntities on gu.OrganizationUserId equals ou.Id
                                 select gu).ToListAsync())
                    .GroupBy(g => g.OrganizationUserId).ToList();
            }

            if (includeSharedCollections)
            {
                collections = (await (from cu in dbContext.CollectionUsers
                                      join ou in userIdEntities on cu.OrganizationUserId equals ou.Id
                                      join c in dbContext.Collections on cu.CollectionId equals c.Id
                                      where c.Type == CollectionType.SharedCollection
                                      select cu).ToListAsync())
                    .GroupBy(c => c.OrganizationUserId).ToList();
            }

            // Map any queried collections and groups to their respective users
            foreach (var user in users)
            {
                if (groups != null)
                {
                    user.Groups = groups
                        .FirstOrDefault(g => g.Key == user.Id)?
                        .Select(g => g.GroupId).ToList() ?? new List<Guid>();
                }

                if (collections != null)
                {
                    user.Collections = collections
                        .FirstOrDefault(c => c.Key == user.Id)?
                        .Select(cu => new CollectionAccessSelection
                        {
                            Id = cu.CollectionId,
                            ReadOnly = cu.ReadOnly,
                            HidePasswords = cu.HidePasswords,
                            Manage = cu.Manage,
                        }).ToList() ?? new List<CollectionAccessSelection>();
                }
            }

            return users;
        }
    }

    public async Task<ICollection<OrganizationUserUserDetails>> GetManyDetailsByOrganizationAsync_vNext(
        Guid organizationId, bool includeGroups, bool includeSharedCollections)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        var query = from ou in dbContext.OrganizationUsers
                    where ou.OrganizationId == organizationId
                    select new OrganizationUserUserDetails
                    {
                        Id = ou.Id,
                        UserId = ou.UserId,
                        OrganizationId = ou.OrganizationId,
                        Name = ou.User.Name,
                        Email = ou.User.Email ?? ou.Email,
                        AvatarColor = ou.User.AvatarColor,
                        TwoFactorProviders = ou.User.TwoFactorProviders,
                        Premium = ou.User.Premium,
                        Status = ou.Status,
                        Type = ou.Type,
                        ExternalId = ou.ExternalId,
                        ExternalName = ou.ExternalName,
                        SsoExternalId = ou.User.SsoUsers
                            .Where(su => su.OrganizationId == ou.OrganizationId)
                            .Select(su => su.ExternalId)
                            .FirstOrDefault(),
                        Permissions = ou.Permissions,
                        ResetPasswordKey = ou.ResetPasswordKey,
                        UsesKeyConnector = ou.User != null && ou.User.UsesKeyConnector,
                        AccessSecretsManager = ou.AccessSecretsManager,
                        AccessPam = ou.AccessPam,
                        HasMasterPassword = ou.User != null && !string.IsNullOrWhiteSpace(ou.User.MasterPassword),
                        RevocationReason = ou.RevocationReason,
                        CreationDate = ou.CreationDate,

                        // Project directly from navigation properties with conditional loading
                        Groups = includeGroups
                            ? ou.GroupUsers.Select(gu => gu.GroupId).ToList()
                            : new List<Guid>(),

                        Collections = includeSharedCollections
                            ? ou.CollectionUsers
                                .Where(cu => cu.Collection.Type == CollectionType.SharedCollection)
                                .Select(cu => new CollectionAccessSelection
                                {
                                    Id = cu.CollectionId,
                                    ReadOnly = cu.ReadOnly,
                                    HidePasswords = cu.HidePasswords,
                                    Manage = cu.Manage
                                }).ToList()
                            : new List<CollectionAccessSelection>()
                    };

        return await query.ToListAsync();
    }

    public async Task<ICollection<OrganizationUserOrganizationDetails>> GetManyDetailsByUserAsync(Guid userId,
            OrganizationUserStatusType? status = null)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var view = new OrganizationUserOrganizationDetailsViewQuery();
            var query = from ou in view.Run(dbContext)
                        where ou.UserId == userId &&
                        (status == null || ou.Status == status)
                        select ou;
            var organizationUsers = await query.ToListAsync();
            return organizationUsers;
        }
    }

    public async Task<ICollection<OrganizationUserOrganizationDetails>> GetManyConfirmedAcceptedDetailsByUserAsync(Guid userId)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var view = new OrganizationUserOrganizationDetailsViewQuery();
            var query = from organizationUserDetails in view.Run(dbContext)
                        where organizationUserDetails.UserId == userId &&
                        (organizationUserDetails.Status == OrganizationUserStatusType.Confirmed ||
                         organizationUserDetails.Status == OrganizationUserStatusType.Accepted)
                        select organizationUserDetails;
            var organizationUsers = await query.ToListAsync();
            return organizationUsers;
        }
    }

    public async Task<IEnumerable<OrganizationUserPublicKey>> GetManyPublicKeysByOrganizationUserAsync(Guid organizationId, IEnumerable<Guid> Ids)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = from ou in dbContext.OrganizationUsers
                        where Ids.Contains(ou.Id) && ou.Status == OrganizationUserStatusType.Accepted
                        join u in dbContext.Users
                            on ou.UserId equals u.Id
                        where ou.OrganizationId == organizationId
                        select new { ou, u };
            var data = await query
                .Select(x => new OrganizationUserPublicKey()
                {
                    Id = x.ou.Id,
                    PublicKey = x.u.PublicKey,
                }).ToListAsync();
            return data;
        }
    }

    public override async Task ReplaceAsync(Core.Entities.OrganizationUser organizationUser)
    {
        await base.ReplaceAsync(organizationUser);

        // Only bump the account revision date if linked to a user account
        if (!organizationUser.UserId.HasValue)
        {
            return;
        }

        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        await dbContext.UserBumpAccountRevisionDateAsync(organizationUser.UserId.Value);
        await dbContext.SaveChangesAsync();
    }

    public async Task ReplaceAsync(Core.Entities.OrganizationUser obj, IEnumerable<CollectionAccessSelection> requestedCollections)
    {
        await ReplaceAsync(obj);
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);

            // Retrieve all collection assignments, excluding DefaultUserCollection
            var existingCollectionUsers = await (from cu in dbContext.CollectionUsers
                                                 join c in dbContext.Collections on cu.CollectionId equals c.Id
                                                 where cu.OrganizationUserId == obj.Id && c.Type != CollectionType.DefaultUserCollection
                                                 select cu).ToListAsync();

            foreach (var requestedCollection in requestedCollections)
            {
                var existingCollectionUser = existingCollectionUsers.FirstOrDefault(cu => cu.CollectionId == requestedCollection.Id);
                if (existingCollectionUser == null)
                {
                    // This is a brand new entry
                    dbContext.CollectionUsers.Add(new CollectionUser
                    {
                        CollectionId = requestedCollection.Id,
                        OrganizationUserId = obj.Id,
                        HidePasswords = requestedCollection.HidePasswords,
                        ReadOnly = requestedCollection.ReadOnly,
                        Manage = requestedCollection.Manage
                    });
                    continue;
                }

                // It already exists, update it
                existingCollectionUser.HidePasswords = requestedCollection.HidePasswords;
                existingCollectionUser.ReadOnly = requestedCollection.ReadOnly;
                existingCollectionUser.Manage = requestedCollection.Manage;
                dbContext.CollectionUsers.Update(existingCollectionUser);
            }

            // Remove all existing ones that are no longer requested
            var requestedCollectionIds = requestedCollections.Select(c => c.Id).ToList();
            dbContext.CollectionUsers.RemoveRange(existingCollectionUsers.Where(cu => !requestedCollectionIds.Contains(cu.CollectionId)));

            // Bump the revision date on all affected collections
            var allAffectedCollectionIds = existingCollectionUsers.Select(cu => cu.CollectionId)
                .Union(requestedCollections.Select(rc => rc.Id))
                .Distinct()
                .ToList();
            var affectedCollections = await dbContext.Collections
                .Where(c => c.OrganizationId == obj.OrganizationId
                    && allAffectedCollectionIds.Contains(c.Id))
                .ToListAsync();
            foreach (var c in affectedCollections)
            {
                c.RevisionDate = obj.RevisionDate;
            }

            await dbContext.SaveChangesAsync();
        }
    }

    public async Task ReplaceManyAsync(IEnumerable<Core.Entities.OrganizationUser> organizationUsers)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            dbContext.UpdateRange(organizationUsers);
            await dbContext.SaveChangesAsync();
            await dbContext.UserBumpManyAccountRevisionDatesAsync(organizationUsers
                .Where(ou => ou.UserId.HasValue)
                .Select(ou => ou.UserId.Value).ToArray());
        }
    }

    public async Task<ICollection<string>> SelectKnownEmailsAsync(Guid organizationId, IEnumerable<string> emails, bool onlyRegisteredUsers)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var usersQuery = from ou in dbContext.OrganizationUsers
                             join u in dbContext.Users
                                 on ou.UserId equals u.Id into u_g
                             from u in u_g
                             where ou.OrganizationId == organizationId
                             select new { ou, u };
            var ouu = await usersQuery.ToListAsync();
            var ouEmails = ouu.Select(x => x.ou.Email);
            var uEmails = ouu.Select(x => x.u.Email);
            var knownEmails = from e in emails
                              where (ouEmails.Contains(e) || uEmails.Contains(e)) &&
                              (!onlyRegisteredUsers && (uEmails.Contains(e) || ouEmails.Contains(e))) ||
                              (onlyRegisteredUsers && uEmails.Contains(e))
                              select e;
            return knownEmails.ToList();
        }
    }

    public async Task<ICollection<Guid>> GetManyGroupIdsByUserIdAsync(Guid organizationUserId, bool useReadOnlyReplica = false)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            IQueryable<GroupUser> query = dbContext.GroupUsers;

            if (useReadOnlyReplica)
            {
                query = query.AsNoTracking();
            }

            return await query
                .Where(gu => gu.OrganizationUserId == organizationUserId)
                .Select(gu => gu.GroupId)
                .ToListAsync();
        }
    }

    public async Task UpdateGroupsAsync(Guid orgUserId, IEnumerable<Guid> groupIds, DateTime revisionDate)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);

            var orgUser = await dbContext.OrganizationUsers.FindAsync(orgUserId);
            if (orgUser != null)
            {
                var existingGroupIds = await dbContext.GroupUsers
                    .Where(gu => gu.OrganizationUserId == orgUserId)
                    .Select(gu => gu.GroupId)
                    .ToListAsync();

                var allAffectedGroupIds = existingGroupIds
                    .Union(groupIds)
                    .Distinct()
                    .ToList();

                var affectedGroups = await dbContext.Groups
                    .Where(g => g.OrganizationId == orgUser.OrganizationId
                        && allAffectedGroupIds.Contains(g.Id))
                    .ToListAsync();

                foreach (var g in affectedGroups)
                {
                    g.RevisionDate = revisionDate;
                }
            }

            var procedure = new GroupUserUpdateGroupsQuery(orgUserId, groupIds);

            var insert = procedure.Insert.Run(dbContext);
            var data = await insert.ToListAsync();
            await dbContext.AddRangeAsync(data);

            var delete = procedure.Delete.Run(dbContext);
            var deleteData = await delete.ToListAsync();
            dbContext.RemoveRange(deleteData);
            await dbContext.UserBumpAccountRevisionDateByOrganizationUserIdAsync(orgUserId);
            await dbContext.SaveChangesAsync();
        }
    }

    public async Task UpsertManyAsync(IEnumerable<Core.Entities.OrganizationUser> organizationUsers)
    {
        var createUsers = new List<Core.Entities.OrganizationUser>();
        var replaceUsers = new List<Core.Entities.OrganizationUser>();
        foreach (var organizationUser in organizationUsers)
        {
            if (organizationUser.Id.Equals(default))
            {
                createUsers.Add(organizationUser);
            }
            else
            {
                replaceUsers.Add(organizationUser);
            }
        }

        await CreateManyAsync(createUsers);
        await ReplaceManyAsync(replaceUsers);
    }

    public async Task<IEnumerable<OrganizationUserUserDetails>> GetManyByMinimumRoleAsync(Guid organizationId, OrganizationUserType minRole)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = dbContext.OrganizationUsers
                .Include(e => e.User)
                .Where(e => e.OrganizationId.Equals(organizationId) &&
                    e.Type <= minRole &&
                    e.Status == OrganizationUserStatusType.Confirmed)
                .Select(e => new OrganizationUserUserDetails()
                {
                    Id = e.Id,
                    Email = e.Email ?? e.User.Email,
                    UserId = e.UserId ?? e.User.Id
                });
            return await query.ToListAsync();
        }
    }

    public async Task RevokeAsync(Guid id, RevocationReason reason)
    {
        await RevokeManyAsync([id], reason);
    }

    public async Task RestoreAsync(Guid id, OrganizationUserStatusType status)
    {
        await RestoreManyAsync([id], status);
    }

    public async Task<int> GetOccupiedSmSeatCountByOrganizationIdAsync(Guid organizationId)
    {
        var query = new OrganizationUserReadOccupiedSmSeatCountByOrganizationIdQuery(organizationId);
        return await GetCountFromQuery(query);
    }

    public async Task<int> GetOccupiedPamSeatCountByOrganizationIdAsync(Guid organizationId)
    {
        var query = new OrganizationUserReadOccupiedPamSeatCountByOrganizationIdQuery(organizationId);
        return await GetCountFromQuery(query);
    }

    public async Task<IEnumerable<OrganizationUserResetPasswordDetails>>
        GetManyAccountRecoveryDetailsByOrganizationUserAsync(Guid organizationId, IEnumerable<Guid> organizationUserIds)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = from ou in dbContext.OrganizationUsers
                        where organizationUserIds.Contains(ou.Id)
                        join u in dbContext.Users
                            on ou.UserId equals u.Id
                        join o in dbContext.Organizations
                            on ou.OrganizationId equals o.Id
                        where ou.OrganizationId == organizationId
                        select new { ou, u, o };
            var data = await query
                .Select(x => new OrganizationUserResetPasswordDetails(x.ou, x.u, x.o)).ToListAsync();
            return data;
        }
    }

    /// <inheritdoc />
    public DatabaseTransactionAction UpdateForKeyRotation(
        Guid userId, IEnumerable<Core.Entities.OrganizationUser> resetPasswordKeys)
    {
        return async (connection, transaction) =>
        {
            var newOrganizationUsers = resetPasswordKeys.ToList();
            using var scope = ServiceScopeFactory.CreateScope();
            var dbContext = GetTransactionalDatabaseContext(scope, connection, transaction);

            // Get user organization users
            var userOrganizationUsers = await GetDbSet(dbContext)
                .Where(c => c.UserId == userId)
                .ToListAsync();

            // Filter to only organization users that are included
            var validOrganizationUsers = userOrganizationUsers
                .Where(organizationUser =>
                    newOrganizationUsers.Any(newOrganizationUser => newOrganizationUser.Id == organizationUser.Id));

            foreach (var organizationUser in validOrganizationUsers)
            {
                var updateOrganizationUser =
                    newOrganizationUsers.First(newOrganizationUser => newOrganizationUser.Id == organizationUser.Id);
                organizationUser.ResetPasswordKey = updateOrganizationUser.ResetPasswordKey;
                organizationUser.ResetPasswordKeyContainedKeyId = updateOrganizationUser.ResetPasswordKeyContainedKeyId;
                organizationUser.V2UpgradeToken = updateOrganizationUser.V2UpgradeToken;
            }

            await dbContext.SaveChangesAsync();
        };
    }

    public async Task<ICollection<Core.Entities.OrganizationUser>> GetManyByOrganizationWithClaimedDomainsAsync(Guid organizationId)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = new OrganizationUserReadByClaimedOrganizationDomainsQuery(organizationId);
            var data = await query.Run(dbContext).ToListAsync();
            return data;
        }
    }

    public async Task RevokeManyAsync(IEnumerable<Guid> organizationUserIds, RevocationReason reason)
    {
        using var scope = ServiceScopeFactory.CreateScope();

        var dbContext = GetDatabaseContext(scope);

        // Ordering of property updates here is important, see: https://github.com/dotnet/efcore/issues/35361
        // Potentially fixed in EF 10, and covered by integration tests
        await dbContext.OrganizationUsers
            .Where(x => organizationUserIds.Contains(x.Id) && x.Status != OrganizationUserStatusType.Revoked)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.RevocationReason, reason)
                .SetProperty(x => x.Status, OrganizationUserStatusType.Revoked)
                .SetProperty(x => x.StatusNew, x => (OrganizationUserStatusTypeNew?)(short)x.Status));

        await dbContext.UserBumpAccountRevisionDateByOrganizationUserIdsAsync(organizationUserIds);
    }

    public async Task RestoreManyAsync(IEnumerable<Guid> organizationUserIds, OrganizationUserStatusType status)
    {
        using var scope = ServiceScopeFactory.CreateScope();

        var dbContext = GetDatabaseContext(scope);

        await dbContext.OrganizationUsers
            .Where(x => organizationUserIds.Contains(x.Id) && x.Status == OrganizationUserStatusType.Revoked)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, status)
                .SetProperty(x => x.StatusNew, (OrganizationUserStatusTypeNew?)null)
                .SetProperty(x => x.RevocationReason, (RevocationReason?)null));

        await dbContext.UserBumpAccountRevisionDateByOrganizationUserIdsAsync(organizationUserIds);
    }

    public async Task StartInviteReminderSequencesAsync(IEnumerable<Guid> organizationUserIds, DateTime dueDate)
    {
        using var scope = ServiceScopeFactory.CreateScope();

        var dbContext = GetDatabaseContext(scope);

        // Do not change the account revision date. Clients do not sync the reminder columns.
        await dbContext.OrganizationUsers
            .Where(x => organizationUserIds.Contains(x.Id))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.InviteRemindersSentCount, (byte?)0)
                .SetProperty(x => x.InviteReminderDueDate,
                    x => x.InviteReminderDueDate > dueDate ? x.InviteReminderDueDate : (DateTime?)dueDate));
    }

    public async Task<ICollection<OrganizationUserInviteReminder>> ClaimInviteReminderSequencesAsync(DateTime now,
        DateTime oldestDueDate, DateTime nextDueDate, int batchSize)
    {
        // EF Core cannot use the WITH (UPDLOCK, READPAST) hints of the MSSQL procedure. Thus, claim 1 member at a time.
        // The update changes the row only if the row did not change after the read.
        // A member is claimed only when the update changes 1 row. Thus, 2 claims never get the same member for the same due date.
        // Skip members this call already claimed. When the next due date is now, they still match the read.
        using var scope = ServiceScopeFactory.CreateScope();

        var dbContext = GetDatabaseContext(scope);

        var claimed = new List<OrganizationUserInviteReminder>();
        var claimedIds = new List<Guid>();
        var consecutiveMisses = 0;
        while (claimed.Count < batchSize && consecutiveMisses < MaxConsecutiveInviteReminderClaimMisses)
        {
            var candidate = await (
                    from ou in dbContext.OrganizationUsers
                    join o in dbContext.Organizations on ou.OrganizationId equals o.Id
                    where ou.Status == OrganizationUserStatusType.Invited &&
                          ou.Email != null &&
                          ou.InviteReminderDueDate != null &&
                          ou.InviteReminderDueDate <= now &&
                          ou.InviteReminderDueDate >= oldestDueDate &&
                          ou.InviteRemindersSentCount < MaxInviteReminders &&
                          o.Enabled &&
                          !claimedIds.Contains(ou.Id)
                    orderby ou.InviteReminderDueDate
                    select new
                    {
                        ou.Id,
                        ou.OrganizationId,
                        ou.Email,
                        ou.InviteReminderDueDate,
                        ou.InviteRemindersSentCount
                    })
                .FirstOrDefaultAsync();

            if (candidate is null)
            {
                break;
            }

            // The last reminder clears the due date. The member then leaves the reminder sequence.
            var nextCount = (byte)(candidate.InviteRemindersSentCount!.Value + 1);
            DateTime? candidateNextDueDate = nextCount >= MaxInviteReminders ? null : nextDueDate;

            var updated = await dbContext.OrganizationUsers
                .Where(ou => ou.Id == candidate.Id &&
                             ou.Status == OrganizationUserStatusType.Invited &&
                             ou.InviteReminderDueDate == candidate.InviteReminderDueDate &&
                             ou.InviteRemindersSentCount == candidate.InviteRemindersSentCount)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(ou => ou.InviteRemindersSentCount, ou => (byte?)(ou.InviteRemindersSentCount + 1))
                    .SetProperty(ou => ou.InviteReminderDueDate, candidateNextDueDate));

            if (updated == 0)
            {
                // Another write changed the row first. The next read skips this member.
                consecutiveMisses++;
                continue;
            }

            consecutiveMisses = 0;

            claimedIds.Add(candidate.Id);
            claimed.Add(new OrganizationUserInviteReminder
            {
                Id = candidate.Id,
                OrganizationId = candidate.OrganizationId,
                Email = candidate.Email,
                InviteRemindersSentCount = nextCount
            });
        }

        return claimed;
    }

    public async Task<IEnumerable<OrganizationUserUserDetails>> GetManyDetailsByRoleAsync(Guid organizationId, OrganizationUserType role)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = from ou in dbContext.OrganizationUsers
                        join u in dbContext.Users
                            on ou.UserId equals u.Id
                        where ou.OrganizationId == organizationId &&
                            ou.Type == role &&
                            ou.Status == OrganizationUserStatusType.Confirmed
                        select new OrganizationUserUserDetails
                        {
                            Id = ou.Id,
                            Email = ou.Email ?? u.Email,
                            Permissions = ou.Permissions
                        };
            return await query.ToListAsync();
        }
    }

    public async Task CreateManyAsync(IEnumerable<CreateOrganizationUser> organizationUserCollection)
    {
        var organizationUsersList = organizationUserCollection.ToList();
        if (organizationUsersList.Count == 0)
        {
            return;
        }

        using var scope = ServiceScopeFactory.CreateScope();

        await using var dbContext = GetDatabaseContext(scope);

        var requestedCollectionIds = organizationUsersList.SelectMany(x => x.Collections).Select(c => c.Id).Distinct().ToList();
        var requestedGroupIds = organizationUsersList.SelectMany(x => x.Groups).Distinct().ToList();
        var requestedCollections = requestedCollectionIds.Count == 0
            ? []
            : await dbContext.Collections.Where(c => requestedCollectionIds.Contains(c.Id)).ToListAsync();
        var collectionOrganizationIds = requestedCollections.ToDictionary(c => c.Id, c => c.OrganizationId);
        var groupOrganizationIds = requestedGroupIds.Count == 0
            ? []
            : await dbContext.Groups
                .Where(g => requestedGroupIds.Contains(g.Id))
                .ToDictionaryAsync(g => g.Id, g => g.OrganizationId);

        dbContext.OrganizationUsers.AddRange(Mapper.Map<List<OrganizationUser>>(organizationUsersList.Select(x => x.OrganizationUser)));
        var collectionUsers = organizationUsersList.SelectMany(
            x => x.Collections.Where(c =>
                collectionOrganizationIds.TryGetValue(c.Id, out var collectionOrganizationId) &&
                collectionOrganizationId == x.OrganizationUser.OrganizationId),
            (user, collection) => new CollectionUser
            {
                CollectionId = collection.Id,
                HidePasswords = collection.HidePasswords,
                OrganizationUserId = user.OrganizationUser.Id,
                Manage = collection.Manage,
                ReadOnly = collection.ReadOnly
            }).ToList();
        dbContext.CollectionUsers.AddRange(collectionUsers);
        dbContext.GroupUsers.AddRange(organizationUsersList.SelectMany(
            x => x.Groups.Where(g =>
                groupOrganizationIds.TryGetValue(g, out var groupOrganizationId) &&
                groupOrganizationId == x.OrganizationUser.OrganizationId),
            (user, group) => new GroupUser
            {
                GroupId = group,
                OrganizationUserId = user.OrganizationUser.Id
            }));

        // Bump RevisionDate on the collections that were actually attached, using the same RevisionDate as the
        // created OrganizationUsers
        var attachedCollectionIds = collectionUsers.Select(cu => cu.CollectionId).ToHashSet();
        var revisionDate = organizationUsersList[0].OrganizationUser.RevisionDate;
        foreach (var c in requestedCollections.Where(c => attachedCollectionIds.Contains(c.Id)))
        {
            c.RevisionDate = revisionDate;
        }

        await dbContext.SaveChangesAsync();
    }

    public async Task<bool> ConfirmOrganizationUserAsync(AcceptedOrganizationUserToConfirm organizationUserToConfirm)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        await using var dbContext = GetDatabaseContext(scope);

        var result = await dbContext.OrganizationUsers
            .Where(ou => ou.Id == organizationUserToConfirm.OrganizationUserId
                         && ou.Status == OrganizationUserStatusType.Accepted)
            .ExecuteUpdateAsync(x => x
                .SetProperty(y => y.Status, OrganizationUserStatusType.Confirmed)
                .SetProperty(y => y.Key, organizationUserToConfirm.Key));

        if (result <= 0)
        {
            return false;
        }

        await dbContext.UserBumpAccountRevisionDateByOrganizationUserIdAsync(organizationUserToConfirm.OrganizationUserId);
        return true;

    }

    public async Task<ICollection<Guid>> ConfirmManyOrganizationUsersAsync(
        IReadOnlyCollection<AcceptedOrganizationUserToConfirm> usersToConfirm)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        using var dbContext = GetDatabaseContext(scope);

        var orgUserIds = usersToConfirm.Select(u => u.OrganizationUserId).ToList();
        var keyByOrgUserId = usersToConfirm.ToDictionary(u => u.OrganizationUserId, u => u.Key);

        var rowsToUpdate = await dbContext.OrganizationUsers
            .Where(ou => orgUserIds.Contains(ou.Id) && ou.Status == OrganizationUserStatusType.Accepted)
            .ToListAsync();

        if (rowsToUpdate.Count == 0)
        {
            return [];
        }

        var revisionDate = DateTimeOffset.UtcNow;
        foreach (var ou in rowsToUpdate)
        {
            ou.Confirm(keyByOrgUserId[ou.Id], revisionDate);
        }

        await dbContext.SaveChangesAsync();

        var confirmedIds = rowsToUpdate.Select(o => o.Id).ToList();
        await dbContext.UserBumpAccountRevisionDateByOrganizationUserIdsAsync(confirmedIds);
        await dbContext.SaveChangesAsync();

        return confirmedIds;
    }

#nullable enable

    public async Task<OrganizationUserUserDetails?> GetDetailsByOrganizationIdUserIdAsync(Guid organizationId, Guid userId)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var view = new OrganizationUserUserDetailsViewQuery();
            var entity = await view.Run(dbContext).SingleOrDefaultAsync(ou => ou.OrganizationId == organizationId && ou.UserId == userId);
            return entity;
        }
    }

    public Func<DbConnection, DbTransaction, Task> BuildConfirmOwnerAction(Core.Entities.OrganizationUser organizationUser)
    {
        return async (DbConnection connection, DbTransaction transaction) =>
        {
            using var scope = ServiceScopeFactory.CreateScope();
            var dbContext = GetDatabaseContext(scope);
            dbContext.Database.SetDbConnection(connection);
            await dbContext.Database.UseTransactionAsync(transaction);

            var efOrganizationUser = await dbContext.OrganizationUsers.FindAsync(organizationUser.Id);
            if (efOrganizationUser is null)
            {
                throw new InvalidOperationException($"OrganizationUser {organizationUser.Id} was not found during owner confirmation.");
            }

            efOrganizationUser.Status = organizationUser.Status;
            efOrganizationUser.UserId = organizationUser.UserId;
            efOrganizationUser.Key = organizationUser.Key;
            efOrganizationUser.Email = organizationUser.Email;
            efOrganizationUser.RevisionDate = organizationUser.RevisionDate;
            efOrganizationUser.InviteReminderDueDate = organizationUser.InviteReminderDueDate;
            efOrganizationUser.InviteRemindersSentCount = organizationUser.InviteRemindersSentCount;

            await dbContext.SaveChangesAsync();
        };
    }

    public async Task<ICollection<Core.Entities.OrganizationUser>> GetManyPendingAutoConfirmAsync(Guid organizationId)
    {
        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var query = from ou in dbContext.OrganizationUsers
                        where ou.OrganizationId == organizationId &&
                            ou.Status == OrganizationUserStatusType.Accepted &&
                            ou.Type == OrganizationUserType.User &&
                            ou.UserId != null
                        select ou;
            return Mapper.Map<List<Core.Entities.OrganizationUser>>(await query.ToListAsync());
        }
    }

    /// <inheritdoc />
    public DatabaseTransactionAction UpdateStatusAndKeyById(Guid id,
        OrganizationUserStatusType status, string? key, DateTime revisionDate)
    {
        return async (connection, transaction) =>
        {
            using var scope = ServiceScopeFactory.CreateScope();
            var dbContext = GetTransactionalDatabaseContext(scope, connection, transaction);

            await dbContext.OrganizationUsers
                .Where(ou => ou.Id == id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(ou => ou.Status, status)
                    .SetProperty(ou => ou.Key, key)
                    .SetProperty(ou => ou.RevisionDate, revisionDate));
        };
    }

    /// <inheritdoc />
    public DatabaseTransactionAction DeleteManyByIds(IEnumerable<Guid> ids)
    {
        return async (connection, transaction) =>
        {
            var idsList = ids.ToList();
            if (idsList.Count == 0)
            {
                return;
            }

            using var scope = ServiceScopeFactory.CreateScope();
            var dbContext = GetTransactionalDatabaseContext(scope, connection, transaction);

            await DeleteManyOrganizationUsersAndRelatedDataAsync(dbContext, idsList);
        };
    }

    private static async Task DeleteManyOrganizationUsersAndRelatedDataAsync(
        DatabaseContext dbContext, List<Guid> organizationUserIds)
    {
        await dbContext.UserBumpAccountRevisionDateByOrganizationUserIdsAsync(organizationUserIds);

        var organizationUsersToDelete = await dbContext.OrganizationUsers
            .Where(ou => organizationUserIds.Contains(ou.Id))
            .Include(ou => ou.User)
            .ToListAsync();

        var collectionUsers = await dbContext.CollectionUsers
            .Where(cu => organizationUserIds.Contains(cu.OrganizationUserId))
            .ToListAsync();

        var collectionIds = collectionUsers.Select(cu => cu.CollectionId).Distinct().ToList();

        var collections = await dbContext.Collections
            .Where(c => collectionIds.Contains(c.Id))
            .ToListAsync();

        var collectionsToUpdate = collections
            .Where(c => c.Type == CollectionType.DefaultUserCollection)
            .ToList();

        var collectionUserLookup = collectionUsers.ToLookup(cu => cu.CollectionId);

        foreach (var collection in collectionsToUpdate)
        {
            var collectionUser = collectionUserLookup[collection.Id].FirstOrDefault();
            if (collectionUser != null)
            {
                var orgUser = organizationUsersToDelete.FirstOrDefault(ou => ou.Id == collectionUser.OrganizationUserId);

                if (orgUser?.User != null)
                {
                    if (string.IsNullOrEmpty(collection.DefaultUserCollectionEmail))
                    {
                        var emailToUse = !string.IsNullOrEmpty(orgUser.Email)
                            ? orgUser.Email
                            : orgUser.User.Email;

                        if (!string.IsNullOrEmpty(emailToUse))
                        {
                            collection.DefaultUserCollectionEmail = emailToUse;
                        }
                    }
                    collection.Type = CollectionType.SharedCollection;
                }
            }
        }

        await dbContext.CollectionUsers
            .Where(cu => organizationUserIds.Contains(cu.OrganizationUserId))
            .ExecuteDeleteAsync();

        await dbContext.GroupUsers
            .Where(gu => organizationUserIds.Contains(gu.OrganizationUserId))
            .ExecuteDeleteAsync();

        await dbContext.UserProjectAccessPolicy
            .Where(ap => organizationUserIds.Contains(ap.OrganizationUserId!.Value))
            .ExecuteDeleteAsync();

        await dbContext.UserServiceAccountAccessPolicy
            .Where(ap => organizationUserIds.Contains(ap.OrganizationUserId!.Value))
            .ExecuteDeleteAsync();

        await dbContext.UserSecretAccessPolicy
            .Where(ap => organizationUserIds.Contains(ap.OrganizationUserId!.Value))
            .ExecuteDeleteAsync();

        await dbContext.OrganizationSponsorships
            .Where(os => organizationUserIds.Contains(os.SponsoringOrganizationUserId))
            .ExecuteDeleteAsync();

        var organizationUserGroups = organizationUsersToDelete.GroupBy(ou => ou.OrganizationId);
        foreach (var organizationGroup in organizationUserGroups)
        {
            var organizationId = organizationGroup.Key;
            var userIdsForOrg = organizationGroup.Select(ou => ou.UserId).ToList();
            await dbContext.SsoUsers
                .Where(su => su.OrganizationId == organizationId && userIdsForOrg.Contains(su.UserId))
                .ExecuteDeleteAsync();
        }

        await dbContext.OrganizationUsers
            .Where(ou => organizationUserIds.Contains(ou.Id))
            .ExecuteDeleteAsync();
    }

#nullable disable


}
