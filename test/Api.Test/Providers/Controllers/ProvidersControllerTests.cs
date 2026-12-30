using Bit.Api.Providers.Controllers;
using Bit.Api.Providers.Models.Request;
using Bit.Core.AdminConsole.Entities.Provider;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.AdminConsole.Services;
using Bit.Core.Billing.Payment.Models;
using Bit.CurrentUser;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.Providers.Controllers;

[ControllerCustomize(typeof(ProvidersController))]
[SutProviderCustomize]
public class ProvidersControllerTests
{
    [Theory]
    [BitAutoData]
    public async Task Setup_PassesCallerIdToService(Provider provider, ProviderSetupRequestModel model, Guid userId,
        SutProvider<ProvidersController> sutProvider)
    {
        model.PaymentMethod.Type = "card";
        sutProvider.GetDependency<ICurrentUserContext>().UserId.Returns(userId);
        sutProvider.GetDependency<IProviderRepository>().GetByIdAsync(provider.Id).Returns(provider);
        sutProvider.GetDependency<IProviderService>()
            .CompleteSetupAsync(default, default, default, default, default, default)
            .ReturnsForAnyArgs(provider);

        await sutProvider.Sut.Setup(provider.Id, model);

        await sutProvider.GetDependency<IProviderService>().Received(1).CompleteSetupAsync(
            provider, userId, model.Token, model.Key, Arg.Any<TokenizedPaymentMethod>(), Arg.Any<BillingAddress>());
    }
}
