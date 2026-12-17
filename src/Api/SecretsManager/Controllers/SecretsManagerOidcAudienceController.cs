#nullable enable

using Bit.Api.SecretsManager.Models.Response;
using Bit.Core;
using Bit.Core.Context;
using Bit.Core.Exceptions;
using Bit.Core.Settings;
using Bitwarden.Server.Sdk.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bit.Api.SecretsManager.Controllers;

/// <summary>
/// Exposes the audience the OIDC token exchange accepts, so admins copy it rather than choose their own.
/// </summary>
[Authorize("secrets")]
[RequireFeature(FeatureFlagKeys.SmOidcWorkloadIdentity)]
[Route("organizations/{organizationId}/secrets-manager/oidc-audience")]
public class SecretsManagerOidcAudienceController : Controller
{
    private readonly GlobalSettings _globalSettings;
    private readonly ICurrentContext _currentContext;

    public SecretsManagerOidcAudienceController(GlobalSettings globalSettings, ICurrentContext currentContext)
    {
        _globalSettings = globalSettings;
        _currentContext = currentContext;
    }

    /// <summary>Cloud only. Any member with Secrets Manager access in the organization may read it.</summary>
    [HttpGet]
    public SecretsManagerOidcAudienceResponseModel Get([FromRoute] Guid organizationId)
    {
        if (_globalSettings.SelfHosted || !_currentContext.AccessSecretsManager(organizationId))
        {
            throw new NotFoundException();
        }

        return new SecretsManagerOidcAudienceResponseModel(
            _globalSettings.SecretsManagerOidc.ResolveAudience(_globalSettings.BaseServiceUri.Identity));
    }
}
