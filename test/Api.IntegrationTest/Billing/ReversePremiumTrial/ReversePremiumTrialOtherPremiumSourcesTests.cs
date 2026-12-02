using System.Net;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.UserFeatures.TwoFactorAuth.Interfaces;
using Bit.Core.Billing.Enums;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Xunit;
using static Bit.Api.IntegrationTest.Auth.Helpers.TwoFactorIntegrationTestHelpers;
using static Bit.Api.IntegrationTest.Billing.ReversePremiumTrial.ReversePremiumTrialRequests;

namespace Bit.Api.IntegrationTest.Billing.ReversePremiumTrial;

/// <summary>
/// How a reverse Premium trial combines with the other two sources of Premium access, a purchase and an
/// organization that gives its members Premium. Creating a file Send is the probe: it is allowed only with Premium
/// access. These are the trial-end cases Product's requirements list, plus a user who loses another source of
/// Premium while the trial is still running.
/// </summary>
public class ReversePremiumTrialOtherPremiumSourcesTests : IClassFixture<ReversePremiumTrialApiApplicationFactory>
{
    private readonly ReversePremiumTrialApiApplicationFactory _factory;

    public ReversePremiumTrialOtherPremiumSourcesTests(ReversePremiumTrialApiApplicationFactory factory)
    {
        _factory = factory;
        _factory.SetReversePremiumTrialFlag(true);
    }

    [Fact]
    public async Task ExpiredTrial_UserLeavesAPremiumGrantingOrganization_LosesPremiumAccess()
    {
        var (user, accessToken) = await _factory.CreateFreeUserAsync();
        await _factory.StartReversePremiumTrialAsync(user.Id);
        var organization = await CreateOrganizationAsync(usersGetPremium: true);
        var membership = await OrganizationTestHelpers.CreateUserAsync(_factory, organization.Id, user.Email,
            OrganizationUserType.User);
        await _factory.ExpireReversePremiumTrialAsync(user.Id);
        using var client = _factory.CreateAuthedClient(accessToken);

        // The trial is over, and the organization still gives Premium.
        Assert.Equal(HttpStatusCode.OK, (await CreateFileSendAsync(client)).StatusCode);

        await _factory.GetService<IOrganizationUserRepository>().DeleteAsync(membership);

        await AssertRefusedAsync(await CreateFileSendAsync(client), FileSendPremiumError);
    }

    [Fact]
    public async Task ExpiredTrial_PremiumGrantingOrganizationIsDisabled_LosesPremiumAccess()
    {
        var (user, accessToken) = await _factory.CreateFreeUserAsync();
        await _factory.StartReversePremiumTrialAsync(user.Id);
        var organization = await CreateOrganizationAsync(usersGetPremium: true);
        await OrganizationTestHelpers.CreateUserAsync(_factory, organization.Id, user.Email,
            OrganizationUserType.User);
        await _factory.ExpireReversePremiumTrialAsync(user.Id);
        using var client = _factory.CreateAuthedClient(accessToken);
        Assert.Equal(HttpStatusCode.OK, (await CreateFileSendAsync(client)).StatusCode);

        organization.Enabled = false;
        await _factory.GetService<IOrganizationRepository>().ReplaceAsync(organization);

        await AssertRefusedAsync(await CreateFileSendAsync(client), FileSendPremiumError);
    }

    [Fact]
    public async Task ActiveTrial_UserLeavesAPremiumGrantingOrganization_IsBackInTheTrial()
    {
        var (user, accessToken) = await _factory.CreateFreeUserAsync();
        await _factory.StartReversePremiumTrialAsync(user.Id);
        var organization = await CreateOrganizationAsync(usersGetPremium: true);
        var membership = await OrganizationTestHelpers.CreateUserAsync(_factory, organization.Id, user.Email,
            OrganizationUserType.User);
        using var client = _factory.CreateAuthedClient(accessToken);
        Assert.Equal(HttpStatusCode.OK, (await CreateFileSendAsync(client)).StatusCode);

        await _factory.GetService<IOrganizationUserRepository>().DeleteAsync(membership);

        // The trial's end date was written at account creation and has not passed, so the trial still applies.
        Assert.Equal(HttpStatusCode.OK, (await CreateFileSendAsync(client)).StatusCode);
    }

    [Fact]
    public async Task ActiveTrial_PurchasedPremiumIsRemoved_IsBackInTheTrial()
    {
        var (user, accessToken) = await _factory.CreateFreeUserAsync();
        await _factory.StartReversePremiumTrialAsync(user.Id);
        using var client = _factory.CreateAuthedClient(accessToken);

        // A purchase, then a refund. Replacing the user cannot change the insert-only trial columns.
        await SetPurchasedPremiumAsync(user.Id, true);
        Assert.Equal(HttpStatusCode.OK, (await CreateFileSendAsync(client)).StatusCode);
        await SetPurchasedPremiumAsync(user.Id, false);

        Assert.Equal(HttpStatusCode.OK, (await CreateFileSendAsync(client)).StatusCode);
    }

    [Fact]
    public async Task ExpiredTrial_PurchasedPremiumIsRemoved_LosesPremiumAccess()
    {
        var (user, accessToken) = await _factory.CreateFreeUserAsync();
        await _factory.StartReversePremiumTrialAsync(user.Id);
        await SetPurchasedPremiumAsync(user.Id, true);
        await _factory.ExpireReversePremiumTrialAsync(user.Id);
        using var client = _factory.CreateAuthedClient(accessToken);

        // Trial-end processing never restricts a paying user.
        Assert.Equal(HttpStatusCode.OK, (await CreateFileSendAsync(client)).StatusCode);

        await SetPurchasedPremiumAsync(user.Id, false);

        await AssertRefusedAsync(await CreateFileSendAsync(client), FileSendPremiumError);
    }

    /// <remarks>
    /// Nothing re-checks an organization's two-step login policy when Premium access ends. This records what the
    /// query reports for such a member, so a change to that behavior is noticed.
    /// </remarks>
    [Theory]
    [InlineData(TwoFactorProviderType.Duo)]
    [InlineData(TwoFactorProviderType.YubiKey)]
    public async Task ExpiredTrial_OnlyPremiumTwoFactorProviderInAnOrganizationRequiringTwoFactor_ReportsTwoFactorOff(
        TwoFactorProviderType provider)
    {
        var (user, _) = await _factory.CreateFreeUserAsync();
        var providersJson = provider == TwoFactorProviderType.Duo
            ? BuildDuoProvidersJson()
            : BuildYubiKeyProvidersJson();
        await SetUserTwoFactorProvidersJsonAsync(_factory.GetService<IUserRepository>(), user.Email, providersJson);
        await _factory.StartReversePremiumTrialAsync(user.Id);
        // The organization requires two-step login and does not give its members Premium.
        var organization = await CreateOrganizationAsync(usersGetPremium: false);
        await _factory.GetService<IPolicyRepository>().CreateAsync(new Policy
        {
            OrganizationId = organization.Id,
            Type = PolicyType.TwoFactorAuthentication,
            Enabled = true,
        });
        await OrganizationTestHelpers.CreateUserAsync(_factory, organization.Id, user.Email,
            OrganizationUserType.User);

        Assert.True(await TwoFactorIsEnabledOnBothPathsAsync(user.Id, expected: true));

        await _factory.ExpireReversePremiumTrialAsync(user.Id);

        Assert.True(await TwoFactorIsEnabledOnBothPathsAsync(user.Id, expected: false));
    }

    private static Task<HttpResponseMessage> CreateFileSendAsync(HttpClient client) =>
        client.PostAsJsonAsync("/sends/file/v2", FileSend(1024));

    private async Task<Organization> CreateOrganizationAsync(bool usersGetPremium)
    {
        var (owner, _) = await _factory.CreateFreeUserAsync();
        // Created through the repository, not through sign-up, which would look the plan up in the pricing service.
        return await _factory.GetService<IOrganizationRepository>().CreateAsync(new Organization
        {
            Name = "Reverse trial other Premium sources",
            BillingEmail = owner.Email,
            Plan = usersGetPremium ? "Families" : "Free",
            PlanType = usersGetPremium ? PlanType.FamiliesAnnually : PlanType.Free,
            Enabled = true,
            UsersGetPremium = usersGetPremium,
            Seats = 10,
        });
    }

    private async Task SetPurchasedPremiumAsync(Guid userId, bool premium)
    {
        var userRepository = _factory.GetService<IUserRepository>();
        var user = await userRepository.GetByIdAsync(userId);
        Assert.NotNull(user);
        user.Premium = premium;
        // A purchase also sets the storage the plan includes; a paying user's limit is read from the user.
        user.MaxStorageGb = premium ? 1 : null;
        await userRepository.ReplaceAsync(user);
    }

    /// <summary>
    /// Runs the two-factor query through its single-user and batch paths and returns whether both gave
    /// <paramref name="expected"/>.
    /// </summary>
    private async Task<bool> TwoFactorIsEnabledOnBothPathsAsync(Guid userId, bool expected)
    {
        using var scope = _factory.Services.CreateScope();
        var query = scope.ServiceProvider.GetRequiredService<ITwoFactorIsEnabledQuery>();
        var user = await scope.ServiceProvider.GetRequiredService<IUserRepository>().GetByIdAsync(userId);
        Assert.NotNull(user);

        var single = await query.TwoFactorIsEnabledAsync(user);
        var batch = (await query.TwoFactorIsEnabledAsync([userId])).Single().twoFactorIsEnabled;

        return single == expected && batch == expected;
    }
}
