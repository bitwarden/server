using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.AdminConsole.Context;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Entities.Provider;
using Bit.Core.AdminConsole.Models.Data.Provider;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Models.Data.Organizations;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Tools.Entities;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Helpers;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Services;

[SutProviderCustomize]
public class EventServiceTests
{
    public static IEnumerable<object[]> InstallationIdTestCases => TestCaseHelper.GetCombinationsOfMultipleLists(
        new object[] { Guid.NewGuid(), null },
        Enum.GetValues<EventType>().Select(e => (object)e)
    ).Select(p => p.ToArray());

    [Theory, BitAutoData]
    public async Task LogGroupEvent_LogsRequiredInfo(Group group, EventType eventType, DateTime date,
        Guid actingUserId, Guid providerId, string ipAddress, DeviceType deviceType, SutProvider<EventService> sutProvider)
    {
        var orgAbilities = new Dictionary<Guid, OrganizationAbility>()
        {
            { group.OrganizationId, new OrganizationAbility() { UseEvents = true, Enabled = true } }
        };
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>()).Returns(orgAbilities);
        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(actingUserId);
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns(ipAddress);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(deviceType);
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(Arg.Any<Guid>()).Returns(providerId);

        await sutProvider.Sut.LogGroupEventAsync(group, eventType, date);

        var expected = new List<IEvent>() {
            new EventMessage()
            {
                IpAddress = ipAddress,
                DeviceType = deviceType,
                OrganizationId = group.OrganizationId,
                GroupId = group.Id,
                Type = eventType,
                ActingUserId = actingUserId,
                ProviderId = providerId,
                Date = date,
                SystemUser = null
            }
        };

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(Arg.Is(AssertHelper.AssertPropertyEqual<IEvent>(expected, new[] { "IdempotencyId" })));
    }

    [Theory, BitAutoData]
    public async Task LogGroupEvent_WithEventSystemUser_LogsRequiredInfo(Group group, EventType eventType, EventSystemUser eventSystemUser, DateTime date,
        Guid actingUserId, Guid providerId, string ipAddress, DeviceType deviceType, SutProvider<EventService> sutProvider)
    {
        var orgAbilities = new Dictionary<Guid, OrganizationAbility>()
        {
            { group.OrganizationId, new OrganizationAbility() { UseEvents = true, Enabled = true } }
        };
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>()).Returns(orgAbilities);
        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(actingUserId);
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns(ipAddress);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(deviceType);
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(Arg.Any<Guid>()).Returns(providerId);

        await sutProvider.Sut.LogGroupEventAsync(group, eventType, eventSystemUser, date);

        var eventMessage = new EventMessage()
        {
            IpAddress = ipAddress,
            DeviceType = deviceType,
            OrganizationId = group.OrganizationId,
            GroupId = group.Id,
            Type = eventType,
            ActingUserId = actingUserId,
            ProviderId = providerId,
            Date = date,
            SystemUser = eventSystemUser
        };

        if (eventSystemUser is EventSystemUser.SCIM)
        {
            eventMessage.DeviceType = DeviceType.Server;
        }

        var expected = new List<IEvent>() {
            eventMessage
        };

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(Arg.Is(AssertHelper.AssertPropertyEqual<IEvent>(expected, new[] { "IdempotencyId" })));
    }

    [Theory]
    [BitMemberAutoData(nameof(InstallationIdTestCases))]
    public async Task LogOrganizationEvent_ProvidesInstallationId(Guid? installationId, EventType eventType,
        Organization organization, SutProvider<EventService> sutProvider)
    {
        organization.Enabled = true;
        organization.UseEvents = true;

        sutProvider.GetDependency<ICurrentContext>().InstallationId.Returns(installationId);

        await sutProvider.Sut.LogOrganizationEventAsync(organization, eventType);

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateAsync(Arg.Is<IEvent>(e =>
            e.OrganizationId == organization.Id &&
            e.Type == eventType &&
            e.InstallationId == installationId));
    }

    [Theory, BitAutoData]
    public async Task LogOrganizationEvent_WithAbility_LogsRequiredInfo(OrganizationAbility organizationAbility,
        EventType eventType, DateTime date, Guid actingUserId, Guid providerId, SutProvider<EventService> sutProvider)
    {
        // Arrange
        organizationAbility.Enabled = true;
        organizationAbility.UseEvents = true;

        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(actingUserId);
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(Arg.Any<Guid>()).Returns(providerId);

        // Act
        await sutProvider.Sut.LogOrganizationEventAsync(organizationAbility, eventType, date);

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateAsync(Arg.Is<IEvent>(e =>
            e.OrganizationId == organizationAbility.Id &&
            e.Type == eventType &&
            e.ActingUserId == actingUserId &&
            e.ProviderId == providerId &&
            e.Date == date));
    }

    [Theory]
    [BitMemberAutoData(nameof(InstallationIdTestCases))]
    public async Task LogOrganizationEvent_WithAbility_ProvidesInstallationId(Guid? installationId, EventType eventType,
        OrganizationAbility organizationAbility, SutProvider<EventService> sutProvider)
    {
        // Arrange
        organizationAbility.Enabled = true;
        organizationAbility.UseEvents = true;

        sutProvider.GetDependency<ICurrentContext>().InstallationId.Returns(installationId);

        // Act
        await sutProvider.Sut.LogOrganizationEventAsync(organizationAbility, eventType);

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateAsync(Arg.Is<IEvent>(e =>
            e.OrganizationId == organizationAbility.Id &&
            e.Type == eventType &&
            e.InstallationId == installationId));
    }

    [Theory]
    [BitAutoData(false, true)]
    [BitAutoData(true, false)]
    [BitAutoData(false, false)]
    public async Task LogOrganizationEvent_WithAbility_WhenOrgDoesNotHaveAbility_DoesNotLog(
        bool enabled, bool useEvents, OrganizationAbility organizationAbility, EventType eventType,
        SutProvider<EventService> sutProvider)
    {
        // Arrange
        organizationAbility.Enabled = enabled;
        organizationAbility.UseEvents = useEvents;

        // Act
        await sutProvider.Sut.LogOrganizationEventAsync(organizationAbility, eventType);

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().DidNotReceiveWithAnyArgs().CreateAsync(default);
    }

    [Theory, BitAutoData]
    public async Task LogOrganizationEvent_WithEventSystemUser_LogsRequiredInfo(Organization organization, EventType eventType,
        EventSystemUser eventSystemUser, DateTime date, Guid providerId, SutProvider<EventService> sutProvider)
    {
        organization.Enabled = true;
        organization.UseEvents = true;

        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(Arg.Any<Guid>()).Returns(providerId);

        await sutProvider.Sut.LogOrganizationEventAsync(organization, eventType, eventSystemUser, date);

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateAsync(Arg.Is<IEvent>(e =>
            e.OrganizationId == organization.Id &&
            e.Type == eventType &&
            e.SystemUser == eventSystemUser &&
            e.DeviceType == DeviceType.Server &&
            e.Date == date &&
            e.ProviderId == providerId));
    }

    [Theory, BitAutoData]
    public async Task LogOrganizationUserEvent_LogsRequiredInfo(OrganizationUser orgUser, EventType eventType, DateTime date,
        Guid actingUserId, Guid providerId, string ipAddress, DeviceType deviceType, SutProvider<EventService> sutProvider)
    {
        var orgAbilities = new Dictionary<Guid, OrganizationAbility>()
        {
            {orgUser.OrganizationId, new OrganizationAbility() { UseEvents = true, Enabled = true } }
        };
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>()).Returns(orgAbilities);
        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(actingUserId);
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns(ipAddress);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(deviceType);
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(Arg.Any<Guid>()).Returns(providerId);

        await sutProvider.Sut.LogOrganizationUserEventAsync(orgUser, eventType, date);

        var expected = new List<IEvent>() {
            new EventMessage()
            {
                IpAddress = ipAddress,
                DeviceType = deviceType,
                OrganizationId = orgUser.OrganizationId,
                UserId = orgUser.UserId,
                OrganizationUserId = orgUser.Id,
                ProviderId = providerId,
                Type = eventType,
                ActingUserId = actingUserId,
                Date = date
            }
        };

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(Arg.Is(AssertHelper.AssertPropertyEqual<IEvent>(expected, new[] { "IdempotencyId" })));
    }

    [Theory, BitAutoData]
    public async Task LogOrganizationUserEvent_WithEventSystemUser_LogsRequiredInfo(OrganizationUser orgUser, EventType eventType, EventSystemUser eventSystemUser, DateTime date,
        Guid actingUserId, Guid providerId, string ipAddress, SutProvider<EventService> sutProvider)
    {
        var orgAbilities = new Dictionary<Guid, OrganizationAbility>()
        {
            {orgUser.OrganizationId, new OrganizationAbility() { UseEvents = true, Enabled = true } }
        };
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>()).Returns(orgAbilities);
        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(actingUserId);
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns(ipAddress);
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(Arg.Any<Guid>()).Returns(providerId);

        await sutProvider.Sut.LogOrganizationUserEventAsync(orgUser, eventType, eventSystemUser, date);

        var eventMessage = new EventMessage()
        {
            IpAddress = ipAddress,
            OrganizationId = orgUser.OrganizationId,
            UserId = orgUser.UserId,
            OrganizationUserId = orgUser.Id,
            ProviderId = providerId,
            Type = eventType,
            ActingUserId = actingUserId,
            Date = date,
            SystemUser = eventSystemUser
        };

        if (eventSystemUser is EventSystemUser.SCIM or EventSystemUser.ScheduledJob)
        {
            eventMessage.DeviceType = DeviceType.Server;
        }

        var expected = new List<IEvent>() {
            eventMessage
        };

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(Arg.Is(AssertHelper.AssertPropertyEqual<IEvent>(expected, new[] { "IdempotencyId" })));
    }

    [Theory]
    [BitAutoData(EventSystemUser.SCIM)]
    [BitAutoData(EventSystemUser.ScheduledJob)]
    public async Task LogOrganizationUserEvent_WithDevicelessSystemUser_ReportsServerDevice(EventSystemUser eventSystemUser,
        OrganizationUser orgUser, EventType eventType, SutProvider<EventService> sutProvider)
    {
        var orgAbilities = new Dictionary<Guid, OrganizationAbility>()
        {
            {orgUser.OrganizationId, new OrganizationAbility() { UseEvents = true, Enabled = true } }
        };
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>()).Returns(orgAbilities);

        await sutProvider.Sut.LogOrganizationUserEventAsync(orgUser, eventType, eventSystemUser);

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
            events.Single().DeviceType == DeviceType.Server &&
            events.Single().SystemUser == eventSystemUser));
    }

    [Theory, BitAutoData]
    public async Task LogProviderUserEvent_LogsRequiredInfo(ProviderUser providerUser, EventType eventType, DateTime date,
        Guid actingUserId, Guid providerId, string ipAddress, DeviceType deviceType, SutProvider<EventService> sutProvider)
    {
        var providerAbilities = new Dictionary<Guid, ProviderAbility>()
        {
            {providerUser.ProviderId, new ProviderAbility() { UseEvents = true, Enabled = true } }
        };
        sutProvider.GetDependency<IProviderAbilityCacheService>().GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>()).Returns(providerAbilities);
        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(actingUserId);
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns(ipAddress);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(deviceType);
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(Arg.Any<Guid>()).Returns(providerId);

        await sutProvider.Sut.LogProviderUserEventAsync(providerUser, eventType, date);

        var expected = new List<IEvent>() {
            new EventMessage()
            {
                IpAddress = ipAddress,
                DeviceType = deviceType,
                ProviderId = providerUser.ProviderId,
                UserId = providerUser.UserId,
                ProviderUserId = providerUser.Id,
                Type = eventType,
                ActingUserId = actingUserId,
                Date = date
            }
        };

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(Arg.Is(AssertHelper.AssertPropertyEqual<IEvent>(expected, new[] { "IdempotencyId" })));
    }

    [Theory, BitAutoData]
    public async Task LogCollectionEvent_LogsRequiredInfo(Collection collection, EventType eventType, DateTime date,
        Guid actingUserId, Guid providerId, string ipAddress, DeviceType deviceType, SutProvider<EventService> sutProvider)
    {
        // Arrange
        var orgAbilities = new Dictionary<Guid, OrganizationAbility>()
        {
            { collection.OrganizationId, new OrganizationAbility() { UseEvents = true, Enabled = true } }
        };
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>()).Returns(orgAbilities);
        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(actingUserId);
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns(ipAddress);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(deviceType);
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(Arg.Any<Guid>()).Returns(providerId);

        // Act
        await sutProvider.Sut.LogCollectionEventAsync(collection, eventType, date);

        // Assert
        var expected = new List<IEvent>()
        {
            new EventMessage()
            {
                IpAddress = ipAddress,
                DeviceType = deviceType,
                OrganizationId = collection.OrganizationId,
                CollectionId = collection.Id,
                Type = eventType,
                ActingUserId = actingUserId,
                ProviderId = providerId,
                Date = date
            }
        };

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(Arg.Is(AssertHelper.AssertPropertyEqual<IEvent>(expected, new[] { "IdempotencyId" })));
    }

    [Theory, BitAutoData]
    public async Task LogCollectionEvent_WhenEventsDisabled_DoesNotLog(Collection collection, EventType eventType,
        DateTime date, SutProvider<EventService> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>());

        // Act
        await sutProvider.Sut.LogCollectionEventAsync(collection, eventType, date);

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(e => !e.Any()));
    }

    [Theory, BitAutoData]
    public async Task LogPolicyEvent_LogsRequiredInfo(Policy policy, EventType eventType, DateTime date,
        Guid actingUserId, Guid providerId, string ipAddress, DeviceType deviceType, SutProvider<EventService> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(policy.OrganizationId)
            .Returns(new OrganizationAbility { UseEvents = true, Enabled = true });
        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(actingUserId);
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns(ipAddress);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(deviceType);
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(Arg.Any<Guid>()).Returns(providerId);

        // Act
        await sutProvider.Sut.LogPolicyEventAsync(policy, eventType, date);

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateAsync(Arg.Is<IEvent>(e =>
            e.OrganizationId == policy.OrganizationId &&
            e.PolicyId == policy.Id &&
            e.Type == eventType &&
            e.ActingUserId == actingUserId &&
            e.ProviderId == providerId &&
            e.Date == date));
    }

    [Theory, BitAutoData]
    public async Task LogPolicyEvent_WhenEventsDisabled_DoesNotLog(Policy policy, EventType eventType,
        DateTime date, SutProvider<EventService> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(policy.OrganizationId)
            .Returns(new OrganizationAbility { UseEvents = false, Enabled = true });

        // Act
        await sutProvider.Sut.LogPolicyEventAsync(policy, eventType, date);

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().DidNotReceiveWithAnyArgs().CreateAsync(default);
    }

    [Theory, BitAutoData]
    public async Task LogProviderOrganizationEventsAsync_LogsRequiredInfo(Provider provider, ICollection<ProviderOrganization> providerOrganizations, EventType eventType, DateTime date,
        Guid actingUserId, Guid providerId, string ipAddress, DeviceType deviceType, SutProvider<EventService> sutProvider)
    {
        foreach (var providerOrganization in providerOrganizations)
        {
            providerOrganization.ProviderId = provider.Id;
        }

        var providerAbilities = new Dictionary<Guid, ProviderAbility>()
        {
            { provider.Id, new ProviderAbility() { UseEvents = true, Enabled = true } }
        };
        sutProvider.GetDependency<IProviderAbilityCacheService>().GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>()).Returns(providerAbilities);
        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(actingUserId);
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns(ipAddress);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(deviceType);
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(Arg.Any<Guid>()).Returns(providerId);

        await sutProvider.Sut.LogProviderOrganizationEventsAsync(providerOrganizations.Select(po => (po, eventType, (DateTime?)date)));

        var expected = providerOrganizations.Select(po =>
            new EventMessage()
            {
                DeviceType = deviceType,
                IpAddress = ipAddress,
                ProviderId = provider.Id,
                ProviderOrganizationId = po.Id,
                Type = eventType,
                ActingUserId = actingUserId,
                Date = date
            }).ToList();

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(Arg.Is(AssertHelper.AssertPropertyEqual<IEvent>(expected, new[] { "IdempotencyId" })));
    }

    [Theory, BitAutoData]
    public async Task LogProviderOrganizationEventAsync_WithDetails_WritesDetails(Provider provider,
        ProviderOrganization providerOrganization, EventType eventType, string details,
        SutProvider<EventService> sutProvider)
    {
        providerOrganization.ProviderId = provider.Id;
        sutProvider.GetDependency<IProviderAbilityCacheService>().GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>
            {
                { provider.Id, new ProviderAbility() { UseEvents = true, Enabled = true } }
            });

        await sutProvider.Sut.LogProviderOrganizationEventAsync(providerOrganization, eventType, details: details);

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(
            Arg.Is<IEnumerable<IEvent>>(events => events.Single().Details == details));
    }

    [Theory, BitAutoData]
    public async Task LogProviderOrganizationEventAsync_DetailsAtMaxLength_WritesDetails(Provider provider,
        ProviderOrganization providerOrganization, EventType eventType, SutProvider<EventService> sutProvider)
    {
        var details = new string('a', Event.DetailsMaxLength);
        providerOrganization.ProviderId = provider.Id;
        sutProvider.GetDependency<IProviderAbilityCacheService>().GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>
            {
                { provider.Id, new ProviderAbility() { UseEvents = true, Enabled = true } }
            });

        await sutProvider.Sut.LogProviderOrganizationEventAsync(providerOrganization, eventType, details: details);

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(
            Arg.Is<IEnumerable<IEvent>>(events => events.Single().Details == details));
    }

    [Theory, BitAutoData]
    public async Task LogProviderOrganizationEventAsync_DetailsTooLong_ThrowsAndWritesNothing(Provider provider,
        ProviderOrganization providerOrganization, EventType eventType, SutProvider<EventService> sutProvider)
    {
        var details = new string('a', Event.DetailsMaxLength + 1);
        providerOrganization.ProviderId = provider.Id;
        sutProvider.GetDependency<IProviderAbilityCacheService>().GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>
            {
                { provider.Id, new ProviderAbility() { UseEvents = true, Enabled = true } }
            });

        await Assert.ThrowsAsync<ArgumentException>(() =>
            sutProvider.Sut.LogProviderOrganizationEventAsync(providerOrganization, eventType, details: details));

        await sutProvider.GetDependency<IEventWriteService>().DidNotReceiveWithAnyArgs().CreateManyAsync(default);
    }

    [Theory, BitAutoData]
    public async Task LogProviderOrganizationEventAsync_WithoutDetails_WritesNullDetails(Provider provider,
        ProviderOrganization providerOrganization, EventType eventType, SutProvider<EventService> sutProvider)
    {
        providerOrganization.ProviderId = provider.Id;
        sutProvider.GetDependency<IProviderAbilityCacheService>().GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>
            {
                { provider.Id, new ProviderAbility() { UseEvents = true, Enabled = true } }
            });

        await sutProvider.Sut.LogProviderOrganizationEventAsync(providerOrganization, eventType);

        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateManyAsync(
            Arg.Is<IEnumerable<IEvent>>(events => events.Single().Details == null));
    }

    [Theory, BitAutoData]
    public async Task LogUserEvent_IncludeAcceptedStatusOrgs_AcceptedOrgUser_CreatesOrgScopedEvent(
        Guid userId, EventType eventType, OrganizationUser orgUser, SutProvider<EventService> sutProvider)
    {
        orgUser.UserId = userId;
        orgUser.Status = OrganizationUserStatusType.Accepted;

        var orgAbilities = new Dictionary<Guid, OrganizationAbility>
        {
            { orgUser.OrganizationId, new OrganizationAbility { UseEvents = true, Enabled = true } }
        };

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(orgAbilities);
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>());
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyByUserAsync(userId)
            .Returns(new List<OrganizationUser> { orgUser });
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderMembershipAsync(Arg.Any<IProviderUserRepository>(), userId)
            .Returns(new List<CurrentContextProvider>());

        await sutProvider.Sut.LogUserEventAsync(userId, eventType, includeAcceptedStatusOrgs: true);

        await sutProvider.GetDependency<IEventWriteService>()
            .Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
                events.Count() == 2
                && events.Any(e => e.OrganizationId == null && e.UserId == userId && e.Type == eventType)
                && events.Any(e => e.OrganizationId == orgUser.OrganizationId && e.UserId == userId && e.Type == eventType)));
    }

    [Theory, BitAutoData]
    public async Task LogSendAccessEvent_AppliesPerOrgContext_BaseRowKeepsOwner(
        Guid ownerUserId, Guid accessorUserId, Guid sendId,
        Guid memberOrgId, Guid claimedOrgId, Guid externalOrgId, SutProvider<EventService> sutProvider)
    {
        var type = EventType.Send_Accessed_Text;

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                { memberOrgId, new OrganizationAbility { UseEvents = true, Enabled = true } },
                { claimedOrgId, new OrganizationAbility { UseEvents = true, Enabled = true } },
                { externalOrgId, new OrganizationAbility { UseEvents = true, Enabled = true } },
            });
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>());
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationMembershipAsync(Arg.Any<IOrganizationUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextOrganization>
            {
                new() { Id = memberOrgId },
                new() { Id = claimedOrgId },
                new() { Id = externalOrgId },
            });
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderMembershipAsync(Arg.Any<IProviderUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextProvider>());

        var context = new Dictionary<Guid, SendAccessEventOrgContext>
        {
            { memberOrgId, new SendAccessEventOrgContext(accessorUserId, null) },
            { claimedOrgId, new SendAccessEventOrgContext(null, "example.com") },
            // externalOrgId intentionally has no entry -> External.
        };

        await sutProvider.Sut.LogSendEventAsync(ownerUserId, sendId, type, context);

        await sutProvider.GetDependency<IEventWriteService>()
            .Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
                events.Count() == 4
                && events.All(e => e.Type == type && e.SendId == sendId)
                // Base user-only row: owner is the actor, no domain.
                && events.Any(e => e.OrganizationId == null && e.ActingUserId == ownerUserId && e.DomainName == null)
                // Member accessor org row.
                && events.Any(e => e.OrganizationId == memberOrgId && e.ActingUserId == accessorUserId && e.DomainName == null)
                // Claimed-domain org row.
                && events.Any(e => e.OrganizationId == claimedOrgId && e.ActingUserId == null && e.DomainName == "example.com")
                // External org row (no context entry): no accessor, no domain.
                && events.Any(e => e.OrganizationId == externalOrgId && e.ActingUserId == null && e.DomainName == null)));
    }

    [Theory, BitAutoData]
    public async Task LogSendAccessEvent_EmptyContext_RecordsSendIdAndRendersExternal(
        Guid ownerUserId, Guid sendId, Guid orgId, SutProvider<EventService> sutProvider)
    {
        var type = EventType.Send_Accessed_File;

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                { orgId, new OrganizationAbility { UseEvents = true, Enabled = true } }
            });
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>());
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationMembershipAsync(Arg.Any<IOrganizationUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextOrganization> { new() { Id = orgId } });
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderMembershipAsync(Arg.Any<IProviderUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextProvider>());

        await sutProvider.Sut.LogSendEventAsync(ownerUserId, sendId, type,
            new Dictionary<Guid, SendAccessEventOrgContext>());

        await sutProvider.GetDependency<IEventWriteService>()
            .Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
                events.Count() == 2
                && events.All(e => e.Type == type && e.SendId == sendId)
                && events.Any(e => e.OrganizationId == null && e.ActingUserId == ownerUserId)
                && events.Any(e => e.OrganizationId == orgId && e.ActingUserId == null && e.DomainName == null)));
    }

    [Theory, BitAutoData]
    public async Task LogSendEvent_NoContext_AttributesOrgRowsToOwner(
        Guid ownerUserId, Guid sendId, Guid orgId, SutProvider<EventService> sutProvider)
    {
        // Create/edit/delete Send events pass no org context -> the owner is the actor on every row
        // (Member column shows the owner), and the Send id is still recorded.
        var type = EventType.Send_Created_Text_WithEmailVerification;

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                { orgId, new OrganizationAbility { UseEvents = true, Enabled = true } }
            });
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>());
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationMembershipAsync(Arg.Any<IOrganizationUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextOrganization> { new() { Id = orgId } });
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderMembershipAsync(Arg.Any<IProviderUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextProvider>());

        await sutProvider.Sut.LogSendEventAsync(ownerUserId, sendId, type);

        await sutProvider.GetDependency<IEventWriteService>()
            .Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
                events.Count() == 2
                && events.All(e => e.Type == type && e.SendId == sendId && e.ActingUserId == ownerUserId && e.DomainName == null)
                && events.Any(e => e.OrganizationId == null)
                && events.Any(e => e.OrganizationId == orgId)));
    }

    [Theory, BitAutoData]
    public async Task LogSendEvent_NoContext_NullDeviceType_DefaultsToServer(
        Guid ownerUserId, Guid sendId, Guid orgId, SutProvider<EventService> sutProvider)
    {
        // Create/edit/delete Send events (no org context) can be triggered by a server-to-server
        // callback with no Device-Type header (e.g. the Azure blob-upload confirmation webhook).
        // Report Server rather than leaving these rows attributed to an unknown client.
        var type = EventType.Send_Edited_File;

        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns((DeviceType?)null);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                { orgId, new OrganizationAbility { UseEvents = true, Enabled = true } }
            });
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>());
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationMembershipAsync(Arg.Any<IOrganizationUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextOrganization> { new() { Id = orgId } });
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderMembershipAsync(Arg.Any<IProviderUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextProvider>());

        await sutProvider.Sut.LogSendEventAsync(ownerUserId, sendId, type);

        await sutProvider.GetDependency<IEventWriteService>()
            .Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
                events.Count() == 2
                && events.All(e => e.DeviceType == DeviceType.Server)));
    }

    [Theory, BitAutoData]
    public async Task LogSendAccessEvent_NullDeviceType_StaysUnattributed(
        Guid ownerUserId, Guid sendId, Guid orgId, SutProvider<EventService> sutProvider)
    {
        // Access events (org context present) come from real client requests, including anonymous
        // public-link access, so a null Device-Type here is a genuine unknown client, not a
        // server-to-server callback. The Server default must not apply.
        var type = EventType.Send_Accessed_Text;

        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns((DeviceType?)null);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>
            {
                { orgId, new OrganizationAbility { UseEvents = true, Enabled = true } }
            });
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>());
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationMembershipAsync(Arg.Any<IOrganizationUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextOrganization> { new() { Id = orgId } });
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderMembershipAsync(Arg.Any<IProviderUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextProvider>());

        await sutProvider.Sut.LogSendEventAsync(ownerUserId, sendId, type,
            new Dictionary<Guid, SendAccessEventOrgContext>());

        await sutProvider.GetDependency<IEventWriteService>()
            .Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
                events.Count() == 2
                && events.All(e => e.DeviceType == null)));
    }

    [Theory, BitAutoData]
    public async Task LogSendEvent_AccessEvent_ProviderRowIsExternalNotOwner(
        Guid ownerUserId, Guid sendId, Guid providerId, SutProvider<EventService> sutProvider)
    {
        // The provider's event log must not credit the owner for a Send access (the owner did not
        // access it). With access context present, the provider row is External (no attribution).
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>());
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>
            {
                { providerId, new ProviderAbility { UseEvents = true, Enabled = true } }
            });
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationMembershipAsync(Arg.Any<IOrganizationUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextOrganization>());
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderMembershipAsync(Arg.Any<IProviderUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextProvider> { new() { Id = providerId } });

        await sutProvider.Sut.LogSendEventAsync(ownerUserId, sendId, EventType.Send_Accessed_Text,
            new Dictionary<Guid, SendAccessEventOrgContext>());

        await sutProvider.GetDependency<IEventWriteService>()
            .Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
                events.Count() == 2
                && events.All(e => e.SendId == sendId)
                && events.Any(e => e.OrganizationId == null && e.ProviderId == null && e.ActingUserId == ownerUserId)
                && events.Any(e => e.ProviderId == providerId && e.ActingUserId == null)));
    }

    [Theory, BitAutoData]
    public async Task LogSendEvent_NoContext_ProviderRowKeepsOwner(
        Guid ownerUserId, Guid sendId, Guid providerId, SutProvider<EventService> sutProvider)
    {
        // Create/edit/delete (no context): the owner did perform the action, so the provider row keeps them.
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>());
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>
            {
                { providerId, new ProviderAbility { UseEvents = true, Enabled = true } }
            });
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationMembershipAsync(Arg.Any<IOrganizationUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextOrganization>());
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderMembershipAsync(Arg.Any<IProviderUserRepository>(), ownerUserId)
            .Returns(new List<CurrentContextProvider> { new() { Id = providerId } });

        await sutProvider.Sut.LogSendEventAsync(ownerUserId, sendId, EventType.Send_Deleted_Text);

        await sutProvider.GetDependency<IEventWriteService>()
            .Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
                events.Any(e => e.ProviderId == providerId && e.ActingUserId == ownerUserId)));
    }

    [Theory, BitAutoData]
    public async Task LogSendEventsAsync_UsesGivenOrganizationId_NotActingUsersOwnMemberships(
        Send send1, Send send2, EventType eventType, Guid organizationId, Guid actingUserId,
        SutProvider<EventService> sutProvider)
    {
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { UseEvents = true, Enabled = true });
        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(actingUserId);
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(organizationId).Returns((Guid?)null);

        await sutProvider.Sut.LogSendEventsAsync(
            new[] { (send1, eventType), (send2, eventType) }, organizationId);

        await sutProvider.GetDependency<IEventWriteService>()
            .Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
                events.Count() == 2
                && events.All(e => e.Type == eventType && e.OrganizationId == organizationId && e.ActingUserId == actingUserId && e.ProviderId == null)
                && events.Any(e => e.SendId == send1.Id && e.UserId == send1.UserId)
                && events.Any(e => e.SendId == send2.Id && e.UserId == send2.UserId)));
        await sutProvider.GetDependency<ICurrentContext>()
            .DidNotReceiveWithAnyArgs()
            .OrganizationMembershipAsync(default, default);
    }

    [Theory, BitAutoData]
    public async Task LogSendEventsAsync_ActingUserIsProviderForOrg_AttributesRowToProvider(
        Send send, EventType eventType, Guid organizationId, Guid providerId,
        SutProvider<EventService> sutProvider)
    {
        // A provider user (e.g. MSP staff) managing the org via the provider relationship, rather than
        // a direct org member, should still surface in that provider's own event log.
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { UseEvents = true, Enabled = true });
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(organizationId).Returns(providerId);

        await sutProvider.Sut.LogSendEventsAsync(new[] { (send, eventType) }, organizationId);

        await sutProvider.GetDependency<IEventWriteService>()
            .Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
                events.Single().ProviderId == providerId && events.Single().OrganizationId == organizationId));
    }

    [Theory, BitAutoData]
    public async Task LogSendEventsAsync_SkipsSendsWithNoUserId(
        Send send, EventType eventType, Guid organizationId, SutProvider<EventService> sutProvider)
    {
        send.UserId = null;

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { UseEvents = true, Enabled = true });

        await sutProvider.Sut.LogSendEventsAsync(new[] { (send, eventType) }, organizationId);

        await sutProvider.GetDependency<IEventWriteService>().DidNotReceiveWithAnyArgs().CreateManyAsync(default);
    }

    [Theory, BitAutoData]
    public async Task LogSendEventsAsync_WhenEventsDisabled_DoesNotLog(
        Send send, EventType eventType, Guid organizationId, SutProvider<EventService> sutProvider)
    {
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { UseEvents = false, Enabled = true });

        await sutProvider.Sut.LogSendEventsAsync(new[] { (send, eventType) }, organizationId);

        await sutProvider.GetDependency<IEventWriteService>().DidNotReceiveWithAnyArgs().CreateManyAsync(default);
    }

    [Theory, BitAutoData]
    public async Task LogUserEvent_IncludeAcceptedStatusOrgs_InvitedOrgUser_DoesNotCreateOrgScopedEvent(
        Guid userId, EventType eventType, OrganizationUser orgUser, SutProvider<EventService> sutProvider)
    {
        orgUser.UserId = userId;
        orgUser.Status = OrganizationUserStatusType.Invited;

        var orgAbilities = new Dictionary<Guid, OrganizationAbility>
        {
            { orgUser.OrganizationId, new OrganizationAbility { UseEvents = true, Enabled = true } }
        };

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(orgAbilities);
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>());
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyByUserAsync(userId)
            .Returns(new List<OrganizationUser> { orgUser });
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderMembershipAsync(
            Arg.Any<IProviderUserRepository>(), userId)
            .Returns(new List<CurrentContextProvider>());

        await sutProvider.Sut.LogUserEventAsync(userId, eventType, includeAcceptedStatusOrgs: true);

        await sutProvider.GetDependency<IEventWriteService>()
            .Received(1)
            .CreateAsync(Arg.Is<IEvent>(e =>
                e.OrganizationId == null && e.UserId == userId && e.Type == eventType));
        await sutProvider.GetDependency<IEventWriteService>()
            .DidNotReceiveWithAnyArgs()
            .CreateManyAsync(default);
    }

    [Theory, BitAutoData]
    public async Task LogProviderUsersEventAsync_LogsRequiredInfo(Provider provider, ICollection<ProviderUser> providerUsers,
        EventType eventType, DateTime date, Guid actingUserId, string ipAddress, DeviceType deviceType,
        SutProvider<EventService> sutProvider)
    {
        // Arrange
        foreach (var providerUser in providerUsers)
        {
            providerUser.ProviderId = provider.Id;
        }

        var providerAbilities = new Dictionary<Guid, ProviderAbility>()
        {
            { provider.Id, new ProviderAbility() { UseEvents = true, Enabled = true } }
        };
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(providerAbilities);
        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(actingUserId);
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns(ipAddress);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(deviceType);

        // Act
        await sutProvider.Sut.LogProviderUsersEventAsync(providerUsers.Select(providerUser => (providerUser, eventType, (DateTime?)date)));

        // Assert
        var expected = providerUsers.Select(pu => new EventMessage()
        {
            IpAddress = ipAddress,
            DeviceType = deviceType,
            ProviderId = provider.Id,
            UserId = pu.UserId,
            ProviderUserId = pu.Id,
            Type = eventType,
            ActingUserId = actingUserId,
            Date = date
        }).ToList();

        await sutProvider.GetDependency<IEventWriteService>().Received(1)
            .CreateManyAsync(Arg.Is(AssertHelper.AssertPropertyEqual<IEvent>(expected, new[] { "IdempotencyId" })));
    }

    [Theory, BitAutoData]
    public async Task LogProviderUsersEventAsync_WhenEventsDisabled_DoesNotLog(Provider provider,
        ICollection<ProviderUser> providerUsers, EventType eventType, DateTime date,
        SutProvider<EventService> sutProvider)
    {
        // Arrange
        foreach (var providerUser in providerUsers)
        {
            providerUser.ProviderId = provider.Id;
        }

        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>
            {
                { provider.Id, new ProviderAbility() { UseEvents = false, Enabled = true } }
            });

        // Act
        await sutProvider.Sut.LogProviderUsersEventAsync(providerUsers.Select(providerUser => (providerUser, eventType, (DateTime?)date)));

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events => !events.Any()));
    }

    [Theory, BitAutoData]
    public async Task LogProviderUsersEventAsync_QueriesOnlyRelevantProviderIds(
        ICollection<ProviderUser> providerUsers, EventType eventType, DateTime date,
        SutProvider<EventService> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>());

        // Act
        await sutProvider.Sut.LogProviderUsersEventAsync(providerUsers.Select(pu => (pu, eventType, (DateTime?)date)));

        // Assert
        var expectedIds = providerUsers.Select(pu => pu.ProviderId).Distinct();
        await sutProvider.GetDependency<IProviderAbilityCacheService>().Received(1)
            .GetProviderAbilitiesAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.OrderBy(x => x).SequenceEqual(expectedIds.OrderBy(x => x))));
    }

    [Theory, BitAutoData]
    public async Task LogProviderOrganizationEventsAsync_WhenEventsDisabled_DoesNotLog(Provider provider,
        ICollection<ProviderOrganization> providerOrganizations, EventType eventType, DateTime date,
        SutProvider<EventService> sutProvider)
    {
        // Arrange
        foreach (var providerOrganization in providerOrganizations)
        {
            providerOrganization.ProviderId = provider.Id;
        }

        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>
            {
                { provider.Id, new ProviderAbility() { UseEvents = false, Enabled = true } }
            });

        // Act
        await sutProvider.Sut.LogProviderOrganizationEventsAsync(
            providerOrganizations.Select(po => (po, eventType, (DateTime?)date)));

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events => !events.Any()));
    }

    [Theory, BitAutoData]
    public async Task LogProviderOrganizationEventsAsync_QueriesOnlyRelevantProviderIds(
        ICollection<ProviderOrganization> providerOrganizations, EventType eventType, DateTime date,
        SutProvider<EventService> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>());

        // Act
        await sutProvider.Sut.LogProviderOrganizationEventsAsync(
            providerOrganizations.Select(providerOrganization => (providerOrganization, eventType, (DateTime?)date)));

        // Assert
        var expectedIds = providerOrganizations.Select(po => po.ProviderId).Distinct();
        await sutProvider.GetDependency<IProviderAbilityCacheService>().Received(1)
            .GetProviderAbilitiesAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.OrderBy(x => x).SequenceEqual(expectedIds.OrderBy(x => x))));
    }

    [Theory, BitAutoData]
    public async Task LogUserEventAsync_WithProviderMembership_LogsProviderEvent(
        Guid userId, EventType eventType, CurrentContextProvider provider,
        SutProvider<EventService> sutProvider)
    {
        // Arrange
        var providerAbilities = new Dictionary<Guid, ProviderAbility>
        {
            { provider.Id, new ProviderAbility() { UseEvents = true, Enabled = true } }
        };

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>());
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(providerAbilities);
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationMembershipAsync(Arg.Any<IOrganizationUserRepository>(), userId)
            .Returns(new List<CurrentContextOrganization>());
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderMembershipAsync(Arg.Any<IProviderUserRepository>(), userId)
            .Returns(new List<CurrentContextProvider> { provider });

        // Act
        await sutProvider.Sut.LogUserEventAsync(userId, eventType);

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().Received(1)
            .CreateManyAsync(Arg.Is<IEnumerable<IEvent>>(events =>
                events.Any(e => e.ProviderId == provider.Id && e.UserId == userId && e.Type == eventType)));
    }

    [Theory, BitAutoData]
    public async Task LogUserEventAsync_QueriesOnlyMemberProviderIds(
        Guid userId, EventType eventType, ICollection<CurrentContextProvider> providers,
        SutProvider<EventService> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, OrganizationAbility>());
        sutProvider.GetDependency<IProviderAbilityCacheService>()
            .GetProviderAbilitiesAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new Dictionary<Guid, ProviderAbility>());
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationMembershipAsync(Arg.Any<IOrganizationUserRepository>(), userId)
            .Returns(new List<CurrentContextOrganization>());
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderMembershipAsync(Arg.Any<IProviderUserRepository>(), userId)
            .Returns(providers.ToList());

        // Act
        await sutProvider.Sut.LogUserEventAsync(userId, eventType);

        // Assert
        var expectedIds = providers.Select(provider => provider.Id);
        await sutProvider.GetDependency<IProviderAbilityCacheService>().Received(1)
            .GetProviderAbilitiesAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.OrderBy(x => x).SequenceEqual(expectedIds.OrderBy(x => x))));
    }

    [Theory, BitAutoData]
    public async Task LogPamAccessEventAsync_LogsRequiredInfo(
        Guid organizationId, Guid actingUserId, Guid requesterId, Guid cipherId, Guid collectionId,
        Guid accessRequestId, Guid accessLeaseId, Guid providerId, Guid installationId, string ipAddress,
        DeviceType deviceType, DateTime occurredAt, SutProvider<EventService> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId, Enabled = true, UseEvents = true });
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns(ipAddress);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(deviceType);
        sutProvider.GetDependency<ICurrentContext>().InstallationId.Returns(installationId);
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(organizationId).Returns(providerId);

        // Act
        await sutProvider.Sut.LogPamAccessEventAsync(EventType.Pam_AccessLease_Activated, new PamAccessEventContext
        {
            OrganizationId = organizationId,
            Date = occurredAt,
            ActingUserId = actingUserId,
            UserId = requesterId,
            CipherId = cipherId,
            CollectionId = collectionId,
            AccessRequestId = accessRequestId,
            AccessLeaseId = accessLeaseId,
        });

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateAsync(Arg.Is<IEvent>(e =>
            e.Type == EventType.Pam_AccessLease_Activated &&
            e.OrganizationId == organizationId &&
            e.ActingUserId == actingUserId &&
            e.UserId == requesterId &&
            // Cipher/collection are top-level event fields, which files the event under the item's own history.
            e.CipherId == cipherId &&
            e.CollectionId == collectionId &&
            e.AccessRequestId == accessRequestId &&
            e.AccessLeaseId == accessLeaseId &&
            e.ProviderId == providerId &&
            e.InstallationId == installationId &&
            e.IpAddress == ipAddress &&
            e.DeviceType == deviceType &&
            e.SystemUser == null &&
            // The time PAM recorded the action, not the time the fan-out ran.
            e.Date == occurredAt));
    }

    // PAM's own audit store is unconditional; this fan-out is where event entitlement is enforced.
    [Theory]
    [BitAutoData(false, true)]
    [BitAutoData(true, false)]
    [BitAutoData(false, false)]
    public async Task LogPamAccessEventAsync_WithoutEventEntitlement_LogsNothing(
        bool enabled, bool useEvents, Guid organizationId, Guid actingUserId, DateTime occurredAt,
        SutProvider<EventService> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId, Enabled = enabled, UseEvents = useEvents });

        // Act
        await sutProvider.Sut.LogPamAccessEventAsync(EventType.Pam_AccessRequest_Submitted, new PamAccessEventContext
        {
            OrganizationId = organizationId,
            Date = occurredAt,
            ActingUserId = actingUserId,
        });

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().DidNotReceiveWithAnyArgs().CreateAsync(default);
    }

    [Theory, BitAutoData]
    public async Task LogPamAccessEventAsync_WithSystemUser_RecordsAServerSideAction(
        Guid organizationId, Guid requesterId, Guid accessRequestId, Guid providerId, Guid installationId,
        string ipAddress, DeviceType deviceType, DateTime occurredAt, SutProvider<EventService> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId, Enabled = true, UseEvents = true });
        sutProvider.GetDependency<ICurrentContext>().ProviderIdForOrg(organizationId).Returns(providerId);
        sutProvider.GetDependency<ICurrentContext>().InstallationId.Returns(installationId);
        // A system-user action has no request behind it; the request's IP address and device type must not be
        // attributed to it.
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns(ipAddress);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(deviceType);

        // Act
        await sutProvider.Sut.LogPamAccessEventAsync(EventType.Pam_AccessRequest_Denied, new PamAccessEventContext
        {
            OrganizationId = organizationId,
            Date = occurredAt,
            UserId = requesterId,
            AccessRequestId = accessRequestId,
            SystemUser = EventSystemUser.Pam,
        });

        // Assert
        await sutProvider.GetDependency<IEventWriteService>().Received(1).CreateAsync(Arg.Is<IEvent>(e =>
            e.Type == EventType.Pam_AccessRequest_Denied &&
            e.OrganizationId == organizationId &&
            e.SystemUser == EventSystemUser.Pam &&
            e.ActingUserId == null &&
            e.UserId == requesterId &&
            e.AccessRequestId == accessRequestId &&
            e.ProviderId == providerId &&
            e.InstallationId == installationId &&
            e.DeviceType == Bit.Core.Enums.DeviceType.Server &&
            e.IpAddress == null));
    }
}
