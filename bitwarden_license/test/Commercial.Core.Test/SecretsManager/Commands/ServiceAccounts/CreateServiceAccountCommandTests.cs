using Bit.Commercial.Core.SecretsManager.Commands.ServiceAccounts;
using Bit.Core.Auth.Identity;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Helpers;
using NSubstitute;
using Xunit;

namespace Bit.Commercial.Core.Test.SecretsManager.Commands.ServiceAccounts;

[SutProviderCustomize]
public class CreateServiceAccountCommandTests
{
    [Theory]
    [BitAutoData]
    public async Task CreateAsync_CallsCreate(ServiceAccount data,
        Guid userId,
        SutProvider<CreateServiceAccountCommand> sutProvider)
    {
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByOrganizationAsync(Arg.Any<Guid>(), Arg.Any<Guid>())
            .Returns(new OrganizationUser() { Id = userId });

        sutProvider.GetDependency<IServiceAccountRepository>()
            .CreateAsync(Arg.Any<ServiceAccount>())
            .Returns(data);

        await sutProvider.Sut.CreateAsync(data, userId);

        await sutProvider.GetDependency<IServiceAccountRepository>().Received(1)
            .CreateAsync(Arg.Is(AssertHelper.AssertPropertyEqual(data)));
    }

    [Theory]
    [BitAutoData]
    public async Task CreateAsync_LogsUserAddedEvent_WithUserIdAsActorAndOrganizationUserIdAsMember(
        ServiceAccount data,
        Guid userId,
        Guid organizationUserId,
        SutProvider<CreateServiceAccountCommand> sutProvider)
    {
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByOrganizationAsync(Arg.Any<Guid>(), Arg.Any<Guid>())
            .Returns(new OrganizationUser() { Id = organizationUserId, UserId = userId });

        sutProvider.GetDependency<IServiceAccountRepository>()
            .CreateAsync(Arg.Any<ServiceAccount>())
            .Returns(data);

        await sutProvider.Sut.CreateAsync(data, userId);

        // The acting user is the User.Id, not the OrganizationUser.Id; the member being added is
        // identified by the OrganizationUser.Id on the access policy.
        await sutProvider.GetDependency<IEventService>().Received(1)
            .LogServiceAccountPeopleEventAsync(
                userId,
                Arg.Is<UserServiceAccountAccessPolicy>(p =>
                    p.OrganizationUserId == organizationUserId && p.GrantedServiceAccountId == data.Id),
                EventType.ServiceAccount_UserAdded,
                Arg.Any<IdentityClientType>());
        await sutProvider.GetDependency<IEventService>().DidNotReceive()
            .LogServiceAccountPeopleEventAsync(
                organizationUserId,
                Arg.Any<UserServiceAccountAccessPolicy>(),
                Arg.Any<EventType>(),
                Arg.Any<IdentityClientType>());
    }
}
