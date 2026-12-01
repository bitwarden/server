using System.Net;
using Bit.Api.Auth.Models.Request;
using Bit.Core.Auth.Enums;
using Bit.Core.Repositories;
using Xunit;
using static Bit.Api.IntegrationTest.Billing.ReversePremiumTrial.ReversePremiumTrialRequests;

namespace Bit.Api.IntegrationTest.Billing.ReversePremiumTrial;

/// <summary>
/// A Free user on an active reverse Premium trial can invite an emergency contact. The same request with the flag
/// off, or from a Free user with no trial, must be refused. After the trial ends the contact they invited is still
/// listed, while inviting another or changing the existing one is refused.
/// </summary>
public class ReversePremiumTrialEmergencyAccessTests : IClassFixture<ReversePremiumTrialApiApplicationFactory>
{
    private readonly ReversePremiumTrialApiApplicationFactory _factory;

    public ReversePremiumTrialEmergencyAccessTests(ReversePremiumTrialApiApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task InviteEmergencyContact_IsAllowedOnlyForAnActiveTrial(
        bool flagEnabled, bool onTrial, bool expectedAllowed)
    {
        _factory.SetReversePremiumTrialFlag(flagEnabled);
        var (grantor, accessToken) = await _factory.CreateFreeUserAsync();
        if (onTrial)
        {
            await _factory.StartReversePremiumTrialAsync(grantor.Id);
        }

        using var client = _factory.CreateAuthedClient(accessToken);

        var response = await client.PostAsJsonAsync("/emergency-access/invite", Invite());

        var contacts = await GetContactsAsync(grantor.Id);
        if (expectedAllowed)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Single(contacts);
        }
        else
        {
            await AssertRefusedAsync(response, EmergencyAccessPremiumError);
            Assert.Empty(contacts);
        }
    }

    [Fact]
    public async Task ExpiredTrial_ContactInvitedDuringTrial_IsStillListedButCannotBeChangedOrAddedTo()
    {
        _factory.SetReversePremiumTrialFlag(true);
        var (grantor, accessToken) = await _factory.CreateFreeUserAsync();
        await _factory.StartReversePremiumTrialAsync(grantor.Id);
        using var client = _factory.CreateAuthedClient(accessToken);
        var invited = await client.PostAsJsonAsync("/emergency-access/invite", Invite());
        Assert.Equal(HttpStatusCode.OK, invited.StatusCode);
        var contact = Assert.Single(await GetContactsAsync(grantor.Id));

        await _factory.ExpireReversePremiumTrialAsync(grantor.Id);

        var listed = await ReadOkJsonAsync(await client.GetAsync("/emergency-access/trusted"));
        var listedContact = Assert.Single(listed.GetProperty("data").EnumerateArray());
        Assert.Equal(contact.Id, listedContact.GetProperty("id").GetGuid());

        var anotherInvite = await client.PostAsJsonAsync("/emergency-access/invite", Invite());
        await AssertRefusedAsync(anotherInvite, EmergencyAccessPremiumError);

        var update = await client.PutAsJsonAsync($"/emergency-access/{contact.Id}",
            new EmergencyAccessUpdateRequestModel { Type = EmergencyAccessType.View, WaitTimeDays = 14 });
        await AssertRefusedAsync(update, EmergencyAccessPremiumError);

        Assert.Single(await GetContactsAsync(grantor.Id));
    }

    private static EmergencyAccessInviteRequestModel Invite() => new()
    {
        Email = $"emergency-contact-{Guid.NewGuid()}@bitwarden.com",
        Type = EmergencyAccessType.View,
        WaitTimeDays = 7,
    };

    private async Task<ICollection<Core.Auth.Models.Data.EmergencyAccessDetails>> GetContactsAsync(Guid grantorId) =>
        await _factory.GetService<IEmergencyAccessRepository>().GetManyDetailsByGrantorIdAsync(grantorId);
}
