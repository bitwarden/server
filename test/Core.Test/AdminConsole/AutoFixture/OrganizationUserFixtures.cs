using System.Net.Mail;
using System.Reflection;
using AutoFixture;
using AutoFixture.Xunit2;
using Bit.Core.Entities;
using Bit.Core.Enums;

namespace Bit.Core.Test.AutoFixture.OrganizationUserFixtures;

/// <summary>
/// Builds an <see cref="OrganizationUser"/> in a valid shape for its status through the entity's factory and
/// transition methods. A Revoked member is built in <see cref="PriorStatus"/> and then revoked.
/// </summary>
public class OrganizationUserCustomization : ICustomization
{
    public OrganizationUserStatusType Status { get; set; }
    public OrganizationUserType Type { get; set; }
    public OrganizationUserStatusType PriorStatus { get; set; }

    public OrganizationUserCustomization(OrganizationUserStatusType status, OrganizationUserType type,
        OrganizationUserStatusType priorStatus = OrganizationUserStatusType.Confirmed)
    {
        Status = status;
        Type = type;
        PriorStatus = priorStatus;
    }

    /// <summary>
    /// Builds a member directly, for theories that vary the status and can't use <see cref="OrganizationUserAttribute"/>.
    /// </summary>
    public static OrganizationUser Create(OrganizationUserStatusType status,
        OrganizationUserType type = OrganizationUserType.User,
        OrganizationUserStatusType priorStatus = OrganizationUserStatusType.Confirmed)
        => new Fixture().Customize(new OrganizationUserCustomization(status, type, priorStatus))
            .Create<OrganizationUser>();

    public void Customize(IFixture fixture)
    {
        fixture.Customize<OrganizationUser>(composer => composer
            .FromFactory(() => Build(fixture))
            .Without(o => o.Status)
            .Without(o => o.StatusNew)
            .Without(o => o.RevocationReason)
            .Without(o => o.Type)
            .Without(o => o.Email)
            .Without(o => o.UserId)
            .Without(o => o.Key)
            .Without(o => o.ExternalId)
            .Without(o => o.InviteReminderDueDate)
            .Without(o => o.InviteRemindersSentCount));
    }

    private OrganizationUser Build(IFixture fixture)
    {
        if (Status != OrganizationUserStatusType.Revoked)
        {
            return Build(fixture, Status);
        }

        var organizationUser = Build(fixture, PriorStatus);
        organizationUser.Revoke(RevocationReason.Manual);
        return organizationUser;
    }

    private OrganizationUser Build(IFixture fixture, OrganizationUserStatusType status)
    {
        var organizationId = fixture.Create<Guid>();
        var externalId = fixture.Create<string>();

        return status switch
        {
            OrganizationUserStatusType.Invited => OrganizationUser.CreateInvited(organizationId,
                fixture.Create<MailAddress>().Address, Type, externalId),
            OrganizationUserStatusType.Accepted => OrganizationUser.CreateAccepted(organizationId,
                fixture.Create<Guid>(), Type, externalId),
            OrganizationUserStatusType.Confirmed => OrganizationUser.CreateConfirmed(organizationId,
                fixture.Create<Guid>(), fixture.Create<string>(), Type, externalId),
            OrganizationUserStatusType.Staged => OrganizationUser.CreateStaged(organizationId,
                fixture.Create<MailAddress>().Address, externalId, Type),
            _ => throw new ArgumentOutOfRangeException(nameof(status), status,
                "Revoked members must be built from an active prior status."),
        };
    }
}

public class OrganizationUserAttribute : CustomizeAttribute
{
    private readonly OrganizationUserStatusType _status;
    private readonly OrganizationUserType _type;
    private readonly OrganizationUserStatusType _priorStatus;

    /// <param name="priorStatus">The status a Revoked member was revoked from. Ignored for other statuses.</param>
    public OrganizationUserAttribute(
        OrganizationUserStatusType status = OrganizationUserStatusType.Confirmed,
        OrganizationUserType type = OrganizationUserType.User,
        OrganizationUserStatusType priorStatus = OrganizationUserStatusType.Confirmed)
    {
        _status = status;
        _type = type;
        _priorStatus = priorStatus;
    }

    public override ICustomization GetCustomization(ParameterInfo parameter)
    {
        return new OrganizationUserCustomization(_status, _type, _priorStatus);
    }
}
