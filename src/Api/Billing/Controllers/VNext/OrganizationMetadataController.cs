using Bit.Api.AdminConsole.Authorization.Requirements;
using Bit.Api.Billing.Attributes;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Organizations.Queries;
using Bit.Core.Utilities;
using Bit.OrganizationAuthorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Bit.Api.Billing.Controllers.VNext;

/// <summary>
/// Serves the organization billing metadata route outside <see cref="BaseBillingController"/> so the route isn't
/// refused by <see cref="Core.Billing.Filters.RequirePaymentProcessorAttribute"/>. The web Members page needs it in
/// deployments without a payment processor.
/// </summary>
[Authorize("Application")]
[Route("organizations/{organizationId:guid}/billing/vnext")]
[SelfHosted(NotSelfHostedOnly = true)]
public class OrganizationMetadataController(
    IGetOrganizationMetadataQuery getOrganizationMetadataQuery) : Controller
{
    [Authorize<MemberOrProviderRequirement>]
    [HttpGet("metadata")]
    [InjectOrganization]
    public async Task<IResult> GetMetadataAsync(
        [BindNever] Organization organization)
    {
        var metadata = await getOrganizationMetadataQuery.Run(organization);

        if (metadata == null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(metadata);
    }
}
