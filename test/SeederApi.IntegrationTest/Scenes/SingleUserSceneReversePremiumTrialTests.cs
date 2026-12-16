using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Premium.Services;
using Bit.Infrastructure.EntityFramework.Models;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Bit.Test.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class SingleUserSceneReversePremiumTrialTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private static readonly TimeSpan _trialLength = TimeSpan.FromDays(ReversePremiumTrialEnrollment.TrialLengthDays);

    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;
    private readonly string _playId = Guid.NewGuid().ToString();

    public SingleUserSceneReversePremiumTrialTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateAuthenticatedClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var deleteResponse = await _client.DeleteAsync($"/seed/{_playId}");
        await Assert.SuccessResponseAsync(deleteResponse);
        _client.Dispose();
    }

    [Theory]
    [InlineData(5)]
    [InlineData(1)]
    public async Task SeedAsync_TrialDaysLeftActive_SeedsTrialGroupWithCoherentDatesAndGrantsAccess(int daysLeft)
    {
        var before = DateTime.UtcNow;
        var userId = await SeedUserAsync(new SingleUserScene.Request
        {
            Email = $"trial-{Guid.NewGuid():N}@example.com",
            Password = "asdfasdfasdf",
            TrialDaysLeft = daysLeft
        });
        var after = DateTime.UtcNow;

        var user = await GetUserAsync(userId);
        Assert.Equal(ReversePremiumTrialGroup.Trial, user.ReversePremiumTrialGroup);
        Assert.InRange(user.ReversePremiumTrialEndDate!.Value, before.AddDays(daysLeft), after.AddDays(daysLeft));
        Assert.Equal(_trialLength, user.ReversePremiumTrialEndDate.Value - user.CreationDate);
        Assert.True(await _factory.Data.HasPremiumAccessAsync(userId, reverseTrialFlagEnabled: true));
        Assert.False(await _factory.Data.HasPremiumAccessAsync(userId, reverseTrialFlagEnabled: false));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task SeedAsync_TrialDaysLeftZeroOrLess_SeedsEndedTrialThatGrantsNoAccess(int daysLeft)
    {
        var before = DateTime.UtcNow;
        var userId = await SeedUserAsync(new SingleUserScene.Request
        {
            Email = $"ended-{Guid.NewGuid():N}@example.com",
            Password = "asdfasdfasdf",
            TrialDaysLeft = daysLeft
        });
        var after = DateTime.UtcNow;

        var user = await GetUserAsync(userId);
        Assert.Equal(ReversePremiumTrialGroup.Trial, user.ReversePremiumTrialGroup);
        Assert.InRange(user.ReversePremiumTrialEndDate!.Value, before.AddDays(daysLeft), after.AddDays(daysLeft));
        Assert.Equal(_trialLength, user.ReversePremiumTrialEndDate.Value - user.CreationDate);
        Assert.False(await _factory.Data.HasPremiumAccessAsync(userId, reverseTrialFlagEnabled: true));
    }

    [Fact]
    public async Task SeedAsync_ExplicitValuesWithTrialDaysLeft_ExplicitValuesWin()
    {
        var before = DateTime.UtcNow;
        var explicitEndDate = before.AddDays(10);
        var userId = await SeedUserAsync(new SingleUserScene.Request
        {
            Email = $"explicit-{Guid.NewGuid():N}@example.com",
            Password = "asdfasdfasdf",
            TrialDaysLeft = 5,
            ReversePremiumTrialEndDate = explicitEndDate,
            AccountAgeDays = 40
        });
        var after = DateTime.UtcNow;

        var user = await GetUserAsync(userId);
        Assert.Equal(explicitEndDate, user.ReversePremiumTrialEndDate!.Value, TimeSpan.FromMilliseconds(1));
        Assert.InRange(user.CreationDate, before.AddDays(-40), after.AddDays(-40));
    }

    [Fact]
    public async Task SeedAsync_EndDateWithOffset_StoresTheInstantInUtc()
    {
        var userId = await SeedUserAsync(new
        {
            email = $"offset-{Guid.NewGuid():N}@example.com",
            password = "asdfasdfasdf",
            reversePremiumTrialGroup = ReversePremiumTrialGroup.Trial,
            reversePremiumTrialEndDate = "2030-01-01T00:00:00+05:00"
        });

        var user = await GetUserAsync(userId);
        Assert.Equal(new DateTime(2029, 12, 31, 19, 0, 0), user.ReversePremiumTrialEndDate);
    }

    [Fact]
    public async Task SeedAsync_NoTrialInput_LeavesUserNeverEvaluatedWithoutAccess()
    {
        var userId = await SeedUserAsync(new SingleUserScene.Request
        {
            Email = $"plain-{Guid.NewGuid():N}@example.com",
            Password = "asdfasdfasdf"
        });

        var user = await GetUserAsync(userId);
        Assert.Null(user.ReversePremiumTrialGroup);
        Assert.Null(user.ReversePremiumTrialEndDate);
        Assert.False(await _factory.Data.HasPremiumAccessAsync(userId, reverseTrialFlagEnabled: true));
    }

    private async Task<Guid> SeedUserAsync(object request)
    {
        var result = await _factory.PostSceneAsync(_playId, nameof(SingleUserScene), request);
        return result.GetProperty("userId").GetGuid();
    }

    private Task<User> GetUserAsync(Guid userId) =>
        _factory.Data.ReadAsync(db => db.Users.SingleAsync(u => u.Id == userId));
}
