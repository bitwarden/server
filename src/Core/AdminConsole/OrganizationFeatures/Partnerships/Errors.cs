using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums.Partnerships;
using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.AdminConsole.Utilities.v2.Validation;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Partnerships;

/// <summary>
/// A partnership error with a stable, machine-readable code for the API layer to map.
/// </summary>
public interface IPartnershipError
{
    string Code { get; }
}

/// <summary>
/// A rejected activation, reported as a binding failure with this reason.
/// </summary>
public interface IPartnershipBindingFailure
{
    PartnershipEntitlementReason Reason { get; }
}

public abstract record PartnershipValidationError(string Message, string PropertyName, string Type)
    : BadRequestError(Message), IValidationError, IPartnershipError
{
    public string Code => Type;
}

public record InvalidExternalId()
    : PartnershipValidationError(
        $"External ID is required, must be at most {OrganizationPartnershipEntitlement.ExternalIdMaxLength} characters, may contain only ASCII letters, digits, and \"{PartnershipEntitlementRules.ExternalIdPunctuation}\", and can't be \".\" or \"..\".",
        "externalId", "invalid_external_id");

public record TooManyMetadataKeys()
    : PartnershipValidationError(
        $"Metadata may have at most {ProvisionPartnershipEntitlementRequest.MaxMetadataKeys} keys.",
        "metadata", "too_many_metadata_keys");

public record InvalidEntitlementReason()
    : PartnershipValidationError("The reason is not valid for this action.", "reason", "invalid_reason");

public record UserIdRequired()
    : PartnershipValidationError("A user is required for this action.", "userId", "user_id_required");

public record InvalidPartnershipName()
    : PartnershipValidationError(
        $"Name is required and must be at most {CreateOrganizationPartnershipRequest.NameMaxLength} characters.",
        "name", "invalid_name");

public record UnsupportedBindingMode()
    : PartnershipValidationError("Only token binding is supported.", "bindingMode", "unsupported_binding_mode");

public record UnsupportedSponsoredPlanType()
    : PartnershipValidationError(
        "Sponsored plan type is not supported.", "allowedSponsoredPlanTypes", "unsupported_sponsored_plan_type");

public record AllowedSponsoredPlanTypesRequired()
    : PartnershipValidationError(
        "At least one allowed sponsored plan type is required.", "allowedSponsoredPlanTypes",
        "allowed_sponsored_plan_types_required");

public record SponsoredPlanTypeRequired()
    : PartnershipValidationError(
        "A sponsored plan type is required because the partnership allows more than one.", "sponsoredPlanType",
        "sponsored_plan_type_required");

public record SponsoredPlanTypeNotAllowed()
    : PartnershipValidationError(
        "The partnership does not allow this sponsored plan type.", "sponsoredPlanType",
        "sponsored_plan_type_not_allowed");

public record InvalidReturnOrigin()
    : PartnershipValidationError(
        "Each return origin must be an absolute https origin with no path, query, or fragment.",
        "registeredReturnOrigins", "invalid_return_origin");

public record InvalidReturnUrl()
    : PartnershipValidationError(
        $"The return URL must be an absolute https URL of at most {CreatePartnershipActivationLinkRequest.ReturnUrlMaxLength} characters whose origin is registered for the partnership.",
        "returnUrl", "invalid_return_url");

public record InvalidEntitlementStateFilter()
    : PartnershipValidationError(
        "State must be one of provisioned, active, suspended, or canceled.", "state", "invalid_state_filter");

public record InvalidRevisedAfter()
    : PartnershipValidationError("revisedAfter must be an ISO 8601 timestamp.", "revisedAfter", "invalid_revised_after");

public record InvalidContinuationToken()
    : PartnershipValidationError(
        "The continuation token is invalid or was issued for different filters.", "continuationToken",
        "invalid_continuation_token");

public record EffectiveAtInFuture()
    : BadRequestError("effectiveAt cannot be in the future."), IPartnershipError
{
    public string Code => "effective_at_in_future";
}

public record OrganizationNotFound() : NotFoundError("Organization not found."), IPartnershipError
{
    public string Code => "not_found";
}

public record PartnershipNotFound() : NotFoundError("Partnership not found."), IPartnershipError
{
    public string Code => "not_found";
}

public record EntitlementNotFound() : NotFoundError("Entitlement not found."), IPartnershipError
{
    public string Code => "not_found";
}

public record ReconciliationExportNotFound()
    : NotFoundError("Reconciliation export not found."), IPartnershipError
{
    public string Code => "not_found";
}

public record PartnershipAlreadyExists()
    : ConflictError("This organization already has a partnership."), IPartnershipError
{
    public string Code => "partnership_already_exists";
}

public record PartnershipNotActive() : ConflictError("The partnership is not active."), IPartnershipError
{
    public string Code => "partnership_not_active";
}

public record EntitlementConcurrentlyModified()
    : ConflictError("The entitlement changed while this request was being processed. Read it again and retry."),
      IPartnershipError
{
    public string Code => "entitlement_conflict";
}

public record IllegalEntitlementTransition()
    : ConflictError("The entitlement cannot make this transition from its current state."), IPartnershipError
{
    public string Code => "illegal_transition";
}

public record EntitlementNotResumable()
    : ConflictError("The entitlement has no held binding to resume, or its resume window has expired."),
      IPartnershipError, IPartnershipBindingFailure
{
    public string Code => "entitlement_not_resumable";
    public PartnershipEntitlementReason Reason => PartnershipEntitlementReason.ResumeWindowExpired;
}

public record EntitlementAlreadyBound()
    : ConflictError("The entitlement is already bound to an account."), IPartnershipError, IPartnershipBindingFailure
{
    public string Code => "already_bound";
    public PartnershipEntitlementReason Reason => PartnershipEntitlementReason.AlreadyBound;
}

public record EntitlementNotProvisioned()
    : NotFoundError("The entitlement has not been provisioned."), IPartnershipError, IPartnershipBindingFailure
{
    public string Code => "not_provisioned";
    public PartnershipEntitlementReason Reason => PartnershipEntitlementReason.NotProvisioned;
}
