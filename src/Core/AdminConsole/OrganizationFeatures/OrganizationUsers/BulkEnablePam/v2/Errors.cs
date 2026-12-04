using Bit.Core.AdminConsole.Utilities.v2;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;

public record OrganizationUserNotFound() : NotFoundError("Member not found.");
public record AlreadyHasPamAccess() : BadRequestError("Already has Privileged Controls access.");
public record CannotGrantPamToRevokedUser() : BadRequestError("Revoked members cannot be granted Privileged Controls access.");
