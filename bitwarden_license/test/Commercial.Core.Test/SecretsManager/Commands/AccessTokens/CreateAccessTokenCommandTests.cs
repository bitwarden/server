using Bit.Commercial.Core.SecretsManager.Commands.AccessTokens;
using Bit.Core.Exceptions;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Helpers;
using NSubstitute;
using Xunit;

namespace Bit.Commercial.Core.Test.SecretsManager.Commands.AccessTokens;

[SutProviderCustomize]
public class CreateServiceAccountCommandTests
{
    [Theory]
    [BitAutoData]
    public async Task CreateAsync_NoServiceAccountId_ThrowsBadRequestException(
        SutProvider<CreateAccessTokenCommand> sutProvider, ApiKey data)
    {
        data.ServiceAccountId = null;

        await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.CreateAsync(data));

        await sutProvider.GetDependency<IApiKeyRepository>().DidNotReceiveWithAnyArgs().CreateAsync(default);
    }

    [Theory]
    [BitAutoData]
    public async Task CreateAsync_Success(SutProvider<CreateAccessTokenCommand> sutProvider, ApiKey data)
    {
        await sutProvider.Sut.CreateAsync(data);

        await sutProvider.GetDependency<IApiKeyRepository>().Received(1)
            .CreateAsync(Arg.Is(AssertHelper.AssertPropertyEqual(data)));
    }

    [Theory]
    [BitAutoData]
    public async Task CreateAsync_DecryptOnly_Success_GeneratesSecretAndHash(
        SutProvider<CreateAccessTokenCommand> sutProvider, ApiKey data)
    {
        data.Kind = ApiKeyKind.DecryptOnly;
        data.ClientSecretHash = null;

        var result = await sutProvider.Sut.CreateAsync(data);

        Assert.False(string.IsNullOrEmpty(result.ClientSecret));
        Assert.False(string.IsNullOrEmpty(data.ClientSecretHash));
        await sutProvider.GetDependency<IApiKeyRepository>().Received(1)
            .CreateAsync(Arg.Is<ApiKey>(k => k.Kind == ApiKeyKind.DecryptOnly));
    }

    [Theory]
    [BitAutoData]
    public async Task CreateAsync_DecryptOnly_MissingPayloadOrKey_ThrowsBadRequestException(
        SutProvider<CreateAccessTokenCommand> sutProvider, ApiKey data)
    {
        data.Kind = ApiKeyKind.DecryptOnly;

        foreach (var (payload, key) in new[] { (null, "key"), ("", "key"), ("payload", null), ("payload", "") })
        {
            data.EncryptedPayload = payload;
            data.Key = key;

            await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.CreateAsync(data));
        }

        await sutProvider.GetDependency<IApiKeyRepository>().DidNotReceiveWithAnyArgs().CreateAsync(default);
    }
}
