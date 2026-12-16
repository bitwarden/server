using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;

/// <param name="Organization">The organization granting access.</param>
/// <param name="OrganizationUsers">
/// Each distinct requested id, mapped to its member, or to null when no member has that id. A member of another
/// organization is reported as not found.
/// </param>
public record BulkEnableSecretsManagerRequest(
    Organization Organization,
    IReadOnlyDictionary<Guid, OrganizationUser?> OrganizationUsers);
