using Bit.Core.Enums;
using Bit.Core.Models.Data;

using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Infrastructure.EntityFramework.Repositories.Queries;

namespace Bit.Infrastructure.EntityFramework.AdminConsole.Repositories.Queries;

/// <summary>
/// Query to get collection details, including permissions for the specified user if provided.
/// </summary>
public class CollectionAdminDetailsQuery : IQuery<CollectionAdminDetails>
{
    private readonly Guid? _userId;
    private readonly Guid? _organizationId;
    private readonly Guid? _collectionId;
    private readonly bool _includeAllTypes;

    private CollectionAdminDetailsQuery(Guid? userId, Guid? organizationId, Guid? collectionId, bool includeAllTypes = false)
    {
        _userId = userId;
        _organizationId = organizationId;
        _collectionId = collectionId;
        _includeAllTypes = includeAllTypes;
    }

    public virtual IQueryable<CollectionAdminDetails> Run(DatabaseContext dbContext)
    {
        var baseCollectionQuery = from c in dbContext.Collections
                                  join o in dbContext.Organizations
                                      on c.OrganizationId equals o.Id

                                  // Only a confirmed member of an enabled organization gets permissions
                                  join ou in dbContext.OrganizationUsers
                                      on new { c.OrganizationId, UserId = _userId, Status = OrganizationUserStatusType.Confirmed, o.Enabled } equals
                                      new { ou.OrganizationId, ou.UserId, ou.Status, Enabled = true } into ou_g
                                  from ou in ou_g.DefaultIfEmpty()

                                  join cu in dbContext.CollectionUsers
                                      on new { CollectionId = c.Id, OrganizationUserId = ou.Id } equals
                                      new { cu.CollectionId, cu.OrganizationUserId } into cu_g
                                  from cu in cu_g.DefaultIfEmpty()

                                  join gu in dbContext.GroupUsers
                                      on new { CollectionId = (Guid?)cu.CollectionId, OrganizationUserId = ou.Id } equals
                                      new { CollectionId = (Guid?)null, gu.OrganizationUserId } into gu_g
                                  from gu in gu_g.DefaultIfEmpty()

                                  join g in dbContext.Groups
                                      on gu.GroupId equals g.Id into g_g
                                  from g in g_g.DefaultIfEmpty()

                                  join cg in dbContext.CollectionGroups
                                      on new { CollectionId = c.Id, gu.GroupId } equals
                                      new { cg.CollectionId, cg.GroupId } into cg_g
                                  from cg in cg_g.DefaultIfEmpty()
                                  select new { c, cu, cg };

        // Subqueries to determine if a collection is managed by a user or group.
        var activeUserManageRights = from cu in dbContext.CollectionUsers
                                     join ou in dbContext.OrganizationUsers
                                         on cu.OrganizationUserId equals ou.Id
                                     where cu.Manage
                                     select cu.CollectionId;

        var activeGroupManageRights = from cg in dbContext.CollectionGroups
                                      where cg.Manage
                                      select cg.CollectionId;

        if (_organizationId.HasValue)
        {
            baseCollectionQuery = _includeAllTypes
                ? baseCollectionQuery.Where(x =>
                    x.c.OrganizationId == _organizationId &&
                    (x.c.Type == CollectionType.SharedCollection || x.c.Type == CollectionType.DefaultUserCollection))
                : baseCollectionQuery.Where(x =>
                    x.c.OrganizationId == _organizationId &&
                    x.c.Type == CollectionType.SharedCollection);
        }
        else if (_collectionId.HasValue)
        {
            baseCollectionQuery = baseCollectionQuery.Where(x => x.c.Id == _collectionId);
        }
        else
        {
            throw new InvalidOperationException("OrganizationId or CollectionId must be specified.");
        }

        return baseCollectionQuery.Select(x => new CollectionAdminDetails
        {
            Id = x.c.Id,
            OrganizationId = x.c.OrganizationId,
            Name = x.c.Name,
            ExternalId = x.c.ExternalId,
            CreationDate = x.c.CreationDate,
            RevisionDate = x.c.RevisionDate,
            Type = x.c.Type,
            DefaultUserCollectionEmail = x.c.DefaultUserCollectionEmail,
            // A row for a group with no grant on this collection has Assigned = false and defaults ReadOnly and
            // HidePasswords to false. Callers combining rows must ignore unassigned rows for those flags, otherwise
            // an unrelated group membership overrides a real restriction.
            ReadOnly = (bool?)x.cu.ReadOnly ?? (bool?)x.cg.ReadOnly ?? false,
            HidePasswords = (bool?)x.cu.HidePasswords ?? (bool?)x.cg.HidePasswords ?? false,
            Manage = (bool?)x.cu.Manage ?? (bool?)x.cg.Manage ?? false,
            Assigned = x.cu != null || x.cg != null,
            Unmanaged = !activeUserManageRights.Contains(x.c.Id) && !activeGroupManageRights.Contains(x.c.Id),
            // A disabled rule gates nothing, so the association alone is not enough.
            HasEnabledAccessRule = dbContext.AccessRules.Any(ar => ar.Id == x.c.AccessRuleId && ar.Enabled),
        });
    }

    public static CollectionAdminDetailsQuery ByCollectionId(Guid collectionId, Guid? userId)
    {
        return new CollectionAdminDetailsQuery(userId, null, collectionId);
    }

    public static CollectionAdminDetailsQuery ByOrganizationId(Guid organizationId, Guid? userId)
    {
        return new CollectionAdminDetailsQuery(userId, organizationId, null);
    }

    /// <summary>
    /// Returns all shared and default collections for the organization, always including access relationships.
    /// Purpose-built for reporting surfaces that need complete member attribution.
    /// </summary>
    public static CollectionAdminDetailsQuery ByOrganizationIdAllTypes(Guid organizationId, Guid? userId)
    {
        return new CollectionAdminDetailsQuery(userId, organizationId, null, includeAllTypes: true);
    }

}
