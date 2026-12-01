using System.Net;
using System.Text.Json;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Api.Models.Response;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.UserFeatures.TwoFactorAuth.Interfaces;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Xunit;
using static Bit.Api.IntegrationTest.Auth.Helpers.TwoFactorIntegrationTestHelpers;

namespace Bit.Api.IntegrationTest.Billing.ReversePremiumTrial;

/// <summary>
/// A Free user whose only two-factor provider is premium-only (Duo or YubiKey OTP) has two-factor enabled only while
/// an active reverse Premium trial gives them Premium access. Runs the real two-factor query, premium check and
/// database, through both the single-user and the batch path.
/// </summary>
public class ReversePremiumTrialTwoFactorTests : IClassFixture<ReversePremiumTrialApiApplicationFactory>
{
    private readonly ReversePremiumTrialApiApplicationFactory _factory;

    public ReversePremiumTrialTwoFactorTests(ReversePremiumTrialApiApplicationFactory factory)
    {
        _factory = factory;
    }

    public static TheoryData<TwoFactorProviderType> PremiumOnlyProviders =>
        new() { TwoFactorProviderType.Duo, TwoFactorProviderType.YubiKey };

    [Theory]
    [MemberData(nameof(PremiumOnlyProviders))]
    public async Task Query_FlagOn_ReportsEnabledOnlyForTheActiveTrialUser(TwoFactorProviderType provider)
    {
        _factory.SetReversePremiumTrialFlag(true);
        var trialUser = await CreateUserWithOnlyProviderAsync(provider, TrialState.Active);
        var noTrialUser = await CreateUserWithOnlyProviderAsync(provider, TrialState.None);
        var expiredUser = await CreateUserWithOnlyProviderAsync(provider, TrialState.Expired);

        var (single, batch) = await RunQueryOnBothPathsAsync(trialUser, noTrialUser, expiredUser);

        Assert.True(single[trialUser.Id]);
        Assert.True(batch[trialUser.Id]);
        Assert.False(single[noTrialUser.Id]);
        Assert.False(batch[noTrialUser.Id]);
        Assert.False(single[expiredUser.Id]);
        Assert.False(batch[expiredUser.Id]);
    }

    [Theory]
    [MemberData(nameof(PremiumOnlyProviders))]
    public async Task Query_FlagOff_ReportsNotEnabledForTheActiveTrialUser(TwoFactorProviderType provider)
    {
        _factory.SetReversePremiumTrialFlag(false);
        var trialUser = await CreateUserWithOnlyProviderAsync(provider, TrialState.Active);

        var (single, batch) = await RunQueryOnBothPathsAsync(trialUser);

        Assert.False(single[trialUser.Id]);
        Assert.False(batch[trialUser.Id]);
    }

    [Theory]
    [InlineData(true, TrialState.Active, true)]
    [InlineData(false, TrialState.Active, false)]
    [InlineData(true, TrialState.None, false)]
    public async Task Profile_SingleUserPath_ReportsTwoFactorEnabledOnlyForAnActiveTrial(
        bool flagEnabled, TrialState trialState, bool expectedEnabled)
    {
        _factory.SetReversePremiumTrialFlag(flagEnabled);
        var (user, accessToken) = await _factory.CreateFreeUserAsync();
        await GiveOnlyProviderAsync(user, TwoFactorProviderType.Duo, trialState);
        using var client = _factory.CreateAuthedClient(accessToken);

        var response = await client.GetAsync("/accounts/profile");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await response.Content.ReadFromJsonAsync<ProfileResponseModel>();
        Assert.NotNull(profile);
        Assert.Equal(expectedEnabled, profile.TwoFactorEnabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrganizationMembers_BatchPath_ReportsTwoFactorEnabledOnlyForActiveTrialMembers(bool flagEnabled)
    {
        _factory.SetReversePremiumTrialFlag(flagEnabled);
        var (owner, _) = await _factory.CreateFreeUserAsync();
        // A Free organization does not give its members Premium, so only the trial can. It is created through the
        // repository, not through sign-up, which would look the plan up in the pricing service.
        var organization = await _factory.GetService<IOrganizationRepository>().CreateAsync(new Organization
        {
            Name = "Reverse trial two-factor batch",
            BillingEmail = owner.Email,
            Plan = "Free",
            PlanType = PlanType.Free,
            Enabled = true,
            UsersGetPremium = false,
            Seats = 10,
        });
        await OrganizationTestHelpers.CreateUserAsync(_factory, organization.Id, owner.Email,
            OrganizationUserType.Owner);
        // A token issued after joining carries the owner's organization claims.
        var (ownerToken, _) = await _factory.LoginAsync(owner.Email);

        var duoTrialMember = await CreateUserWithOnlyProviderAsync(TwoFactorProviderType.Duo, TrialState.Active);
        var yubiKeyTrialMember = await CreateUserWithOnlyProviderAsync(TwoFactorProviderType.YubiKey, TrialState.Active);
        var duoNoTrialMember = await CreateUserWithOnlyProviderAsync(TwoFactorProviderType.Duo, TrialState.None);
        foreach (var member in new[] { duoTrialMember, yubiKeyTrialMember, duoNoTrialMember })
        {
            await OrganizationTestHelpers.CreateUserAsync(_factory, organization.Id, member.Email,
                OrganizationUserType.User);
        }

        using var client = _factory.CreateAuthedClient(ownerToken);
        var response = await client.GetAsync($"/organizations/{organization.Id}/users");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // The response model has no parameterless constructor, so read the two fields directly.
        using var members = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var twoFactorByUserId = members.RootElement.GetProperty("data").EnumerateArray().ToDictionary(
            m => m.GetProperty("userId").GetGuid(),
            m => m.GetProperty("twoFactorEnabled").GetBoolean());
        Assert.Equal(flagEnabled, twoFactorByUserId[duoTrialMember.Id]);
        Assert.Equal(flagEnabled, twoFactorByUserId[yubiKeyTrialMember.Id]);
        Assert.False(twoFactorByUserId[duoNoTrialMember.Id]);
        Assert.False(twoFactorByUserId[owner.Id]);
    }

    public enum TrialState
    {
        None,
        Active,
        Expired,
    }

    private async Task<User> CreateUserWithOnlyProviderAsync(TwoFactorProviderType provider, TrialState trialState)
    {
        var (user, _) = await _factory.CreateFreeUserAsync();
        await GiveOnlyProviderAsync(user, provider, trialState);
        return user;
    }

    private async Task GiveOnlyProviderAsync(User user, TwoFactorProviderType provider, TrialState trialState)
    {
        var providersJson = provider switch
        {
            TwoFactorProviderType.Duo => BuildDuoProvidersJson(),
            TwoFactorProviderType.YubiKey => BuildYubiKeyProvidersJson(),
            _ => throw new ArgumentOutOfRangeException(nameof(provider)),
        };
        await SetUserTwoFactorProvidersJsonAsync(_factory.GetService<IUserRepository>(), user.Email, providersJson);

        switch (trialState)
        {
            case TrialState.Active:
                await _factory.StartReversePremiumTrialAsync(user.Id);
                break;
            case TrialState.Expired:
                await _factory.ExpireReversePremiumTrialAsync(user.Id);
                break;
        }
    }

    private async Task<(Dictionary<Guid, bool> Single, Dictionary<Guid, bool> Batch)> RunQueryOnBothPathsAsync(
        params User[] users)
    {
        using var scope = _factory.Services.CreateScope();
        var query = scope.ServiceProvider.GetRequiredService<ITwoFactorIsEnabledQuery>();
        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();

        var single = new Dictionary<Guid, bool>();
        foreach (var user in users)
        {
            var current = await userRepository.GetByIdAsync(user.Id);
            Assert.NotNull(current);
            single[user.Id] = await query.TwoFactorIsEnabledAsync(current);
        }

        var batch = (await query.TwoFactorIsEnabledAsync(users.Select(u => u.Id)))
            .ToDictionary(r => r.userId, r => r.twoFactorIsEnabled);

        return (single, batch);
    }
}
