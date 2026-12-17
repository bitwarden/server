using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Enums;
using Xunit;

namespace Bit.Core.Test.SecretsManager.Entities;

public class ApiKeyTests
{
    [Fact]
    public void Kind_DefaultsToAccessToken()
    {
        Assert.Equal(ApiKeyKind.AccessToken, NewKey().Kind);
    }

    [Fact]
    public void IsDecryptOnly_AccessTokenKind_ReturnsFalse()
    {
        var apiKey = NewKey(ApiKeyKind.AccessToken, serviceAccountId: Guid.NewGuid());

        Assert.False(apiKey.IsDecryptOnly());
    }

    [Fact]
    public void IsDecryptOnly_DecryptOnlyKindWithServiceAccount_ReturnsTrue()
    {
        var apiKey = NewKey(ApiKeyKind.DecryptOnly, serviceAccountId: Guid.NewGuid());

        Assert.True(apiKey.IsDecryptOnly());
    }

    [Fact]
    public void IsDecryptOnly_DecryptOnlyKindWithoutServiceAccount_ReturnsFalse()
    {
        var apiKey = NewKey(ApiKeyKind.DecryptOnly, serviceAccountId: null);

        Assert.False(apiKey.IsDecryptOnly());
    }

    private static ApiKey NewKey(ApiKeyKind kind = ApiKeyKind.AccessToken, Guid? serviceAccountId = null) =>
        new()
        {
            Name = "key",
            Scope = "[]",
            EncryptedPayload = "payload",
            Key = "key",
            Kind = kind,
            ServiceAccountId = serviceAccountId,
        };
}
