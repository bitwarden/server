using Bit.Core.AdminConsole.Entities;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Repositories;
using Bit.Identity.IdentityServer.ClientProviders;
using NSubstitute;
using Xunit;

namespace Bit.Identity.Test.IdentityServer.ClientProviders;

public class ApiKeyServiceAccountLoaderTests
{
    private readonly IApiKeyRepository _apiKeyRepository = Substitute.For<IApiKeyRepository>();
    private readonly IOrganizationRepository _organizationRepository = Substitute.For<IOrganizationRepository>();
    private readonly ApiKeyServiceAccountLoader _sut;

    public ApiKeyServiceAccountLoaderTests()
    {
        _sut = new ApiKeyServiceAccountLoader(_apiKeyRepository, _organizationRepository);
    }

    [Fact]
    public async Task LoadAsync_ValidKey_ReturnsDetails()
    {
        var key = Setup();

        var result = await _sut.LoadAsync(key.Id, ApiKeyKind.AccessToken);

        Assert.Same(key, result);
    }

    [Fact]
    public async Task LoadAsync_DecryptOnlyKeyRequestedAsDecryptOnly_ReturnsDetails()
    {
        var key = Setup(kind: ApiKeyKind.DecryptOnly);

        Assert.Same(key, await _sut.LoadAsync(key.Id, ApiKeyKind.DecryptOnly));
    }

    [Fact]
    public async Task LoadAsync_DecryptOnlyKeyRequestedAsAccessToken_ReturnsNull()
    {
        var key = Setup(kind: ApiKeyKind.DecryptOnly);

        Assert.Null(await _sut.LoadAsync(key.Id, ApiKeyKind.AccessToken));
    }

    [Fact]
    public async Task LoadAsync_AccessTokenKeyRequestedAsDecryptOnly_ReturnsNull()
    {
        var key = Setup(kind: ApiKeyKind.AccessToken);

        Assert.Null(await _sut.LoadAsync(key.Id, ApiKeyKind.DecryptOnly));
    }

    [Theory]
    [InlineData(ApiKeyKind.AccessToken)]
    [InlineData(ApiKeyKind.DecryptOnly)]
    public async Task LoadKeyAsync_AnyKind_ReturnsKeyWithoutReadingOrganization(ApiKeyKind kind)
    {
        var key = Setup(kind: kind);

        Assert.Same(key, await _sut.LoadKeyAsync(key.Id));
        await _apiKeyRepository.Received(1).GetDetailsByIdAsync(key.Id);
        await _organizationRepository.DidNotReceiveWithAnyArgs().GetByIdAsync(default);
    }

    [Fact]
    public async Task LoadKeyAsync_UnknownKey_ReturnsNull()
    {
        Assert.Null(await _sut.LoadKeyAsync(Guid.NewGuid()));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task IsOrganizationUsableAsync_ChecksSecretsManagerAndEnabled(bool useSm, bool enabled, bool expected)
    {
        var id = Guid.NewGuid();
        _organizationRepository.GetByIdAsync(id).Returns(new Organization { Id = id, UseSecretsManager = useSm, Enabled = enabled });

        Assert.Equal(expected, await _sut.IsOrganizationUsableAsync(id));
    }

    [Fact]
    public async Task IsOrganizationUsableAsync_MissingOrganization_ReturnsFalse()
    {
        Assert.False(await _sut.IsOrganizationUsableAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task LoadAsync_UnknownKey_ReturnsNull()
    {
        Assert.Null(await _sut.LoadAsync(Guid.NewGuid(), ApiKeyKind.AccessToken));
    }

    [Fact]
    public async Task LoadAsync_ExpiredKey_ReturnsNull()
    {
        var key = Setup(expireAt: DateTime.UtcNow.AddMinutes(-1));

        Assert.Null(await _sut.LoadAsync(key.Id, ApiKeyKind.AccessToken));
    }

    [Fact]
    public async Task LoadAsync_NullClientSecretHash_ReturnsNull()
    {
        var key = Setup(clientSecretHash: null);

        Assert.Null(await _sut.LoadAsync(key.Id, ApiKeyKind.AccessToken));
    }

    [Fact]
    public async Task LoadAsync_NullEncryptedPayload_ReturnsNull()
    {
        var key = Setup(encryptedPayload: null);

        Assert.Null(await _sut.LoadAsync(key.Id, ApiKeyKind.AccessToken));
    }

    [Fact]
    public async Task LoadAsync_DecryptOnlyNullClientSecretHash_ReturnsNull()
    {
        var key = Setup(clientSecretHash: null, kind: ApiKeyKind.DecryptOnly);

        Assert.Null(await _sut.LoadAsync(key.Id, ApiKeyKind.DecryptOnly));
    }

    [Fact]
    public async Task LoadAsync_DecryptOnlyNullEncryptedPayload_ReturnsNull()
    {
        var key = Setup(encryptedPayload: null, kind: ApiKeyKind.DecryptOnly);

        Assert.Null(await _sut.LoadAsync(key.Id, ApiKeyKind.DecryptOnly));
    }

    [Fact]
    public async Task LoadAsync_DecryptOnlyNoServiceAccount_ReturnsNull()
    {
        var key = Setup(noServiceAccount: true, kind: ApiKeyKind.DecryptOnly);

        Assert.Null(await _sut.LoadAsync(key.Id, ApiKeyKind.DecryptOnly));
    }

    [Fact]
    public async Task LoadAsync_NoServiceAccount_ReturnsNull()
    {
        var key = Setup(noServiceAccount: true);

        Assert.Null(await _sut.LoadAsync(key.Id, ApiKeyKind.AccessToken));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task LoadAsync_OrganizationNotUsable_ReturnsNull(bool useSecretsManager, bool enabled)
    {
        var key = Setup(useSecretsManager: useSecretsManager, enabled: enabled);

        Assert.Null(await _sut.LoadAsync(key.Id, ApiKeyKind.AccessToken));
    }

    [Fact]
    public async Task LoadAsync_MissingOrganization_ReturnsNull()
    {
        var key = Setup(orgExists: false);

        Assert.Null(await _sut.LoadAsync(key.Id, ApiKeyKind.AccessToken));
    }

    private ServiceAccountApiKeyDetails Setup(Guid? serviceAccountId = null, bool noServiceAccount = false,
        DateTime? expireAt = null, string? clientSecretHash = "hash", string? encryptedPayload = "payload",
        bool useSecretsManager = true, bool enabled = true, bool orgExists = true,
        ApiKeyKind kind = ApiKeyKind.AccessToken)
    {
        var organizationId = Guid.NewGuid();
        var key = new ServiceAccountApiKeyDetails
        {
            Id = Guid.NewGuid(),
            ServiceAccountId = serviceAccountId ?? (noServiceAccount ? null : Guid.NewGuid()),
            ServiceAccountOrganizationId = organizationId,
            Name = "api-key",
            ClientSecretHash = clientSecretHash,
            Scope = "[\"api.secrets\"]",
            EncryptedPayload = encryptedPayload!,
            Key = "key",
            Kind = kind,
            ExpireAt = expireAt,
        };
        _apiKeyRepository.GetDetailsByIdAsync(key.Id).Returns(key);
        if (orgExists)
        {
            _organizationRepository.GetByIdAsync(organizationId)
                .Returns(new Organization { Id = organizationId, UseSecretsManager = useSecretsManager, Enabled = enabled });
        }
        return key;
    }
}
