using Bit.Core.SecretsManager.Entities;
using Bit.Core.Utilities;
using Bit.Seeder.Data.Enums;

namespace Bit.Seeder.Factories;

internal static class AccessPolicySeeder
{
    internal static BaseAccessPolicy Create(
        GranteeType granteeType,
        Guid granteeId,
        GrantableType grantableType,
        Guid grantableId,
        bool read,
        bool write) =>
        (granteeType, grantableType) switch
        {
            (GranteeType.OrganizationUser, GrantableType.Project) => new UserProjectAccessPolicy
            {
                Id = CombGuid.Generate(),
                OrganizationUserId = granteeId,
                GrantedProjectId = grantableId,
                Read = read,
                Write = write
            },
            (GranteeType.OrganizationUser, GrantableType.ServiceAccount) => new UserServiceAccountAccessPolicy
            {
                Id = CombGuid.Generate(),
                OrganizationUserId = granteeId,
                GrantedServiceAccountId = grantableId,
                Read = read,
                Write = write
            },
            (GranteeType.Group, GrantableType.Project) => new GroupProjectAccessPolicy
            {
                Id = CombGuid.Generate(),
                GroupId = granteeId,
                GrantedProjectId = grantableId,
                Read = read,
                Write = write
            },
            (GranteeType.Group, GrantableType.ServiceAccount) => new GroupServiceAccountAccessPolicy
            {
                Id = CombGuid.Generate(),
                GroupId = granteeId,
                GrantedServiceAccountId = grantableId,
                Read = read,
                Write = write
            },
            (GranteeType.ServiceAccount, GrantableType.Project) => new ServiceAccountProjectAccessPolicy
            {
                Id = CombGuid.Generate(),
                ServiceAccountId = granteeId,
                GrantedProjectId = grantableId,
                Read = read,
                Write = write
            },
            _ => throw new InvalidOperationException(
                $"Unsupported access policy: {granteeType} granted to {grantableType}.")
        };
}
