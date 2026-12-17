using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Repositories;

namespace Bit.Identity.IdentityServer.ClientProviders;

/// <summary>
/// Loads an API key and validates that it currently identifies a usable Secrets Manager service account.
/// </summary>
public interface IApiKeyServiceAccountLoader
{
    /// <summary>
    /// Reads the key once and returns its details when it is a structurally usable service-account credential
    /// (any kind), otherwise null. Does not read the organization, so it is cheap enough for unauthenticated
    /// client lookup. Callers branch on <see cref="ApiKey.Kind"/>. Every failure mode returns null so callers
    /// cannot distinguish them.
    /// </summary>
    Task<ServiceAccountApiKeyDetails?> LoadKeyAsync(Guid apiKeyId);

    /// <summary>
    /// Whether the organization currently has Secrets Manager enabled. Reads the organization.
    /// </summary>
    Task<bool> IsOrganizationUsableAsync(Guid organizationId);

    /// <summary>
    /// Returns the key's details when it is a live service-account credential of the requested kind whose
    /// organization is usable, otherwise null.
    /// </summary>
    /// <param name="apiKeyId">The API key id.</param>
    /// <param name="requiredKind">The key must be of exactly this kind. Any mismatch yields null.</param>
    Task<ServiceAccountApiKeyDetails?> LoadAsync(Guid apiKeyId, ApiKeyKind requiredKind);
}

public class ApiKeyServiceAccountLoader : IApiKeyServiceAccountLoader
{
    private readonly IApiKeyRepository _apiKeyRepository;
    private readonly IOrganizationRepository _organizationRepository;

    public ApiKeyServiceAccountLoader(IApiKeyRepository apiKeyRepository,
        IOrganizationRepository organizationRepository)
    {
        _apiKeyRepository = apiKeyRepository;
        _organizationRepository = organizationRepository;
    }

    public async Task<ServiceAccountApiKeyDetails?> LoadKeyAsync(Guid apiKeyId)
    {
        var apiKey = await _apiKeyRepository.GetDetailsByIdAsync(apiKeyId);

        // A key with no client secret hash, or no encrypted payload, is not a usable credential and must never
        // authenticate here. It fails exactly like an unknown key.
        if (apiKey == null
            || apiKey.ClientSecretHash == null
            || apiKey.EncryptedPayload == null
            || apiKey.ExpireAt <= DateTime.UtcNow)
        {
            return null;
        }

        // A non-service-account machine credential (e.g. a PAM access connector's) arrives here with
        // ServiceAccountOrganizationId defaulted. Match on the service-account id, not the type, and refuse
        // anything else; those credentials belong to their own provider.
        if (apiKey is not ServiceAccountApiKeyDetails { ServiceAccountId: not null } key)
        {
            return null;
        }

        // A decrypt-only key must be bound to a service account and carry a payload (checked above); this
        // also keeps the loader aligned with the table's check constraint.
        if (key.Kind == ApiKeyKind.DecryptOnly && !key.IsDecryptOnly())
        {
            return null;
        }

        return key;
    }

    public async Task<bool> IsOrganizationUsableAsync(Guid organizationId)
    {
        var org = await _organizationRepository.GetByIdAsync(organizationId);
        return org is { UseSecretsManager: true, Enabled: true };
    }

    public async Task<ServiceAccountApiKeyDetails?> LoadAsync(Guid apiKeyId, ApiKeyKind requiredKind)
    {
        var key = await LoadKeyAsync(apiKeyId);
        if (key == null || key.Kind != requiredKind)
        {
            return null;
        }

        return await IsOrganizationUsableAsync(key.ServiceAccountOrganizationId) ? key : null;
    }
}
