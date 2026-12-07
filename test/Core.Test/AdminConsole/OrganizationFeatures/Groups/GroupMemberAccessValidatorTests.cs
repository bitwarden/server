using Bit.Core.AdminConsole.OrganizationFeatures.Groups;
using Bit.Core.Entities;
using Bit.Core.Utilities;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.Groups;

[SutProviderCustomize]
public class GroupMemberAccessValidatorTests
{
    [Theory, BitAutoData]
    public void Validate_WithOrganizationMembers_ReturnsNull(
        SutProvider<GroupMemberAccessValidator> sutProvider,
        Guid organizationId, List<Guid> memberIds)
    {
        var members = CreateMembers(memberIds, organizationId);

        var result = sutProvider.Sut.Validate(organizationId, memberIds, members);

        Assert.Null(result);
    }

    [Theory, BitAutoData]
    public void Validate_MemberDoesNotExist_ReturnsMemberNotFound(
        SutProvider<GroupMemberAccessValidator> sutProvider,
        Guid organizationId, List<Guid> memberIds)
    {
        var members = CreateMembers(memberIds.Skip(1), organizationId);

        var result = sutProvider.Sut.Validate(organizationId, memberIds, members);

        Assert.IsType<MemberNotFound>(result);
    }

    [Theory, BitAutoData]
    public void Validate_MemberBelongsToDifferentOrganization_ReturnsMemberNotFound(
        SutProvider<GroupMemberAccessValidator> sutProvider,
        Guid organizationId, List<Guid> memberIds)
    {
        var members = CreateMembers(memberIds, CombGuid.Generate());

        var result = sutProvider.Sut.Validate(organizationId, memberIds, members);

        Assert.IsType<MemberNotFound>(result);
    }

    private static List<OrganizationUser> CreateMembers(IEnumerable<Guid> memberIds, Guid organizationId) =>
        memberIds.Select(id => new OrganizationUser { Id = id, OrganizationId = organizationId }).ToList();
}
