using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Queries;
using Bit.Core.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.KeyManagement.Queries;

[SutProviderCustomize]
public class KeyConnectorConfirmationDetailsQueryTests
{
    [Theory]
    [BitAutoData]
    public async Task Run_OrganizationNotFound_Throws(SutProvider<KeyConnectorConfirmationDetailsQuery> sutProvider,
        User user, string orgSsoIdentifier)
    {
        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Run(orgSsoIdentifier, user));

        await sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .ReceivedWithAnyArgs(0)
            .GetAsync(default, default(User)!);
    }

    [Theory]
    [BitAutoData]
    public async Task Run_OrganizationNotKeyConnector_Throws(
        SutProvider<KeyConnectorConfirmationDetailsQuery> sutProvider,
        User user, string orgSsoIdentifier, Organization org)
    {
        org.Identifier = orgSsoIdentifier;
        org.UseKeyConnector = false;
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdentifierAsync(orgSsoIdentifier).Returns(org);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Run(orgSsoIdentifier, user));

        await sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .ReceivedWithAnyArgs(0)
            .GetAsync(default, default(User)!);
    }

    [Theory]
    [BitAutoData]
    public async Task Run_OrganizationUserNotFound_Throws(SutProvider<KeyConnectorConfirmationDetailsQuery> sutProvider,
        User user, string orgSsoIdentifier
        , Organization org)
    {
        org.Identifier = orgSsoIdentifier;
        org.UseKeyConnector = true;
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdentifierAsync(orgSsoIdentifier).Returns(org);
        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(Arg.Any<Guid>(), Arg.Any<User>()).Returns(Task.FromResult<OrganizationUser>(null));

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Run(orgSsoIdentifier, user));

        await sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .Received(1)
            .GetAsync(org.Id, user);
    }

    [Theory]
    [BitAutoData]
    public async Task Run_Success(SutProvider<KeyConnectorConfirmationDetailsQuery> sutProvider, User user,
        string orgSsoIdentifier
        , Organization org, OrganizationUser orgUser)
    {
        org.Identifier = orgSsoIdentifier;
        org.UseKeyConnector = true;
        orgUser.OrganizationId = org.Id;
        orgUser.UserId = user.Id;

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdentifierAsync(orgSsoIdentifier).Returns(org);
        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>().GetAsync(org.Id, user)
            .Returns(orgUser);

        var result = await sutProvider.Sut.Run(orgSsoIdentifier, user);

        Assert.Equal(org.Name, result.OrganizationName);
        await sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .Received(1)
            .GetAsync(org.Id, user);
    }
}
