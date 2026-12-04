using Bit.Core.AdminConsole.Utilities.v2;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;

public record OrganizationUserNotFound() : NotFoundError("Member not found.");
public record AlreadyHasSecretsManagerAccess() : BadRequestError("Already has Secrets Manager access.");
public record CannotGrantSecretsManagerToRevokedUser() : BadRequestError("Revoked members cannot be granted Secrets Manager access.");
