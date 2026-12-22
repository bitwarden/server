using Bit.Api.Models.Response;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Test.Common.AutoFixture.Attributes;
using Xunit;

namespace Bit.Api.Test.Models.Response;

public class ProfileResponseModelTests
{
    private static readonly DateTime _trialEnd = new(2027, 1, 31, 8, 30, 0, DateTimeKind.Utc);

    private static ProfileResponseModel Create(User user, bool premiumFromOrganization, bool reversePremiumTrialEnabled) =>
        new(user, null, null, null, null, twoFactorEnabled: false, premiumFromOrganization,
            organizationIdsClaimingUser: [], reversePremiumTrialEnabled: reversePremiumTrialEnabled);

    private static User TrialUser(User user)
    {
        user.Premium = false;
        user.ReversePremiumTrialGroup = ReversePremiumTrialGroup.Trial;
        user.ReversePremiumTrialEndDate = _trialEnd;
        return user;
    }

    [Theory, BitAutoData]
    public void Constructor_TrialUserWithoutStrongerSource_ReturnsTrialEndDateAndLeavesPremiumFalse(User user)
    {
        var model = Create(TrialUser(user), premiumFromOrganization: false, reversePremiumTrialEnabled: true);

        Assert.Equal(_trialEnd, model.PremiumTrialEndDate);
        // The trial is reported on its own field. "premium" keeps meaning paid personal Premium.
        Assert.False(model.Premium);
        Assert.False(model.PremiumFromOrganization);
    }

    [Theory, BitAutoData]
    public void Constructor_TrialUserAfterEndDate_StillReturnsTrialEndDate(User user)
    {
        // Clients need the date after it passes to tell the user the trial ended.
        TrialUser(user).ReversePremiumTrialEndDate = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var model = Create(user, premiumFromOrganization: false, reversePremiumTrialEnabled: true);

        Assert.Equal(user.ReversePremiumTrialEndDate, model.PremiumTrialEndDate);
    }

    [Theory, BitAutoData]
    public void Constructor_TrialUserWhoBoughtPremium_ReturnsNoTrialEndDate(User user)
    {
        TrialUser(user).Premium = true;

        var model = Create(user, premiumFromOrganization: false, reversePremiumTrialEnabled: true);

        Assert.Null(model.PremiumTrialEndDate);
        Assert.True(model.Premium);
    }

    [Theory, BitAutoData]
    public void Constructor_TrialUserWithOrganizationPremium_ReturnsNoTrialEndDate(User user)
    {
        var model = Create(TrialUser(user), premiumFromOrganization: true, reversePremiumTrialEnabled: true);

        Assert.Null(model.PremiumTrialEndDate);
        Assert.True(model.PremiumFromOrganization);
    }

    [Theory, BitAutoData]
    public void Constructor_TrialUserWhenFlagOff_ReturnsNoTrialEndDate(User user)
    {
        var model = Create(TrialUser(user), premiumFromOrganization: false, reversePremiumTrialEnabled: false);

        Assert.Null(model.PremiumTrialEndDate);
    }

    [Theory]
    [BitAutoData(ReversePremiumTrialGroup.Control)]
    [BitAutoData(ReversePremiumTrialGroup.Ineligible)]
    [BitAutoData([null])] // never evaluated
    public void Constructor_UserWithoutTrialEndDate_ReturnsNoTrialEndDate(ReversePremiumTrialGroup? group, User user)
    {
        user.Premium = false;
        user.ReversePremiumTrialGroup = group;
        user.ReversePremiumTrialEndDate = null;

        var model = Create(user, premiumFromOrganization: false, reversePremiumTrialEnabled: true);

        Assert.Null(model.PremiumTrialEndDate);
    }

    [Theory, BitAutoData]
    public void Constructor_WithoutReversePremiumTrialArgument_ReturnsNoTrialEndDate(User user)
    {
        // The parameter defaults to off, so a caller that does not pass it never exposes a trial.
        var model = new ProfileResponseModel(TrialUser(user), null, null, null, null, false, false, []);

        Assert.Null(model.PremiumTrialEndDate);
    }
}
